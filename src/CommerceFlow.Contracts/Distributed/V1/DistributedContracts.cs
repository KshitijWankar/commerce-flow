using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace CommerceFlow.Contracts.Distributed.V1;

public enum WorkKind
{
    ReserveInventory, CommitInventory, CancelInventory, ProvisionInventory,
    AuthorizePayment, SettlePayment, CapturePayment, CancelOrRefundPayment,
    InventoryReserved, InventoryRejected, InventoryCommitted, InventoryCancelled,
    PaymentAuthorized, PaymentPending, PaymentCompleted, PaymentFailed, PaymentCancelled, InventoryChanged, OrderCreated, OrderConfirmed, OrderCancelled, OrderFailed, OrderRefunded, LowStockAlert
}
public sealed record FinancialSnapshot(string State,decimal Captured,decimal Refunded,string Revision);
public sealed record StockSnapshot(Guid VariantId,int Available,int Reserved,int Sold,string Revision);
public sealed record StockLine(Guid VariantId,int Quantity);
public sealed record CommerceMessage(Guid MessageId,Guid OrderId,Guid CustomerId,Guid OperationId,
    Guid CausationId,string Producer,WorkKind Kind,decimal Amount,string Currency,
    IReadOnlyList<StockLine> Lines,string Outcome,DateTimeOffset CreatedAtUtc,DateTimeOffset ExpiresAtUtc,int Version=1,IReadOnlyList<StockSnapshot>? Stock=null,int InitialStock=0,Guid? InitiatorId=null,FinancialSnapshot? Money=null,string? TraceParent=null)
{
    public string Destination=>Kind switch {
        WorkKind.ReserveInventory or WorkKind.CommitInventory or WorkKind.CancelInventory or WorkKind.ProvisionInventory=>"inventory",
        WorkKind.AuthorizePayment or WorkKind.SettlePayment or WorkKind.CapturePayment or WorkKind.CancelOrRefundPayment=>"payments",
        _=>"ordering"
    };
    public bool IsOrderFact=>Kind is WorkKind.OrderCreated or WorkKind.OrderConfirmed or WorkKind.OrderCancelled or WorkKind.OrderFailed or WorkKind.OrderRefunded;
    public string ExpectedProducer=>IsOrderFact?"ordering":Destination=="ordering"
        ? Kind is WorkKind.InventoryReserved or WorkKind.InventoryRejected or WorkKind.InventoryCommitted or WorkKind.InventoryCancelled or WorkKind.InventoryChanged or WorkKind.LowStockAlert ? "inventory":"payments"
        :"ordering";
    public void Validate()
    {
        if(TraceParent is not null&&!System.Text.RegularExpressions.Regex.IsMatch(TraceParent,"^00-[a-f0-9]{32}-[a-f0-9]{16}-[a-f0-9]{2}$"))throw new ArgumentException("Invalid trace context.");
        if(Money is not null&&(ExpectedProducer!="payments"||Money.State is not ("None" or "Authorized" or "Pending" or "Captured" or "Failed" or "Cancelled" or "Refunded")||Money.Captured<0||Money.Captured>Amount||Money.Refunded<0||Money.Refunded>Money.Captured||
            !System.Text.RegularExpressions.Regex.IsMatch(Money.Revision??"","^[A-F0-9]{16}$")))throw new ArgumentException("Invalid financial snapshot.");
        if(Money is not null&&(decimal.Round(Money.Captured,2)!=Money.Captured||decimal.Round(Money.Refunded,2)!=Money.Refunded||
            (Money.State=="Captured"?(Money.Captured!=Amount||Money.Refunded!=0):
             Money.State=="Refunded"?(Money.Captured!=Amount||Money.Refunded!=Amount):(Money.Captured!=0||Money.Refunded!=0))))
            throw new ArgumentException("Financial state and monetary evidence disagree.");
        // A zero total is valid, but zero amounts alone cannot prove that a
        // capture/refund happened. Require the authoritative financial state.
        if(Kind==WorkKind.PaymentCompleted&&(Money is null||Money.State!="Captured"||Money.Captured!=Amount||Money.Refunded!=0))
            throw new ArgumentException("Payment completion requires captured financial evidence.");
        if(Kind==WorkKind.PaymentCancelled&&(Money is null||Money.State is not ("Cancelled" or "Refunded")||Money.Captured!=Money.Refunded||
            (Money.State=="Cancelled"&&Money.Captured!=0)||(Money.State=="Refunded"&&Money.Captured!=Amount)))
            throw new ArgumentException("Payment cancellation requires closed financial evidence.");
        if(Kind==WorkKind.LowStockAlert)
        {
            if(Version!=1||MessageId==Guid.Empty||OperationId==Guid.Empty||CausationId==Guid.Empty||Producer!="inventory"||
                OrderId!=Guid.Empty||CustomerId!=Guid.Empty||Amount!=0||Currency!="INR"||Lines is null||Lines.Count!=1||
                Lines[0] is null||Lines[0].VariantId==Guid.Empty||Lines[0].Quantity!=1||CreatedAtUtc.Offset!=TimeSpan.Zero||
                ExpiresAtUtc.Offset!=TimeSpan.Zero||ExpiresAtUtc<=CreatedAtUtc||Money is not null||Stock is not null||Outcome!="Success"||InitialStock!=0||InitiatorId is not null)
                throw new ArgumentException("Invalid low stock fact.");
            return;
        }
        if(Kind==WorkKind.ProvisionInventory)
        {
            if(Version!=1||MessageId==Guid.Empty||OperationId==Guid.Empty||CausationId==Guid.Empty||Producer!="ordering"||InitialStock<0||
                InitiatorId is null||InitiatorId==Guid.Empty||Lines is null||Lines.Count!=1||Lines[0] is null||Lines[0].VariantId==Guid.Empty||
                CreatedAtUtc.Offset!=TimeSpan.Zero)throw new ArgumentException("Invalid stock provisioning contract.");
            return;
        }
        if(Kind==WorkKind.InventoryChanged)
        {
            if(Version!=1||MessageId==Guid.Empty||OperationId==Guid.Empty||CausationId==Guid.Empty||Producer!="inventory"||
                CreatedAtUtc.Offset!=TimeSpan.Zero||Stock is null||Stock.Count is <1 or >100||
                Stock.Any(x=>x is null||x.VariantId==Guid.Empty||x.Available<0||x.Reserved<0||x.Sold<0||
                    !System.Text.RegularExpressions.Regex.IsMatch(x.Revision??"","^[A-F0-9]{16}$")))throw new ArgumentException("Invalid inventory projection contract.");
            return;
        }
        if(Version!=1||!Enum.IsDefined(Kind)||MessageId==Guid.Empty||OrderId==Guid.Empty||CustomerId==Guid.Empty||OperationId==Guid.Empty||
            CausationId==Guid.Empty||Producer!=ExpectedProducer||Currency!="INR"||Amount<0||Amount>9999999999999999.99m||decimal.Round(Amount,2)!=Amount||
            Lines is null||Lines.Count is <1 or >100||Lines.Any(x=>x is null||x.VariantId==Guid.Empty||x.Quantity is <1 or >1000)||
            Lines.Select(x=>x.VariantId).Distinct().Count()!=Lines.Count||CreatedAtUtc.Offset!=TimeSpan.Zero||ExpiresAtUtc.Offset!=TimeSpan.Zero||
            (ExpiresAtUtc<=CreatedAtUtc&&Kind is not (WorkKind.CancelInventory or WorkKind.CancelOrRefundPayment or WorkKind.InventoryCancelled or WorkKind.PaymentCancelled or WorkKind.OrderCancelled or WorkKind.OrderFailed or WorkKind.OrderRefunded))||Outcome is not ("Success" or "Failure" or "Pending"))
            throw new ArgumentException("Invalid commerce message contract.");
    }
    public static Guid Identity(string value)
    {
        var bytes=SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return new Guid(bytes.AsSpan(0,16));
    }
    public string BusinessHash()=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
        OrderId,CustomerId,OperationId,Kind,Amount,Currency,Lines=Lines.OrderBy(x=>x.VariantId),Outcome,ExpiresAtUtc,InitialStock,InitiatorId
    })));
    public string AgreementHash()=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
        OrderId,CustomerId,Amount,Currency,Lines=Lines.OrderBy(x=>x.VariantId),ExpiresAtUtc
    })));
    public CommerceMessage Reply(WorkKind kind)=>this with {
        MessageId=Identity($"reply:{MessageId:N}:{kind}"),CausationId=MessageId,Producer=Destination,Kind=kind
    };
}
public sealed record OperationAcceptedDto(Guid OrderId,Guid OperationId,string Status,string Location);
public sealed record DistributedOrderDto(Guid OrderId,string OrderNumber,string Status,string Phase,decimal Total,
    DateTimeOffset ExpiresAtUtc,bool CanPay,bool CanSettle,bool CanCancel,bool CanRefund,
    IReadOnlyList<CommerceFlow.Contracts.Commerce.OrderLineDto> Items,string? Recovery);
