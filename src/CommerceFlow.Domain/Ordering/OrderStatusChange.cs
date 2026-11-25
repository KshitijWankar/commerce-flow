using CommerceFlow.Domain.Common;

namespace CommerceFlow.Domain.Ordering;

public sealed class OrderStatusChange
{
    public Guid Id { get; private set; }
    public OrderStatus? From { get; private set; }
    public OrderStatus To { get; private set; }
    public DateTimeOffset OccurredAtUtc { get; private set; }
    public string Reason { get; private set; } = "";
    public string Actor { get; private set; } = "";
    public Guid CorrelationId { get; private set; }

    private OrderStatusChange() { }

    internal OrderStatusChange(OrderStatus? from, OrderStatus to, DateTimeOffset occurredAtUtc,
        string reason, string actor, Guid correlationId)
    {
        Id = Guid.NewGuid();
        From = from;
        To = to;
        OccurredAtUtc = Guard.Utc(occurredAtUtc, nameof(occurredAtUtc));
        Reason = Guard.Text(reason, 500, nameof(reason));
        Actor = Guard.Text(actor, 200, nameof(actor));
        CorrelationId = Guard.Id(correlationId, nameof(correlationId));
    }
}

