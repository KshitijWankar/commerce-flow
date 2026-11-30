using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Application.Administration;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Domain.Cart;
using CommerceFlow.Domain.Distributed;
using CommerceFlow.Domain.Ordering;
using CommerceFlow.Infrastructure.Commerce;
using CommerceFlow.Infrastructure.Persistence;
using CommerceFlow.Messaging;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Infrastructure.Distributed;

public sealed class DistributedCommerce(IDbContextFactory<CommerceFlowDbContext> factory,TimeProvider clock,IOwnedCommerceServices? participants=null,ILogger<DistributedCommerce>? logger=null,DistributedCheckoutOptions? options=null, CommerceFlow.Infrastructure.Caching.CommerceReadCache? cache = null):IDistributedCommerce
{
    private async Task<CommerceFlowDbContext> Open(CancellationToken ct)
    {
        var db=await factory.CreateDbContextAsync(ct);
        try{DistributedSchema.Validate(db.Database.GetConnectionString()!);return db;}
        catch{await db.DisposeAsync();throw;}
    }
    private static T Business<T>(Func<T> action)
    {try{return action();}catch(InvalidOperationException error){throw Conflict(error.Message);}}
    private static async Task Admit(CommerceFlowDbContext db,CancellationToken ct)
    {
        await MessageSchema.Lock(db,"ordering:outbox-admission",ct);
        if(await db.Set<OutgoingMessage>().CountAsync(x=>x.PublishedAtUtc==null,ct)>=10000)throw new OwnedServiceUnavailableException();
    }
    private static ResourceConflictException Conflict(string value)=>new(value);
    private async Task<ShoppingCart> Cart(CommerceFlowDbContext db,Guid customer,CancellationToken ct)
    {
        if(customer==Guid.Empty)throw new ArgumentException("Customer required.");
        await MessageSchema.Lock(db,$"cart:{customer:N}",ct);
        var cart=await db.Carts.Include(x=>x.Items).SingleOrDefaultAsync(x=>x.CustomerId==customer,ct);
        if(cart is null){cart=new(customer,clock.GetUtcNow());db.Add(cart);await db.SaveChangesAsync(ct);}
        if(cart.IsExpired(clock.GetUtcNow())){cart.Clear(clock.GetUtcNow());await db.SaveChangesAsync(ct);}
        return cart;
    }
    private static void Version(CommerceFlowDbContext db,ShoppingCart cart,string version)
    {
        if(version!=Convert.ToBase64String(db.Entry(cart).Property<byte[]>("RowVersion").CurrentValue!))throw Conflict("Cart changed; reload.");
    }
    private static async Task<CartDto> ViewCart(CommerceFlowDbContext db,ShoppingCart cart,CancellationToken ct)
    {
        var ids=cart.Items.Select(x=>x.VariantId).ToArray();
        var variants=await db.Variants.Where(x=>ids.Contains(x.Id)).ToDictionaryAsync(x=>x.Id,ct);
        var products=await db.Products.Where(x=>!x.IsDeleted).Select(x=>x.Id).ToListAsync(ct);
        var projection=await db.Set<InventoryProjection>().Where(x=>ids.Contains(x.VariantId)).ToDictionaryAsync(x=>x.VariantId,ct);
        var lines=cart.Items.OrderBy(x=>x.VariantId).Select(x=>{
            var v=variants[x.VariantId];return new CartLineDto(v.Id,v.Sku,v.Name,x.Quantity,v.Price,projection.GetValueOrDefault(v.Id)?.Available??0,!v.IsDeleted&&products.Contains(v.ProductId));
        }).ToArray();
        var quote=MessageSchema.Hash(JsonSerializer.Serialize(lines.Select(x=>new{x.VariantId,x.Quantity,x.UnitPrice,x.Sku,x.Name,x.AvailableForSale,Currency="INR"}).ToArray()));
        return new(cart.Id,Convert.ToBase64String(db.Entry(cart).Property<byte[]>("RowVersion").CurrentValue!),quote,cart.ExpiresAtUtc,lines,lines.Sum(x=>x.Quantity*x.UnitPrice));
    }
    public async Task<CartDto> CartAsync(Guid customer,CancellationToken ct=default)
    {
        if (cache?.Enabled == true) return await cache.CartAsync(customer, () => CartUncachedAsync(customer, ct), ct);
        return await CartUncachedAsync(customer, ct);
    }
    private async Task<CartDto> CartUncachedAsync(Guid customer, CancellationToken ct)
    {
        await using var db=await Open(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);var cart=await Cart(db,customer,ct);
        var view=await ViewCart(db,cart,ct);await tx.CommitAsync(ct);return view;
    }
    public async Task<CartDto> SetItemAsync(Guid customer,Guid variant,CartItemRequest request,CancellationToken ct=default)
    {
        await using var db=await Open(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);var cart=await Cart(db,customer,ct);Version(db,cart,request.Version);
        if(!await(from v in db.Variants join p in db.Products on v.ProductId equals p.Id where v.Id==variant&&!v.IsDeleted&&!p.IsDeleted select v.Id).AnyAsync(ct))throw new ResourceNotFoundException();
        cart.Set(variant,request.Quantity,clock.GetUtcNow());db.Entry(cart).Property(x=>x.UpdatedAtUtc).IsModified=true;
        await db.SaveChangesAsync(ct);var result=await ViewCart(db,cart,ct);await tx.CommitAsync(ct);return result;
    }
    public async Task<CartDto> RemoveAsync(Guid customer,Guid variant,CartVersionRequest request,CancellationToken ct=default)
    {
        await using var db=await Open(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);var cart=await Cart(db,customer,ct);Version(db,cart,request.Version);
        cart.Remove(variant,clock.GetUtcNow());db.Entry(cart).Property(x=>x.UpdatedAtUtc).IsModified=true;await db.SaveChangesAsync(ct);
        var result=await ViewCart(db,cart,ct);await tx.CommitAsync(ct);return result;
    }
    private static async Task<OperationAcceptedDto?> Replay(CommerceFlowDbContext db,Guid actor,string action,string key,object request,CancellationToken ct)
    {
        if(key is null||!Regex.IsMatch(key,"^[A-Za-z0-9][A-Za-z0-9_.:-]{7,79}$"))throw new ArgumentException("Supply a stable 8..80 character idempotency key.");
        await MessageSchema.Lock(db,$"request:{actor:N}:{action}:{key}",ct);
        var row=await db.CommerceOperations.SingleOrDefaultAsync(x=>x.CustomerId==actor&&x.Operation==action&&x.Key==key,ct);
        if(row is null)return null;
        if(row.RequestHash!=MessageSchema.Hash(JsonSerializer.Serialize(request)))throw Conflict("Idempotency key/content conflict.");
        return JsonSerializer.Deserialize<OperationAcceptedDto>(row.ResponseJson)!;
    }
    private void Receipt(CommerceFlowDbContext db,Guid actor,string action,string key,object request,OperationAcceptedDto accepted,object? details=null)
    {
        db.CommerceOperations.Add(new(){CustomerId=actor,OrderId=accepted.OrderId,Operation=action,Key=key,
            RequestHash=MessageSchema.Hash(JsonSerializer.Serialize(request)),ResponseJson=JsonSerializer.Serialize(accepted),CreatedAtUtc=clock.GetUtcNow()});
        db.AuditLogs.Add(new Domain.Administration.AuditLog(actor,accepted.OrderId,action,accepted.OperationId.ToString("N"),JsonSerializer.Serialize(details??new{}),clock.GetUtcNow()));
    }
    private static OperationAcceptedDto Accepted(CheckoutProcess process)=>new(process.Id,process.OperationId,"Accepted",$"/api/v2/commerce/orders/{process.Id}");
    public async Task<OperationAcceptedDto> CheckoutAsync(Guid customer,CheckoutRequest request,string correlation,CancellationToken ct=default)
    {
        await using var db=await Open(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        var replay=await Replay(db,customer,"DistributedCheckout",request.IdempotencyKey,request,ct);if(replay is not null)return replay;
        await Admit(db,ct);var cart=await Cart(db,customer,ct);Version(db,cart,request.CartVersion);if(cart.Items.Count==0)throw Conflict("Cart is empty.");
        var ids=cart.Items.Select(x=>x.VariantId).ToArray();
        var productIds=await db.Variants.Where(x=>ids.Contains(x.Id)).Select(x=>x.ProductId).Distinct().ToListAsync(ct);
        foreach(var id in productIds.Order())
        {
            var p=await db.Products.FromSqlInterpolated($"SELECT * FROM [catalog].[Products] WITH(HOLDLOCK) WHERE [Id]={id}").SingleAsync(ct);
            if(p.IsDeleted)throw Conflict("Product unavailable.");
        }
        var variants=new Dictionary<Guid,Domain.Catalog.ProductVariant>();
        foreach(var id in ids.Order())
        {
            var v=await db.Variants.FromSqlInterpolated($"SELECT * FROM [catalog].[ProductVariants] WITH(HOLDLOCK) WHERE [Id]={id}").SingleAsync(ct);
            if(v.IsDeleted)throw Conflict("Variant unavailable.");variants.Add(id,v);
        }
        var current=await ViewCart(db,cart,ct);if(current.Quote!=request.Quote)throw Conflict("Prices changed; review the cart.");
        var address=request.Shipping;var now=clock.GetUtcNow();
        var order=new Order(Guid.NewGuid(),customer,cart.Items.Select(x=>OrderItem.Snapshot(variants[x.VariantId],x.Quantity)),now,
            new(address.Recipient,address.Line1,address.Line2,address.City,address.Region,address.PostalCode,address.CountryCode));
        var saga=new CheckoutProcess(order.Id,customer,order.Total,now,now+(options?.ReservationLifetime??TimeSpan.FromMinutes(10)));db.Add(order);db.Add(saga);
        cart.Clear(now);db.Entry(cart).Property(x=>x.UpdatedAtUtc).IsModified=true;
        MessageSchema.Enqueue(db,OrderingConsumer.Command(saga,order,CheckoutWork.Reserve,now),now);
        await OrderingConsumer.FactAsync(db,saga,order,now,ct);
        var result=Accepted(saga);Receipt(db,customer,"DistributedCheckout",request.IdempotencyKey,request,result);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return result;
    }
    private static async Task<(CheckoutProcess Saga,Order Order)> Owned(CommerceFlowDbContext db,Guid customer,Guid id,bool administrator,CancellationToken ct)
    {
        await MessageSchema.Lock(db,$"order:{id:N}",ct);
        var saga=await db.Set<CheckoutProcess>().SingleOrDefaultAsync(x=>x.Id==id&&(administrator||x.CustomerId==customer),ct)??throw new ResourceNotFoundException();
        var order=await db.Orders.Include(x=>x.Items).Include(x=>x.History).SingleAsync(x=>x.Id==id,ct);return(saga,order);
    }
    public async Task<OperationAcceptedDto> PayAsync(Guid customer,Guid order,PaymentRequest request,bool settle,CancellationToken ct=default)
    {
        await using var db=await Open(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);var action=settle?"DistributedSettle":"DistributedPay";
        var body=new{order,request};var replay=await Replay(db,customer,action,request.IdempotencyKey,body,ct);if(replay is not null)return replay;
        await Admit(db,ct);var pair=await Owned(db,customer,order,false,ct);var operation=CommerceMessage.Identity($"{action}:{customer:N}:{order:N}:{request.IdempotencyKey}");
        foreach(var work in Business(()=>pair.Saga.Pay(operation,request.Outcome.ToString(),settle,clock.GetUtcNow())))
            MessageSchema.Enqueue(db,OrderingConsumer.Command(pair.Saga,pair.Order,work,clock.GetUtcNow()),clock.GetUtcNow());
        var result=Accepted(pair.Saga);Receipt(db,customer,action,request.IdempotencyKey,body,result);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return result;
    }
    public async Task<OperationAcceptedDto> CancelAsync(Guid customer,Guid order,OrderActionRequest request,bool refund,bool administrator=false,CancellationToken ct=default)
    {
        if(string.IsNullOrWhiteSpace(request.Reason)||request.Reason.Length>256)throw new ArgumentException("Cancellation reason required.");
        await using var db=await Open(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);var action=refund?"DistributedRefund":"DistributedCancel";
        var body=new{order,request};var replay=await Replay(db,customer,action,request.IdempotencyKey,body,ct);if(replay is not null)return replay;
        var pair=await Owned(db,customer,order,administrator,ct);var operation=CommerceMessage.Identity($"{action}:{customer:N}:{order:N}:{request.IdempotencyKey}");
        foreach(var work in Business(()=>pair.Saga.Cancel(operation,refund,clock.GetUtcNow(),customer)))MessageSchema.Enqueue(db,OrderingConsumer.Command(pair.Saga,pair.Order,work,clock.GetUtcNow()),clock.GetUtcNow());
        var result=Accepted(pair.Saga);Receipt(db,customer,action,request.IdempotencyKey,body,result,new{request.Reason});await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return result;
    }
    private static DistributedOrderDto View(Order order,CheckoutProcess saga)=>new(order.Id,order.OrderNumber,order.Status.ToString(),saga.Phase.ToString(),saga.Amount,saga.ExpiresAtUtc,
        saga.Phase==CheckoutPhase.AwaitingPayment,saga.Phase==CheckoutPhase.PaymentPending,saga.InFlight&&saga.Phase!=CheckoutPhase.Compensating,saga.Phase==CheckoutPhase.Confirmed,
        order.Items.Select(x=>new OrderLineDto(x.VariantId,x.Sku,x.Name,x.Quantity,x.UnitPrice)).ToArray(),saga.Phase==CheckoutPhase.Compensating?"Cleanup is durable and may require service recovery. Refresh this order; do not create a replacement payment.":null);
    public async Task<DistributedOrderDto> FindAsync(Guid customer,Guid order,bool administrator=false,CancellationToken ct=default)
    {
        await using var db=await Open(ct);var saga=await db.Set<CheckoutProcess>().AsNoTracking().SingleOrDefaultAsync(x=>x.Id==order&&(administrator||x.CustomerId==customer),ct)??throw new ResourceNotFoundException();
        var snapshot=await db.Orders.Include(x=>x.Items).SingleAsync(x=>x.Id==order,ct);return View(snapshot,saga);
    }
    public async Task<IReadOnlyList<DistributedOrderDto>> ListAsync(Guid customer,bool administrator=false,CancellationToken ct=default)
    {
        await using var db=await Open(ct);var sagas=await db.Set<CheckoutProcess>().AsNoTracking().Where(x=>administrator||x.CustomerId==customer).OrderByDescending(x=>x.CreatedAtUtc).Take(100).ToListAsync(ct);
        var ids=sagas.Select(x=>x.Id).ToArray();var orders=await db.Orders.Where(x=>ids.Contains(x.Id)).Include(x=>x.Items).ToDictionaryAsync(x=>x.Id,ct);
        return sagas.Select(x=>View(orders[x.Id],x)).ToArray();
    }
    public async Task FulfillAsync(Guid actor,Guid order,FulfillmentAction action,CancellationToken ct=default)
    {
        await using var db=await Open(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);var pair=await Owned(db,actor,order,true,ct);
        Business(()=>{pair.Saga.Fulfill(action.ToString());return true;});OrderingConsumer.Sync(pair.Order,pair.Saga,clock.GetUtcNow());
        db.AuditLogs.Add(new Domain.Administration.AuditLog(actor,order,"DistributedFulfillment",order.ToString("N"),"{}",clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
    public async Task<int> ReconcileAsync(CancellationToken ct=default)
    {
        if(participants is null)return 0;
        await using var candidates=await Open(ct);var threshold=clock.GetUtcNow().AddSeconds(-30);
        var ids=await candidates.Set<CheckoutProcess>().Where(x=>x.Phase==CheckoutPhase.Compensating&&(x.ReconciledAtUtc==null||x.ReconciledAtUtc<=threshold))
            .OrderBy(x=>x.ExpiresAtUtc).Select(x=>x.Id).Take(20).ToListAsync(ct);var done=0;
        foreach(var id in ids)
        {
            try
            {
            Guid operation;
            await using(var marking=await Open(ct))
            {
                await using var tx=await marking.Database.BeginTransactionAsync(ct);var pair=await Owned(marking,Guid.Empty,id,true,ct);
                if(pair.Saga.Phase!=CheckoutPhase.Compensating||pair.Saga.ReconciledAtUtc>threshold)continue;
                pair.Saga.MarkReconciled(clock.GetUtcNow());operation=pair.Saga.OperationId;await marking.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            }
            // Remote reads occur outside the core transaction. Recheck the
            // cancellation generation after the network boundary before applying.
            ReservationStatusDto? inventory;PaymentStatusDto? payment;
            try{inventory=await participants.ReservationAsync(id,ct);payment=await participants.PaymentAsync(id,ct);}
            catch(OwnedServiceUnavailableException){continue;}
            await using var db=await Open(ct);await using var commit=await db.Database.BeginTransactionAsync(ct);var current=await Owned(db,Guid.Empty,id,true,ct);
            if(current.Saga.Phase!=CheckoutPhase.Compensating||current.Saga.OperationId!=operation)continue;
            var command=OrderingConsumer.Command(current.Saga,current.Order,CheckoutWork.CancelStock,clock.GetUtcNow());var agreement=command.AgreementHash();
            if(inventory is not null&&(inventory.OrderId!=id||inventory.CustomerId!=current.Saga.CustomerId||inventory.Agreement!=agreement))throw new InvalidOperationException("Inventory reconciliation ownership mismatch.");
            if(payment is not null&&(payment.OrderId!=id||payment.CustomerId!=current.Saga.CustomerId||payment.Agreement!=agreement))throw new InvalidOperationException("Payment reconciliation ownership mismatch.");
            if(inventory?.State=="Cancelled")current.Saga.Apply(CheckoutSignal.StockCancelled,operation,clock.GetUtcNow());
            if(payment is not null&&payment.State is "Cancelled" or "Refunded"&&payment.Captured==payment.Refunded&&
                (payment.State!="Cancelled"||payment.Captured==0)&&(payment.State!="Refunded"||payment.Captured==current.Saga.Amount)&&payment.Currency=="INR"&&payment.Captured>=0&&payment.Captured<=current.Saga.Amount&&
                (current.Saga.Target!="Refunded"||(payment.State=="Refunded"&&payment.Captured==current.Saga.Amount)))current.Saga.Apply(CheckoutSignal.PaymentCancelled,operation,clock.GetUtcNow());
            if(current.Saga.Phase==CheckoutPhase.Compensating)
            {
                foreach(var kind in new[]{WorkKind.CancelInventory,WorkKind.CancelOrRefundPayment})
                {
                    var messageId=CommerceMessage.Identity($"command:{id:N}:{operation:N}:{kind}");
                    var original=await db.Set<OutgoingMessage>().SingleAsync(x=>x.Id==messageId,ct);
                    await MessageSchema.QueueAsync(db,JsonSerializer.Deserialize<CommerceMessage>(original.Body)!,clock.GetUtcNow(),ct);
                }
            }
            OrderingConsumer.Sync(current.Order,current.Saga,clock.GetUtcNow());
            if(current.Saga.Phase!=CheckoutPhase.Compensating)await OrderingConsumer.FactAsync(db,current.Saga,current.Order,clock.GetUtcNow(),ct);
            db.Add(new MessageAudit{MessageId=operation,OrderId=id,Action="ReconciledOwnedServiceState",AtUtc=clock.GetUtcNow()});
            await db.SaveChangesAsync(ct);await commit.CommitAsync(ct);done++;
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(Exception e){logger?.LogError(e,"Distributed maintenance deferred order {OrderId}; its transaction was rolled back.",id);}
        }
        return done;
    }
    public async Task<int> ExpireAsync(CancellationToken ct=default)
    {
        await using var candidates=await Open(ct);var now=clock.GetUtcNow();
        var ids=await candidates.Set<CheckoutProcess>().Where(x=>x.ExpiresAtUtc<=now&&x.Phase!=CheckoutPhase.Compensating&&x.Phase!=CheckoutPhase.Confirmed&&x.Phase!=CheckoutPhase.Failed&&x.Phase!=CheckoutPhase.Cancelled&&x.Phase!=CheckoutPhase.Refunded&&x.Phase!=CheckoutPhase.Processing&&x.Phase!=CheckoutPhase.Shipped&&x.Phase!=CheckoutPhase.Delivered)
            .OrderBy(x=>x.ExpiresAtUtc).Select(x=>x.Id).Take(20).ToListAsync(ct);var done=0;
        foreach(var id in ids)
        {
            try
            {
            await using var db=await Open(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);var pair=await Owned(db,Guid.Empty,id,true,ct);
            var actions=pair.Saga.Timeout(clock.GetUtcNow());foreach(var work in actions)MessageSchema.Enqueue(db,OrderingConsumer.Command(pair.Saga,pair.Order,work,clock.GetUtcNow()),clock.GetUtcNow());
            if(actions.Count==0)continue;await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);done++;
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(Exception e){logger?.LogError(e,"Distributed maintenance deferred order {OrderId}; its transaction was rolled back.",id);}
        }
        return done;
    }
}