public sealed record StockStatusDto(Guid VariantId,int Available,int Reserved,int Sold,string Version,DateTimeOffset UpdatedAtUtc,int LowStockThreshold=5,string? Sku=null,string? Name=null);
public sealed record StockAdjustmentRequest(Guid OperationId,Guid ActorId,int Delta,string Reason,string Version,int? LowStockThreshold=null);

public sealed record StockAdjustmentCommand(Guid OperationId,int Delta,string Reason,string Version,int? LowStockThreshold=null);
public sealed record PaymentStatusDto(Guid OrderId,string State,decimal Captured,decimal Refunded,string Currency,Guid CustomerId=default,string Agreement="");
public sealed record StockMovementDto(Guid Id,Guid VariantId,Guid? OrderId,string Kind,int AvailableDelta,int ReservedDelta,int SoldDelta,string? Reason,Guid? ActorId,DateTimeOffset AtUtc);
public sealed record QuarantinedMessageDto(Guid Id,string Consumer,string State,int Failures,string? ErrorCode,DateTimeOffset CreatedAtUtc,bool CanReplay=true);
public sealed record DistributedDashboardDto(int Orders,int InFlight,int Confirmed,decimal Captured,decimal Refunded,DateTimeOffset? ProjectionUpdatedAtUtc);
public sealed record ReservationStatusDto(Guid OrderId,Guid CustomerId,string State,string Agreement);
