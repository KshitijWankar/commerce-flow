using CommerceFlow.Domain.Common;
namespace CommerceFlow.Domain.Distributed;

// Authorization is deliberately distinct from a captured Payment. Cancellation
// remains a durable fence even if authorization/capture messages arrive later.
public sealed class PaymentAuthorization
{
    public Guid OrderId {get;private set;}
    public Guid CustomerId {get;private set;}
    public decimal Amount {get;private set;}
    public string Agreement {get;private set;}="";
    public string State {get;private set;}="None";
    public DateTimeOffset ExpiresAtUtc {get;private set;}
    private PaymentAuthorization(){}
    public PaymentAuthorization(Guid order,Guid customer,decimal amount,string agreement,DateTimeOffset expires)
    {
        OrderId=Guard.Id(order,nameof(order));CustomerId=Guard.Id(customer,nameof(customer));Amount=Guard.Price(amount,nameof(amount));
        Agreement=Guard.Text(agreement,64,nameof(agreement));ExpiresAtUtc=Guard.Utc(expires,nameof(expires));
    }
    public void Authorize(string outcome,bool settle,DateTimeOffset now)
    {
        Guard.Utc(now,nameof(now));
        if(outcome is not ("Success" or "Failure" or "Pending")||settle&&outcome=="Pending")throw new ArgumentException("Invalid simulated payment outcome.");
        if(State!=(settle?"Pending":"None"))return;
        State=now>=ExpiresAtUtc||outcome=="Failure"?"Failed":outcome=="Pending"?"Pending":"Authorized";
    }
    public bool Capture(DateTimeOffset now)
    {
        Guard.Utc(now,nameof(now));
        if(State!="Authorized")return false;
        if(now>=ExpiresAtUtc){State="Failed";return false;}
        State="Captured";return true;
    }
    public void Cancel(bool refundRecorded)
    {
        if(State=="Refunded")return;
        if(State=="Captured")
        {
            if(!refundRecorded)throw new InvalidOperationException("Captured payment requires durable refund evidence.");
            State="Refunded";
        }
        else State="Cancelled";
    }
}
