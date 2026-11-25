using CommerceFlow.Domain.Inventory;

namespace CommerceFlow.UnitTests;

public class InventoryLedgerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
    private static InventoryItem Stock(int count = 10) => new(Guid.NewGuid(), Guid.NewGuid(), count, Now);
    private static InventoryReservation Reserve(InventoryItem item, int quantity = 2) =>
        item.Reserve(Guid.NewGuid(), Guid.NewGuid(), quantity, Now, TimeSpan.FromMinutes(10));

    private static void AssertReconciled(InventoryItem item)
    {
        Assert.Equal((long)item.Available, item.Movements.Sum(m => (long)m.AvailableDelta));
        Assert.Equal((long)item.Reserved, item.Movements.Sum(m => (long)m.ReservedDelta));
        Assert.Equal((long)item.Sold, item.Movements.Sum(m => (long)m.SoldDelta));
        Assert.All(item.Movements, movement => Assert.Equal(item.Id, movement.InventoryItemId));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(int.MaxValue)]
    public void Opening_balance_explains_starting_stock(int count)
    {
        var item = Stock(count);
        var movement = Assert.Single(item.Movements);
        Assert.Equal(InventoryMovementKind.OpeningBalance, movement.Kind);
        Assert.Null(movement.ReservationId);
        Assert.Null(movement.OrderId);
        Assert.Equal(Now, movement.OccurredAtUtc);
        AssertReconciled(item);
    }

    [Theory]
    [InlineData("capture", InventoryMovementKind.Captured)]
    [InlineData("release", InventoryMovementKind.Released)]
    [InlineData("expire", InventoryMovementKind.Expired)]
    public void Each_terminal_action_records_once_and_retains_business_identifiers(
        string action, InventoryMovementKind expected)
    {
        var item = Stock();
        var reservation = Reserve(item);
        var count = item.Movements.Count;
        bool Execute() => action switch
        {
            "capture" => reservation.Capture(item, Now.AddMinutes(1)),
            "release" => reservation.Release(item, Now.AddMinutes(1)),
            _ => reservation.Expire(item, Now.AddMinutes(10))
        };
        Assert.True(Execute());
        Assert.False(Execute());
        Assert.Equal(count + 1, item.Movements.Count);
        var terminal = item.Movements[^1];
        Assert.Equal(expected, terminal.Kind);
        Assert.Equal(reservation.Id, terminal.ReservationId);
        Assert.Equal(reservation.OrderId, terminal.OrderId);
        AssertReconciled(item);
    }

    [Fact]
    public void Mixed_reservations_reconcile_after_every_action()
    {
        var item = Stock(1000);
        var random = new Random(42);
        for (var index = 0; index < 100; index++)
        {
            var reservation = Reserve(item, random.Next(1, 6));
            AssertReconciled(item);
            switch (random.Next(3))
            {
                case 0: reservation.Capture(item, Now.AddMinutes(1)); break;
                case 1: reservation.Release(item, Now.AddMinutes(1)); break;
                default: reservation.Expire(item, Now.AddMinutes(10)); break;
            }
            AssertReconciled(item);
            Assert.Equal(1000, item.Available + item.Reserved + item.Sold);
            Assert.Equal(0, item.Reserved);
        }
        Assert.Equal(201, item.Movements.Count);
        Assert.Equal(item.Movements.Count, item.Movements.Select(m => m.Id).Distinct().Count());
    }

    [Fact]
    public void Reusing_reservation_id_cannot_decrement_stock_twice()
    {
        var item = Stock();
        var reservation = Reserve(item);
        Assert.Throws<InvalidOperationException>(() =>
            item.Reserve(reservation.Id, Guid.NewGuid(), 2, Now, TimeSpan.FromMinutes(10)));
        Assert.Equal((8, 2, 0), (item.Available, item.Reserved, item.Sold));
        Assert.Equal(2, item.Movements.Count);
        AssertReconciled(item);
    }

    [Fact]
    public void Insufficient_stock_cannot_append_movement()
    {
        var item = Stock(0);
        Assert.Throws<InvalidOperationException>(() => Reserve(item));
        Assert.Single(item.Movements);
        AssertReconciled(item);
    }

    [Fact]
    public void Backdated_reservation_leaves_ledger_and_stock_unchanged()
    {
        var item = Stock();
        Assert.Throws<ArgumentException>(() =>
            item.Reserve(Guid.NewGuid(), Guid.NewGuid(), 2, Now.AddTicks(-1), TimeSpan.FromMinutes(10)));
        Assert.Single(item.Movements);
        Assert.Equal(10, item.Available);
    }

    [Fact]
    public void Invalid_identifier_cannot_append_movement()
    {
        var item = Stock();
        Assert.Throws<ArgumentException>(() =>
            item.Reserve(Guid.Empty, Guid.NewGuid(), 1, Now, TimeSpan.FromMinutes(10)));
        Assert.Single(item.Movements);
        AssertReconciled(item);
    }

    [Fact]
    public void Failed_capture_at_deadline_does_not_append_movement()
    {
        var item = Stock();
        var reservation = Reserve(item);
        Assert.Throws<InvalidOperationException>(() => reservation.Capture(item, Now.AddMinutes(10)));
        Assert.Equal(2, item.Movements.Count);
        Assert.Equal(ReservationStatus.Active, reservation.Status);
        AssertReconciled(item);
    }

    [Fact]
    public void Captured_stock_cannot_be_released_or_expired_again()
    {
        var item = Stock();
        var reservation = Reserve(item);
        reservation.Capture(item, Now.AddMinutes(1));
        Assert.Throws<InvalidOperationException>(() => reservation.Release(item, Now.AddMinutes(2)));
        Assert.False(reservation.Expire(item, Now.AddMinutes(10)));
        Assert.Equal(3, item.Movements.Count);
        AssertReconciled(item);
    }

    [Fact]
    public void Maximum_stock_can_be_reserved_and_sold_without_overflow()
    {
        var item = Stock(int.MaxValue);
        var reservation = Reserve(item, int.MaxValue);
        reservation.Capture(item, Now.AddMinutes(1));
        Assert.Equal((0, 0, int.MaxValue), (item.Available, item.Reserved, item.Sold));
        AssertReconciled(item);
    }

    [Fact]
    public void Unrepresentable_deadline_cannot_mutate_stock()
    {
        var item = Stock();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            item.Reserve(Guid.NewGuid(), Guid.NewGuid(), 2, DateTimeOffset.MaxValue, TimeSpan.FromMinutes(10)));
        Assert.Single(item.Movements);
        Assert.Equal(10, item.Available);
    }
}

