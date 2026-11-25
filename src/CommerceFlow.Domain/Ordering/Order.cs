using CommerceFlow.Domain.Common;
namespace CommerceFlow.Domain.Ordering;



public sealed class Order
{
    private readonly List<OrderItem> _items = [];
    private readonly List<OrderStatusChange> _history = [];
    public Guid Id { get; private set; }
    public string OrderNumber { get; private set; } = "";
    public ShippingAddress ShippingAddress { get; private set; } = null!;
    public Guid CustomerId { get; private set; }
    public OrderStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public decimal Total => _items.Sum(item => item.Total);
    public string Currency => "INR";
    public IReadOnlyList<OrderItem> Items => _items.AsReadOnly();
    public IReadOnlyList<OrderStatusChange> History => _history.AsReadOnly();
    private Order() { }

    public Order(Guid id, Guid customerId, IEnumerable<OrderItem> items, DateTimeOffset now, ShippingAddress shippingAddress)
    {
        Id = Guard.Id(id, nameof(id));
        ArgumentNullException.ThrowIfNull(shippingAddress);
        ShippingAddress = shippingAddress.Copy();
        OrderNumber = "CF-" + id.ToString("N").ToUpperInvariant();
        CustomerId = Guard.Id(customerId, nameof(customerId));
        CreatedAtUtc = Guard.Utc(now, nameof(now));
        ArgumentNullException.ThrowIfNull(items);
        var snapshot = items.ToArray();
        if (snapshot.Length is < 1 or > 100 || snapshot.Any(item => item is null))
            throw new ArgumentException("Provide between 1 and 100 non-null order lines.", nameof(items));
        if (snapshot.Select(item => item.VariantId).Distinct().Count() != snapshot.Length)
            throw new ArgumentException("Merge duplicate variants before creating an order.", nameof(items));
        Guard.Price(snapshot.Sum(item => item.Total), nameof(items));
        _items.AddRange(snapshot.Select(item => item.CopyForOrder()));
        _history.Add(new(null, OrderStatus.Pending, now, "Order created", $"customer:{customerId:N}", id));
    }

    // Validates lifecycle only. Application use cases must verify payment, stock,
    // ownership and return evidence before requesting a transition.
    public void TransitionTo(OrderStatus next, string reason, DateTimeOffset now, string actor = "system:ordering", Guid? correlationId = null)
    {
        reason = Guard.Text(reason, 500, nameof(reason));
        Guard.Utc(now, nameof(now));
        if (now < _history[^1].OccurredAtUtc)
            throw new ArgumentException("History timestamps must be monotonic.", nameof(now));
        if (!CanTransition(Status, next))
            throw new InvalidOperationException($"Cannot transition from {Status} to {next}.");
        _history.Add(new(Status, next, now, reason, actor, correlationId ?? Id));
        Status = next;
    }

    public static bool CanTransition(OrderStatus from, OrderStatus to) => (from, to) switch
    {
        (OrderStatus.Pending, OrderStatus.InventoryReserved or OrderStatus.Failed or OrderStatus.Cancelled) => true,
        (OrderStatus.InventoryReserved, OrderStatus.PaymentPending or OrderStatus.Failed or OrderStatus.Cancelled) => true,
        (OrderStatus.PaymentPending, OrderStatus.Confirmed or OrderStatus.Failed or OrderStatus.Cancelled) => true,
        (OrderStatus.Confirmed, OrderStatus.Processing or OrderStatus.Refunded) => true,
        (OrderStatus.Processing, OrderStatus.Shipped) => true,
        (OrderStatus.Shipped, OrderStatus.Delivered) => true,
        (OrderStatus.Delivered, OrderStatus.Refunded) => true,
        _ => false
    };
}



