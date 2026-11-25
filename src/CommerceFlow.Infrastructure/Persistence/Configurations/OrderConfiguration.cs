using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommerceFlow.Infrastructure.Persistence.Configurations;

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> order)
    {
        order.ToTable("Orders", "ordering", table =>
        {
            table.HasCheckConstraint("CK_Orders_Status", "[Status] BETWEEN 0 AND 9");
            table.HasCheckConstraint("CK_Orders_Utc", "DATEPART(TZOFFSET, [CreatedAtUtc]) = 0");
        });
        order.HasKey(x => x.Id);
        order.Property(x => x.Id).ValueGeneratedNever();
        order.Property(x => x.OrderNumber).HasMaxLength(35).IsRequired();
        order.HasIndex(x => x.OrderNumber).IsUnique();
        order.HasIndex(x => new { x.CustomerId, x.CreatedAtUtc });
        order.Property<byte[]>("RowVersion").IsRowVersion();
        // Derived from immutable lines. Persisted commercial totals/tax follow checkout.
        order.Ignore(x => x.Total);
        order.Ignore(x => x.Currency);
        order.OwnsOne(x => x.ShippingAddress, address =>
        {
            address.Property(x => x.Recipient).HasMaxLength(200).IsRequired();
            address.Property(x => x.Line1).HasMaxLength(200).IsRequired();
            address.Property(x => x.Line2).HasMaxLength(200);
            address.Property(x => x.City).HasMaxLength(100).IsRequired();
            address.Property(x => x.Region).HasMaxLength(100).IsRequired();
            address.Property(x => x.PostalCode).HasMaxLength(20).IsRequired();
            address.Property(x => x.CountryCode).HasColumnType("char(2)").IsRequired();
        });
        order.Navigation(x => x.ShippingAddress).IsRequired();
        order.HasMany(x => x.Items).WithOne().HasForeignKey("OrderId").OnDelete(DeleteBehavior.Restrict);
        order.Navigation(x => x.Items).HasField("_items").UsePropertyAccessMode(PropertyAccessMode.Field);
        order.HasMany(x => x.History).WithOne().HasForeignKey("OrderId").OnDelete(DeleteBehavior.Restrict);
        order.Navigation(x => x.History).HasField("_history").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

