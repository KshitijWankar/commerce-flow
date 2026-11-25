using CommerceFlow.Domain.Common;

namespace CommerceFlow.Domain.Inventory;

public enum InventoryMovementKind { OpeningBalance, Reserved, Captured, Released, Expired, Received, Returned, Adjusted }

public sealed class InventoryMovement
{
    public Guid Id { get; private set; }
    public Guid InventoryItemId { get; private set; }
    public Guid? ReservationId { get; private set; }
    public Guid? OrderId { get; private set; }
    public InventoryMovementKind Kind { get; private set; }
    public int AvailableDelta { get; private set; }
    public int ReservedDelta { get; private set; }
    public int SoldDelta { get; private set; }
    public string? Reason { get; private set; }
    public Guid? ActorId { get; private set; }
    public DateTimeOffset OccurredAtUtc { get; private set; }

    private InventoryMovement() { }

    internal InventoryMovement(Guid itemId, Guid? reservationId, Guid? orderId,
        InventoryMovementKind kind, int availableDelta, int reservedDelta, int soldDelta,
        DateTimeOffset now, string? reason = null, Guid? actorId = null)
    {
        Reason = reason is null ? null : Guard.Text(reason, 256, nameof(reason));
        ActorId = actorId is null ? null : Guard.Id(actorId.Value, nameof(actorId));
        Id = Guid.NewGuid();
        InventoryItemId = Guard.Id(itemId, nameof(itemId));
        ReservationId = reservationId;
        OrderId = orderId;
        Kind = kind;
        AvailableDelta = availableDelta;
        ReservedDelta = reservedDelta;
        SoldDelta = soldDelta;
        OccurredAtUtc = Guard.Utc(now, nameof(now));
    }
}




