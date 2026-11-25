using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;

namespace CommerceFlow.UnitTests;

public class CommerceRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
    private static ProductVariant Variant(decimal price = 1499.50m) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "KB-01", "Mechanical keyboard", price);
    private static ShippingAddress Address() => new("Demo Customer", "12 Lake Road", null, "Pune", "Maharashtra", "411001", "IN");
    private static Order NewOrder() =>
        new(Guid.NewGuid(), Guid.NewGuid(), [OrderItem.Snapshot(Variant(), 2)], Now, Address());
    private static InventoryItem Stock(int count = 1) => new(Guid.NewGuid(), Guid.NewGuid(), count, Now);

    [Fact]
    public void Prices_are_snapshotted_and_order_history_is_initialized()
    {
        var variant = Variant();
        var line = OrderItem.Snapshot(variant, 2);
        var order = new Order(Guid.NewGuid(), Guid.NewGuid(), [line], Now, Address());
        variant.ChangePrice(2000m);
        Assert.Equal(2999m, order.Total);
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.Single(order.History);
        Assert.Equal(1499.50m, line.UnitPrice);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1.001)]
    public void Invalid_prices_are_rejected(decimal price) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Variant(price));

    [Fact]
    public void Order_rejects_empty_and_duplicate_lines()
    {
        Assert.Throws<ArgumentException>(() => new Order(Guid.NewGuid(), Guid.NewGuid(), [], Now, Address()));
        var variant = Variant();
        Assert.Throws<ArgumentException>(() => new Order(Guid.NewGuid(), Guid.NewGuid(),
            [OrderItem.Snapshot(variant, 1), OrderItem.Snapshot(variant, 2)], Now, Address()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public void Invalid_quantity_is_rejected(int quantity) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => OrderItem.Snapshot(Variant(), quantity));

    [Fact]
    public void Deleted_variant_cannot_be_ordered()
    {
        var variant = Variant();
        variant.Delete();
        Assert.Throws<InvalidOperationException>(() => OrderItem.Snapshot(variant, 1));
    }

    [Fact]
    public void Full_order_lifecycle_records_every_transition()
    {
        var order = NewOrder();
        foreach (var next in new[] { OrderStatus.InventoryReserved, OrderStatus.PaymentPending,
            OrderStatus.Confirmed, OrderStatus.Processing, OrderStatus.Shipped, OrderStatus.Delivered,
            OrderStatus.Refunded })
            order.TransitionTo(next, "Verified business preconditions by use case", Now);
        Assert.Equal(OrderStatus.Refunded, order.Status);
        Assert.Equal(8, order.History.Count);
        Assert.Throws<InvalidOperationException>(() => order.TransitionTo(OrderStatus.Pending, "Replay", Now));
    }

    [Fact]
    public void All_transition_pairs_match_documented_graph()
    {
        var permitted = new HashSet<(OrderStatus, OrderStatus)>
        {
            (OrderStatus.Pending, OrderStatus.InventoryReserved), (OrderStatus.Pending, OrderStatus.Failed),
            (OrderStatus.Pending, OrderStatus.Cancelled), (OrderStatus.InventoryReserved, OrderStatus.PaymentPending),
            (OrderStatus.InventoryReserved, OrderStatus.Failed), (OrderStatus.InventoryReserved, OrderStatus.Cancelled),
            (OrderStatus.PaymentPending, OrderStatus.Confirmed), (OrderStatus.PaymentPending, OrderStatus.Failed),
            (OrderStatus.PaymentPending, OrderStatus.Cancelled), (OrderStatus.Confirmed, OrderStatus.Processing),
            (OrderStatus.Confirmed, OrderStatus.Refunded), (OrderStatus.Processing, OrderStatus.Shipped),
            (OrderStatus.Shipped, OrderStatus.Delivered), (OrderStatus.Delivered, OrderStatus.Refunded)
        };
        foreach (var from in Enum.GetValues<OrderStatus>())
        foreach (var to in Enum.GetValues<OrderStatus>())
            Assert.Equal(permitted.Contains((from, to)), Order.CanTransition(from, to));
    }

    [Fact]
    public void Invalid_transition_leaves_order_unchanged()
    {
        var order = NewOrder();
        Assert.Throws<InvalidOperationException>(() => order.TransitionTo(OrderStatus.Delivered, "Skip", Now));
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.Single(order.History);
    }

    [Fact]
    public void History_rejects_backdated_or_non_utc_timestamps()
    {
        var order = NewOrder();
        Assert.Throws<ArgumentException>(() => order.TransitionTo(OrderStatus.Cancelled, "Cancel", Now.AddSeconds(-1)));
        Assert.Throws<ArgumentException>(() => order.TransitionTo(OrderStatus.Cancelled, "Cancel", Now.ToOffset(TimeSpan.FromHours(5.5))));
        Assert.Single(order.History);
    }

    [Fact]
    public void Reservation_rejects_insufficient_stock_without_mutation()
    {
        var item = Stock();
        Assert.Throws<InvalidOperationException>(() => item.Reserve(Guid.NewGuid(), Guid.NewGuid(), 2, Now, TimeSpan.FromMinutes(10)));
        Assert.Equal(1, item.Available);
        Assert.Equal(0, item.Reserved);
    }

    [Fact]
    public void Invalid_reservation_id_does_not_decrement_stock()
    {
        var item = Stock();
        Assert.Throws<ArgumentException>(() => item.Reserve(Guid.Empty, Guid.NewGuid(), 1, Now, TimeSpan.FromMinutes(10)));
        Assert.Equal(1, item.Available);
    }

    [Fact]
    public void Capture_moves_reserved_to_sold_once()
    {
        var item = Stock();
        var reservation = item.Reserve(Guid.NewGuid(), Guid.NewGuid(), 1, Now, TimeSpan.FromMinutes(10));
        Assert.True(reservation.Capture(item, Now));
        Assert.False(reservation.Capture(item, Now.AddSeconds(1)));
        Assert.Equal((0, 0, 1), (item.Available, item.Reserved, item.Sold));
        Assert.Throws<InvalidOperationException>(() => reservation.Release(item, Now));
    }

    [Fact]
    public void Release_is_idempotent_and_restores_inventory()
    {
        var item = Stock();
        var reservation = item.Reserve(Guid.NewGuid(), Guid.NewGuid(), 1, Now, TimeSpan.FromMinutes(10));
        Assert.True(reservation.Release(item, Now));
        Assert.False(reservation.Release(item, Now));
        Assert.Equal((1, 0, 0), (item.Available, item.Reserved, item.Sold));
        Assert.Throws<InvalidOperationException>(() => reservation.Capture(item, Now));
    }

    [Fact]
    public void Expiry_boundary_prevents_capture_and_restores_stock_once()
    {
        var item = Stock();
        var reservation = item.Reserve(Guid.NewGuid(), Guid.NewGuid(), 1, Now, TimeSpan.FromMinutes(10));
        Assert.False(reservation.Expire(item, Now.AddMinutes(9)));
        Assert.Throws<InvalidOperationException>(() => reservation.Capture(item, Now.AddMinutes(10)));
        Assert.True(reservation.Expire(item, Now.AddMinutes(10)));
        Assert.False(reservation.Expire(item, Now.AddMinutes(11)));
        Assert.Equal((1, 0, 0), (item.Available, item.Reserved, item.Sold));
    }

    [Fact]
    public void Reservation_cannot_modify_different_stock()
    {
        var item = Stock();
        var other = Stock();
        var reservation = item.Reserve(Guid.NewGuid(), Guid.NewGuid(), 1, Now, TimeSpan.FromMinutes(10));
        Assert.Throws<InvalidOperationException>(() => reservation.Release(other, Now));
        Assert.Equal(ReservationStatus.Active, reservation.Status);
        Assert.Equal(1, item.Reserved);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(61)]
    public void Reservation_lifetime_is_bounded(int minutes)
    {
        var item = Stock();
        Assert.Throws<ArgumentOutOfRangeException>(() => item.Reserve(Guid.NewGuid(), Guid.NewGuid(), 1, Now, TimeSpan.FromMinutes(minutes)));
        Assert.Equal(1, item.Available);
    }
}



