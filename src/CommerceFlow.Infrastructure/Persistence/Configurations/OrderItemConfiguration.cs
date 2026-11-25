using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommerceFlow.Infrastructure.Persistence.Configurations;

internal sealed class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> line)
    {
        line.ToTable("OrderItems", "ordering", table =>
            table.HasCheckConstraint("CK_OrderItems_Values",
                "[Quantity] BETWEEN 1 AND 1000 AND [UnitPrice] >= 0 AND [Currency] = 'INR'"));
        line.HasKey(x => x.Id);
        line.Property(x => x.Id).ValueGeneratedNever();
        line.Property<Guid>("OrderId");
        line.Property(x => x.Sku).HasMaxLength(64).IsRequired();
        line.Property(x => x.Name).HasMaxLength(200).IsRequired();
        line.Property(x => x.UnitPrice).HasPrecision(18, 2);
        line.Property(x => x.Currency).HasColumnType("char(3)").IsRequired();
        line.Ignore(x => x.Total);
        line.HasIndex("OrderId", nameof(OrderItem.VariantId)).IsUnique();
        line.HasOne<ProductVariant>().WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
    }
}

