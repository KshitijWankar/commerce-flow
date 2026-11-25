using CommerceFlow.Domain.Common;

namespace CommerceFlow.Domain.Inventory;

public sealed class InventoryItem
{
    private readonly List<InventoryMovement> _movements = [];
    public Guid Id { get; private set; }
    public Guid VariantId { get; private set; }
    public int Available { get; private set; }
    public int Reserved { get; private set; }
    public int Sold { get; private set; }
    public int LowStockThreshold { get; private set; } = 5;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public IReadOnlyList<InventoryMovement> Movements => _movements.AsReadOnly();
    private InventoryItem() { }

    public InventoryItem(Guid id, Guid variantId, int available, DateTimeOffset now)
    {
        Id = Guard.Id(id, nameof(id));
        VariantId = Guard.Id(variantId, nameof(variantId));
        CreatedAtUtc = Guard.Utc(now, nameof(now));
        if (available < 0) throw new ArgumentOutOfRangeException(nameof(available));
        Apply(new InventoryMovement(Id, null, null, InventoryMovementKind.OpeningBalance,
            available, 0, 0, now));
    }

    public InventoryReservation Reserve(Guid reservationId, Guid orderId, int quantity,
        DateTimeOffset now, TimeSpan lifetime)
    {
        Guard.Utc(now, nameof(now));
        if (quantity < 1) throw new ArgumentOutOfRangeException(nameof(quantity));
        if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(lifetime));
        if (Available < quantity) throw new InvalidOperationException("Insufficient inventory.");
        if (_movements.Any(movement => movement.ReservationId == reservationId))
            throw new InvalidOperationException("Reservation identifier was already used.");
        // Validate the reservation/deadline and movement before changing counters.
        var reservation = new InventoryReservation(reservationId, Id, orderId, quantity, now, now + lifetime);
        Apply(new InventoryMovement(Id, reservation.Id, orderId, InventoryMovementKind.Reserved,
            -quantity, quantity, 0, now));
        return reservation;
    }

    public void SetLowStockThreshold(int threshold)
    {
        if (threshold < 0) throw new ArgumentOutOfRangeException(nameof(threshold));
        LowStockThreshold = threshold;
    }

    public void Receive(int quantity, string reason, Guid actor, DateTimeOffset now)
    {
        if (quantity < 1 || (long)Available + Reserved + Sold + quantity > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(quantity));
        reason = Guard.Text(reason, 256, nameof(reason));
        Guard.Id(actor, nameof(actor));
        Apply(new InventoryMovement(Id, null, null, InventoryMovementKind.Received,
            quantity, 0, 0, now, reason, actor));
    }

    public void Adjust(int delta,string reason,Guid actor,DateTimeOffset now)
    {
        if(delta==0 || (long)Available+delta<0 || (long)Available+Reserved+Sold+delta>int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(delta),"Adjustment must change only available stock within valid bounds.");
        reason=Guard.Text(reason,256,nameof(reason)); Guard.Id(actor,nameof(actor));
        Apply(new InventoryMovement(Id,null,null,InventoryMovementKind.Adjusted,delta,0,0,now,reason,actor));
    }

    internal void Capture(InventoryReservation reservation, DateTimeOffset now) =>
        Apply(new InventoryMovement(Id, reservation.Id, reservation.OrderId,
            InventoryMovementKind.Captured, 0, -reservation.Quantity, reservation.Quantity, now));

    internal void Release(InventoryReservation reservation, DateTimeOffset now, bool expired) =>
        Apply(new InventoryMovement(Id, reservation.Id, reservation.OrderId,
            expired ? InventoryMovementKind.Expired : InventoryMovementKind.Released,
            reservation.Quantity, -reservation.Quantity, 0, now));

    internal void Return(InventoryReservation reservation, Guid actor, string reason, DateTimeOffset now)
    {
        Guard.Id(actor, nameof(actor)); Guard.Text(reason, 256, nameof(reason));
        Apply(new InventoryMovement(Id, reservation.Id, reservation.OrderId, InventoryMovementKind.Returned,
            reservation.Quantity, 0, -reservation.Quantity, now, reason, actor));
    }

    private void Apply(InventoryMovement movement)
    {
        if (movement.OccurredAtUtc < CreatedAtUtc)
            throw new ArgumentException("Movement precedes stock creation.");
        var available = checked(Available + movement.AvailableDelta);
        var reserved = checked(Reserved + movement.ReservedDelta);
        var sold = checked(Sold + movement.SoldDelta);
        if (available < 0 || reserved < 0 || sold < 0)
            throw new InvalidOperationException("Inventory counters cannot be negative.");
        _movements.Add(movement);
        Available = available;
        Reserved = reserved;
        Sold = sold;
    }
}




