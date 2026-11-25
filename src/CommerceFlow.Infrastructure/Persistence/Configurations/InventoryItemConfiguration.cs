using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommerceFlow.Infrastructure.Persistence.Configurations;

internal sealed class InventoryItemConfiguration : IEntityTypeConfiguration<InventoryItem>
{
    public void Configure(EntityTypeBuilder<InventoryItem> stock)
    {
        stock.ToTable("InventoryItems", "inventory", table =>
            table.HasCheckConstraint("CK_InventoryItems_Stock", "[Available] >= 0 AND [Reserved] >= 0 AND [Sold] >= 0 AND [LowStockThreshold] >= 0"));
        stock.Property(x => x.LowStockThreshold).HasDefaultValue(5).ValueGeneratedNever();
        stock.HasKey(x => x.Id);
        stock.Property(x => x.Id).ValueGeneratedNever();
        stock.ToTable("InventoryItems", "inventory", table => table.HasCheckConstraint("CK_InventoryItems_Utc", "DATEPART(TZOFFSET, [CreatedAtUtc]) = 0"));
        stock.HasIndex(x => x.VariantId).IsUnique();
        stock.HasOne<ProductVariant>().WithOne().HasForeignKey<InventoryItem>(x => x.VariantId)
            .OnDelete(DeleteBehavior.Restrict);
        stock.Property<byte[]>("RowVersion").IsRowVersion();
        stock.HasMany(x => x.Movements).WithOne().HasForeignKey(x => x.InventoryItemId)
            .OnDelete(DeleteBehavior.Restrict);
        stock.Navigation(x => x.Movements).HasField("_movements")
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}



