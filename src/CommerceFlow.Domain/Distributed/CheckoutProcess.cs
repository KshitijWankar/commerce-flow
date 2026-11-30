using CommerceFlow.Domain.Common;
namespace CommerceFlow.Domain.Distributed;

public enum CheckoutPhase { Reserving,AwaitingPayment,Authorizing,PaymentPending,CommittingStock,Capturing,Confirmed,Compensating,Failed,Cancelled,Refunded,Processing,Shipped,Delivered }
public enum CheckoutSignal { Reserved,ReservationRejected,Authorized,Pending,StockCommitted,PaymentCompleted,PaymentFailed,StockCancelled,PaymentCancelled }
public enum CheckoutWork { Reserve,Authorize,Settle,CommitStock,Capture,CancelStock,CancelPayment }

// Durable business coordinator. Transport/EF concerns do not enter this type.
public sealed class CheckoutProcess
{
    public Guid Id {get;private set;}
    public Guid CustomerId {get;private set;}
    public decimal Amount {get;private set;}
    public Guid? InitiatorId {get;private set;}
    public DateTimeOffset CreatedAtUtc {get;private set;}
    public DateTimeOffset ExpiresAtUtc {get;private set;}
    public CheckoutPhase Phase {get;private set;}
    public Guid OperationId {get;private set;}
    public string Outcome {get;private set;}="Success";
    public string Target {get;private set;}="Failed";
    public DateTimeOffset? ReconciledAtUtc {get;private set;}
    public void MarkReconciled(DateTimeOffset now){Guard.Utc(now,nameof(now));if(now<CreatedAtUtc||ReconciledAtUtc>now)throw new ArgumentException("Invalid reconciliation time.");ReconciledAtUtc=now;}
    public bool InventoryCompensated {get;private set;}
    public bool PaymentCompensated {get;private set;}
    private CheckoutProcess(){}
    public CheckoutProcess(Guid id,Guid customer,decimal amount,DateTimeOffset now,DateTimeOffset expires)
    {
        Id=Guard.Id(id,nameof(id)); CustomerId=Guard.Id(customer,nameof(customer));Amount=Guard.Price(amount,nameof(amount));
        CreatedAtUtc=Guard.Utc(now,nameof(now));ExpiresAtUtc=Guard.Utc(expires,nameof(expires));
        if(expires<=now||expires>now.AddMinutes(10))throw new ArgumentException("Invalid checkout deadline.");
        OperationId=id;InitiatorId=customer;
    }
    public bool Terminal=>Phase is CheckoutPhase.Failed or CheckoutPhase.Cancelled or CheckoutPhase.Refunded or CheckoutPhase.Delivered;
    public bool InFlight=>Phase is not (CheckoutPhase.Confirmed or CheckoutPhase.Processing or CheckoutPhase.Shipped or CheckoutPhase.Delivered or CheckoutPhase.Failed or CheckoutPhase.Cancelled or CheckoutPhase.Refunded);
    public IReadOnlyList<CheckoutWork> Pay(Guid operation,string outcome,bool settle,DateTimeOffset now)
    {
        Guard.Utc(now,nameof(now));Guard.Id(operation,nameof(operation));
        if(now>=ExpiresAtUtc)throw new InvalidOperationException("Reservation deadline elapsed; refresh the order.");
        if(outcome is not ("Success" or "Failure" or "Pending")||settle&&outcome=="Pending")throw new ArgumentException("Invalid simulator outcome.");
        if(Phase!=(settle?CheckoutPhase.PaymentPending:CheckoutPhase.AwaitingPayment))throw new InvalidOperationException("Order is not accepting this payment action.");
        OperationId=operation;Outcome=outcome;Phase=CheckoutPhase.Authorizing;
        return [settle?CheckoutWork.Settle:CheckoutWork.Authorize];
    }
    public IReadOnlyList<CheckoutWork> Cancel(Guid operation,bool refund,DateTimeOffset now,Guid? actor=null)
    {
        Guard.Utc(now,nameof(now));
        if(refund?Phase!=CheckoutPhase.Confirmed:!InFlight||Phase==CheckoutPhase.Compensating)
            throw new InvalidOperationException("Cancellation/refund is not permitted.");
        InitiatorId=Guard.Id(actor??CustomerId,nameof(actor));
        return Compensate(Guard.Id(operation,nameof(operation)),refund?"Refunded":"Cancelled");
    }
    public IReadOnlyList<CheckoutWork> Timeout(DateTimeOffset now)
    {
        Guard.Utc(now,nameof(now));
        if(now<ExpiresAtUtc||!InFlight||Phase==CheckoutPhase.Compensating)return [];
        return Compensate(Id,"Failed");
    }
    private IReadOnlyList<CheckoutWork> Compensate(Guid operation,string target)
    {
        if(target=="Failed")InitiatorId=Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        OperationId=operation;Target=target;Phase=CheckoutPhase.Compensating;
        InventoryCompensated=false;PaymentCompensated=false;
        return [CheckoutWork.CancelStock,CheckoutWork.CancelPayment];
    }
    public IReadOnlyList<CheckoutWork> Apply(CheckoutSignal signal,Guid operation,DateTimeOffset now)
    {
        Guard.Utc(now,nameof(now));
        // Results of earlier operations cannot advance the current generation.
        if(operation!=OperationId||Terminal)return [];
        if(Phase==CheckoutPhase.Compensating)
        {
            if(signal==CheckoutSignal.StockCancelled)InventoryCompensated=true;
            if(signal==CheckoutSignal.PaymentCancelled)PaymentCompensated=true;
            if(InventoryCompensated&&PaymentCompensated)Phase=Target switch {"Cancelled"=>CheckoutPhase.Cancelled,"Refunded"=>CheckoutPhase.Refunded,_=>CheckoutPhase.Failed};
            return [];
        }
        if(InFlight&&now>=ExpiresAtUtc)return Timeout(now);
        switch(Phase,signal)
        {
            case (CheckoutPhase.Reserving,CheckoutSignal.Reserved):Phase=CheckoutPhase.AwaitingPayment;return [];
            case (CheckoutPhase.Reserving,CheckoutSignal.ReservationRejected):return Compensate(Id,"Failed");
            case (CheckoutPhase.Authorizing,CheckoutSignal.Authorized):Phase=CheckoutPhase.CommittingStock;return [CheckoutWork.CommitStock];
            case (CheckoutPhase.Authorizing,CheckoutSignal.Pending):Phase=CheckoutPhase.PaymentPending;return [];
            case (CheckoutPhase.CommittingStock,CheckoutSignal.StockCommitted):Phase=CheckoutPhase.Capturing;return [CheckoutWork.Capture];
            case (CheckoutPhase.Capturing,CheckoutSignal.PaymentCompleted):Phase=CheckoutPhase.Confirmed;return [];
            case (CheckoutPhase.Authorizing or CheckoutPhase.CommittingStock or CheckoutPhase.Capturing,CheckoutSignal.PaymentFailed or CheckoutSignal.ReservationRejected):return Compensate(Id,"Failed");
            default:return [];
        }
    }
    public void Fulfill(string action)
    {
        Phase=(Phase,action) switch {
            (CheckoutPhase.Confirmed,"Process")=>CheckoutPhase.Processing,
            (CheckoutPhase.Processing,"Ship")=>CheckoutPhase.Shipped,
            (CheckoutPhase.Shipped,"Deliver")=>CheckoutPhase.Delivered,
            _=>throw new InvalidOperationException("Invalid fulfillment transition.")
        };
    }
}
