using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommerceFlow.Infrastructure.Persistence.Configurations;

internal sealed class InventoryMovementConfiguration : IEntityTypeConfiguration<InventoryMovement>
{
    public void Configure(EntityTypeBuilder<InventoryMovement> movement)
    {
        movement.ToTable("InventoryMovements", "inventory", table =>
        {
            table.HasCheckConstraint("CK_Movements_ReceivedMetadata", "[Kind] <> 5 OR ([AvailableDelta] > 0 AND [ActorId] IS NOT NULL AND [Reason] IS NOT NULL AND LEN(LTRIM(RTRIM([Reason]))) > 0)");
            table.HasCheckConstraint("CK_Movements_Utc", "DATEPART(TZOFFSET, [OccurredAtUtc]) = 0");
            table.HasCheckConstraint("CK_Movements_Deltas",
                "([Kind] IN (0, 5) AND [AvailableDelta] >= 0 AND [ReservedDelta] = 0 AND [SoldDelta] = 0 AND [ReservationId] IS NULL AND [OrderId] IS NULL) OR " +
                "([Kind] = 7 AND [AvailableDelta] <> 0 AND [ReservedDelta] = 0 AND [SoldDelta] = 0 AND [ReservationId] IS NULL AND [OrderId] IS NULL AND [ActorId] IS NOT NULL AND [Reason] IS NOT NULL AND LEN(LTRIM(RTRIM([Reason]))) > 0) OR " +
                "([Kind] = 6 AND [AvailableDelta] > 0 AND [ReservedDelta] = 0 AND [SoldDelta] = -[AvailableDelta] AND [ReservationId] IS NOT NULL AND [OrderId] IS NOT NULL AND [ActorId] IS NOT NULL AND [Reason] IS NOT NULL) OR " +
                "([Kind] BETWEEN 1 AND 4 AND [ReservationId] IS NOT NULL AND [OrderId] IS NOT NULL AND (" +
                "([Kind] = 1 AND [AvailableDelta] < 0 AND [ReservedDelta] = -[AvailableDelta] AND [SoldDelta] = 0) OR " +
                "([Kind] = 2 AND [AvailableDelta] = 0 AND [ReservedDelta] < 0 AND [SoldDelta] = -[ReservedDelta]) OR " +
                "([Kind] IN (3, 4) AND [AvailableDelta] > 0 AND [ReservedDelta] = -[AvailableDelta] AND [SoldDelta] = 0)))");
        });
        movement.Property(x => x.Reason).HasMaxLength(256);
        movement.HasKey(x => x.Id);
        movement.Property(x => x.Id).ValueGeneratedNever();
        movement.HasIndex(x => new { x.InventoryItemId, x.OccurredAtUtc });
        movement.HasIndex(x => new { x.InventoryItemId, x.ReservationId, x.Kind })
            .IsUnique().HasFilter("[ReservationId] IS NOT NULL");
        movement.HasIndex(x => x.InventoryItemId, "UX_InventoryMovements_Opening")
            .IsUnique().HasFilter("[Kind] = 0");
        movement.HasOne<InventoryReservation>().WithMany().HasForeignKey(x => x.ReservationId)
            .OnDelete(DeleteBehavior.Restrict);
        movement.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}





