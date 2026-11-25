using CommerceFlow.Domain.Common;
namespace CommerceFlow.Domain.Payments;

public enum PaymentState { Pending, Succeeded, Failed }
public sealed class Payment
{
    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid CustomerId { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "INR";
    public PaymentState State { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? CompletedAtUtc { get; private set; }
    public string? Reason { get; private set; }
    private Payment() { }
    public Payment(Guid orderId, Guid customerId, decimal amount, DateTimeOffset now)
    {
        Id = Guid.NewGuid(); OrderId = Guard.Id(orderId, nameof(orderId)); CustomerId = Guard.Id(customerId, nameof(customerId));
        Amount = Guard.Price(amount, nameof(amount)); CreatedAtUtc = Guard.Utc(now, nameof(now));
    }
    public void Complete(bool succeeded, string reason, DateTimeOffset now)
    {
        Guard.Utc(now, nameof(now));
        reason = Guard.Text(reason, 256, nameof(reason));
        if (now < CreatedAtUtc) throw new ArgumentException("Payment completion precedes creation.");
        if (State != PaymentState.Pending) throw new InvalidOperationException("Payment is already terminal.");
        State = succeeded ? PaymentState.Succeeded : PaymentState.Failed; Reason = reason; CompletedAtUtc = now;
    }
}
public sealed class Refund
{
    public Guid Id { get; private set; }
    public Guid PaymentId { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid CustomerId { get; private set; }
    public decimal Amount { get; private set; }
    public string Reason { get; private set; } = "";
    public DateTimeOffset CreatedAtUtc { get; private set; }
    private Refund() { }
    public Refund(Payment payment, string reason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(payment);
        Guard.Utc(now, nameof(now));
        reason = Guard.Text(reason, 256, nameof(reason));
        if (payment.State != PaymentState.Succeeded || now < payment.CompletedAtUtc)
            throw new InvalidOperationException("Only captured payments can be refunded.");
        Id = Guid.NewGuid(); PaymentId = payment.Id; OrderId = payment.OrderId; CustomerId = payment.CustomerId;
        Amount = payment.Amount; Reason = reason; CreatedAtUtc = now;
    }
}

