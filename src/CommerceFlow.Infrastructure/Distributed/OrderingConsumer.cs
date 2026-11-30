using System.Text.Json;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Domain.Distributed;
using CommerceFlow.Domain.Ordering;
using CommerceFlow.Infrastructure.Persistence;
using CommerceFlow.Messaging;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Infrastructure.Distributed;
public sealed class OrderingConsumer(TimeProvider clock):ICommerceConsumer<CommerceFlowDbContext>
{
    public string Name=>"ordering";
    public async Task ApplyAsync(CommerceFlowDbContext db,CommerceMessage message,CancellationToken ct)
    {
        DistributedSchema.Validate(db.Database.GetConnectionString()!);
        if(message.Kind==WorkKind.LowStockAlert)
        {
            // The authoritative Inventory owner emitted this fact in its stock transaction.
            await MessageSchema.Lock(db,"low-stock-notice:"+message.OperationId.ToString("N"),ct);
            var existing=await db.Set<CommerceFlow.Infrastructure.Notifications.NotificationIntent>().SingleOrDefaultAsync(x=>x.Id==message.OperationId,ct);
            if(existing is not null)
            {
                if(existing.ResourceId!=message.Lines[0].VariantId||existing.Kind!="LowStock"||existing.Audience!="administrator"||existing.OccurredAtUtc!=message.CreatedAtUtc)
                    throw new ArgumentException("Conflicting low stock source identity.");
            }
            else db.Add(new CommerceFlow.Infrastructure.Notifications.NotificationIntent { Id=message.OperationId,RecipientId=Guid.Empty,
                    ResourceId=message.Lines[0].VariantId,Kind="LowStock",State="Low",Audience="administrator",
                    OccurredAtUtc=message.CreatedAtUtc,DueAtUtc=clock.GetUtcNow(),TraceParent=System.Diagnostics.Activity.Current?.Id });
            return;
        }
        if(message.Kind==WorkKind.InventoryChanged)
        {
            foreach(var stock in message.Stock!)
            {
                var row=await db.Set<InventoryProjection>().SingleOrDefaultAsync(x=>x.VariantId==stock.VariantId,ct);
                if(row is null){row=new(){VariantId=stock.VariantId};db.Add(row);}
                if(string.CompareOrdinal(row.Revision,stock.Revision)>=0)continue;
                row.Available=stock.Available;row.Reserved=stock.Reserved;row.Sold=stock.Sold;row.Revision=stock.Revision;row.UpdatedAtUtc=message.CreatedAtUtc;
            }
            return;
        }
        var saga=await db.Set<CheckoutProcess>().SingleOrDefaultAsync(x=>x.Id==message.OrderId,ct)??throw new ArgumentException("Unknown checkout result.");
        var order=await db.Orders.Include(x=>x.Items).Include(x=>x.History).SingleAsync(x=>x.Id==saga.Id,ct);
        if(saga.CustomerId!=message.CustomerId||saga.Amount!=message.Amount||saga.ExpiresAtUtc!=message.ExpiresAtUtc||
            !order.Items.OrderBy(x=>x.VariantId).Select(x=>new StockLine(x.VariantId,x.Quantity)).SequenceEqual(message.Lines.OrderBy(x=>x.VariantId)))
            throw new ArgumentException("Checkout result ownership/content mismatch.");
        if(message.Money is {} snapshot)
        {
            var projection=await db.Set<FinancialProjection>().SingleOrDefaultAsync(x=>x.OrderId==saga.Id,ct);
            if(projection is null){projection=new(){OrderId=saga.Id};db.Add(projection);}
            if(string.CompareOrdinal(projection.Revision,snapshot.Revision)<0)
            {projection.Captured=snapshot.Captured;projection.Refunded=snapshot.Refunded;projection.State=snapshot.State;projection.Revision=snapshot.Revision;projection.UpdatedAtUtc=clock.GetUtcNow();}
        }
        if(message.Kind==WorkKind.PaymentCompleted&&(message.Money is null||message.Money.State!="Captured"||message.Money.Captured!=saga.Amount||message.Money.Refunded!=0))
            throw new ArgumentException("Capture result requires authoritative financial evidence.");
        if(message.Kind==WorkKind.PaymentCancelled&&(message.Money is null||message.Money.Captured!=message.Money.Refunded||(saga.Target=="Refunded"&&(message.Money.State!="Refunded"||message.Money.Captured!=saga.Amount))))
            throw new ArgumentException("Cancellation result requires fully reconciled money.");
        if(message.IsOrderFact)
        {
            var expected=message.Kind switch {WorkKind.OrderCreated=>OrderStatus.Pending,WorkKind.OrderConfirmed=>OrderStatus.Confirmed,WorkKind.OrderCancelled=>OrderStatus.Cancelled,WorkKind.OrderFailed=>OrderStatus.Failed,_=>OrderStatus.Refunded};
            if(!order.History.Any(x=>x.To==expected))throw new ArgumentException("Order fact lacks committed history evidence.");
            if(!await db.Set<OrderFact>().AnyAsync(x=>x.OrderId==message.OrderId&&x.OperationId==message.OperationId&&x.Kind==message.Kind.ToString(),ct))
                db.Add(new OrderFact{Id=message.MessageId,OrderId=message.OrderId,OperationId=message.OperationId,Kind=message.Kind.ToString(),Amount=message.Amount,AtUtc=message.CreatedAtUtc});
            return;
        }
        var previousStatus=order.Status;
        var signal=message.Kind switch {
            WorkKind.InventoryReserved=>CheckoutSignal.Reserved,WorkKind.InventoryRejected=>CheckoutSignal.ReservationRejected,
            WorkKind.InventoryCommitted=>CheckoutSignal.StockCommitted,WorkKind.InventoryCancelled=>CheckoutSignal.StockCancelled,
            WorkKind.PaymentAuthorized=>CheckoutSignal.Authorized,WorkKind.PaymentPending=>CheckoutSignal.Pending,
            WorkKind.PaymentCompleted=>CheckoutSignal.PaymentCompleted,WorkKind.PaymentFailed=>CheckoutSignal.PaymentFailed,
            WorkKind.PaymentCancelled=>CheckoutSignal.PaymentCancelled,_=>throw new ArgumentException("Unknown checkout result kind.")
        };
        var actions=saga.Apply(signal,message.OperationId,clock.GetUtcNow());
        Sync(order,saga,clock.GetUtcNow());
        if(order.Status!=previousStatus)await FactAsync(db,saga,order,clock.GetUtcNow(),ct);
        foreach(var work in actions)await MessageSchema.QueueAsync(db,Command(saga,order,work,clock.GetUtcNow()) with{CausationId=message.MessageId},clock.GetUtcNow(),ct);
    }
    public static Task FactAsync(CommerceFlowDbContext db,CheckoutProcess saga,Order order,DateTimeOffset now,CancellationToken ct)
    {
        WorkKind? kind=order.Status switch {OrderStatus.Pending=>WorkKind.OrderCreated,OrderStatus.Confirmed=>WorkKind.OrderConfirmed,OrderStatus.Cancelled=>WorkKind.OrderCancelled,OrderStatus.Failed=>WorkKind.OrderFailed,OrderStatus.Refunded=>WorkKind.OrderRefunded,_=>null};
        if(kind is null)return Task.CompletedTask;
        var command=Command(saga,order,CheckoutWork.Reserve,now);
        var fact=command with{MessageId=CommerceMessage.Identity($"order-fact:{saga.Id:N}:{saga.OperationId:N}:{kind}"),Kind=kind.Value};
        return MessageSchema.QueueAsync(db,fact,now,ct);
    }
    public static CommerceMessage Command(CheckoutProcess saga,Order order,CheckoutWork work,DateTimeOffset now)
    {
        var kind=work switch {
            CheckoutWork.Reserve=>WorkKind.ReserveInventory,CheckoutWork.Authorize=>WorkKind.AuthorizePayment,
            CheckoutWork.Settle=>WorkKind.SettlePayment,CheckoutWork.CommitStock=>WorkKind.CommitInventory,
            CheckoutWork.Capture=>WorkKind.CapturePayment,CheckoutWork.CancelStock=>WorkKind.CancelInventory,
            CheckoutWork.CancelPayment=>WorkKind.CancelOrRefundPayment,_=>throw new ArgumentOutOfRangeException(nameof(work))
        };
        var id=CommerceMessage.Identity($"command:{saga.Id:N}:{saga.OperationId:N}:{kind}");
        return new(id,saga.Id,saga.CustomerId,saga.OperationId,saga.OperationId,"ordering",kind,saga.Amount,"INR",
            order.Items.OrderBy(x=>x.VariantId).Select(x=>new StockLine(x.VariantId,x.Quantity)).ToArray(),saga.Outcome,now,saga.ExpiresAtUtc,InitiatorId:saga.InitiatorId??saga.CustomerId,TraceParent:System.Diagnostics.Activity.Current?.Id);
    }
    public static void Sync(Order order,CheckoutProcess saga,DateTimeOffset now)
    {
        if(saga.Phase==CheckoutPhase.AwaitingPayment&&order.Status==OrderStatus.Pending)
        {order.TransitionTo(OrderStatus.InventoryReserved,"Inventory service reserved all lines",now);order.TransitionTo(OrderStatus.PaymentPending,"Awaiting payment authorization",now);}
        var target=saga.Phase switch {
            CheckoutPhase.Confirmed=>OrderStatus.Confirmed,CheckoutPhase.Failed=>OrderStatus.Failed,
            CheckoutPhase.Cancelled=>OrderStatus.Cancelled,CheckoutPhase.Refunded=>OrderStatus.Refunded,
            CheckoutPhase.Processing=>OrderStatus.Processing,CheckoutPhase.Shipped=>OrderStatus.Shipped,
            CheckoutPhase.Delivered=>OrderStatus.Delivered,_=>order.Status
        };
        if(order.Status!=target)order.TransitionTo(target,"Distributed workflow persisted "+saga.Phase,now);
    }
}
