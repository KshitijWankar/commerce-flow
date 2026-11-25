using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommerceFlow.Infrastructure.Persistence.Configurations;

internal sealed class ProductVariantConfiguration : IEntityTypeConfiguration<ProductVariant>
{
    public void Configure(EntityTypeBuilder<ProductVariant> variant)
    {
        variant.ToTable("ProductVariants", "catalog",
            table => table.HasCheckConstraint("CK_ProductVariants_Price", "[Price] >= 0 AND [Currency] = 'INR'"));
        variant.HasKey(x => x.Id);
        variant.Property(x => x.Id).ValueGeneratedNever();
        variant.Property(x => x.Sku).HasMaxLength(64).IsRequired();
        variant.Property(x => x.Name).HasMaxLength(200).IsRequired();
        variant.Property(x => x.Price).HasPrecision(18, 2);
        variant.Property(x => x.Currency).HasColumnType("char(3)").IsRequired();
        variant.HasIndex(x => x.Sku).IsUnique();
        variant.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        variant.Property<byte[]>("RowVersion").IsRowVersion();
    }
}

