using CommerceFlow.Domain.Common;
namespace CommerceFlow.Domain.Inventory;

public enum ReservationStatus { Active, Captured, Released, Expired, Returned }

public sealed class InventoryReservation
{
    public Guid Id { get; private set; }
    public Guid InventoryItemId { get; private set; }
    public Guid OrderId { get; private set; }
    public int Quantity { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public ReservationStatus Status { get; private set; }
    private InventoryReservation() { }
    internal InventoryReservation(Guid id, Guid itemId, Guid orderId, int quantity,
        DateTimeOffset created, DateTimeOffset expires)
    {
        Id = Guard.Id(id, nameof(id));
        InventoryItemId = Guard.Id(itemId, nameof(itemId));
        OrderId = Guard.Id(orderId, nameof(orderId));
        Quantity = quantity;
        CreatedAtUtc = created;
        ExpiresAtUtc = expires;
    }

    public bool Capture(InventoryItem item, DateTimeOffset now)
    {
        Validate(item, now);
        if (Status == ReservationStatus.Captured) return false;
        if (Status != ReservationStatus.Active || now >= ExpiresAtUtc)
            throw new InvalidOperationException("Only live reservations can be captured.");
        item.Capture(this, now);
        Status = ReservationStatus.Captured;
        return true;
    }

    public bool Release(InventoryItem item, DateTimeOffset now)
    {
        Validate(item, now);
        if (Status is ReservationStatus.Released or ReservationStatus.Expired) return false;
        if (Status != ReservationStatus.Active)
            throw new InvalidOperationException("Captured stock requires a return, not release.");
        item.Release(this, now, expired: false); Status = ReservationStatus.Released;
        return true;
    }

    public bool Expire(InventoryItem item, DateTimeOffset now)
    {
        Validate(item, now);
        if (Status != ReservationStatus.Active || now < ExpiresAtUtc) return false;
        item.Release(this, now, expired: true); Status = ReservationStatus.Expired;
        return true;
    }

    public bool ReturnCaptured(InventoryItem item, Guid actor, string reason, DateTimeOffset now)
    {
        Validate(item, now);
        if (Status == ReservationStatus.Returned) return false;
        if (Status != ReservationStatus.Captured) throw new InvalidOperationException("Only captured stock can be returned.");
        item.Return(this, actor, reason, now);
        Status = ReservationStatus.Returned;
        return true;
    }

    private void Validate(InventoryItem item, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(item);
        Guard.Utc(now, nameof(now));
        if (now < CreatedAtUtc) throw new ArgumentException("Time precedes reservation creation.", nameof(now));
        if (item.Id != InventoryItemId || item.Reserved < Quantity && Status == ReservationStatus.Active)
            throw new InvalidOperationException("Reservation and stock do not match.");
    }
}



