using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommerceFlow.Infrastructure.Persistence.Configurations;

internal sealed class InventoryReservationConfiguration : IEntityTypeConfiguration<InventoryReservation>
{
    public void Configure(EntityTypeBuilder<InventoryReservation> reservation)
    {
        reservation.ToTable("InventoryReservations", "inventory", table =>
        {
            table.HasCheckConstraint("CK_Reservations_Values", "[Quantity] > 0 AND [Status] BETWEEN 0 AND 4 AND [ExpiresAtUtc] > [CreatedAtUtc]");
            table.HasCheckConstraint("CK_Reservations_Utc", "DATEPART(TZOFFSET, [CreatedAtUtc]) = 0 AND DATEPART(TZOFFSET, [ExpiresAtUtc]) = 0");
        });
        reservation.HasKey(x => x.Id);
        reservation.Property(x => x.Id).ValueGeneratedNever();
        reservation.HasIndex(x => new { x.OrderId, x.InventoryItemId }).IsUnique();
        reservation.HasIndex(x => new { x.Status, x.ExpiresAtUtc });
        reservation.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        reservation.HasOne<InventoryItem>().WithMany().HasForeignKey(x => x.InventoryItemId).OnDelete(DeleteBehavior.Restrict);
        reservation.Property<byte[]>("RowVersion").IsRowVersion();
    }
}


