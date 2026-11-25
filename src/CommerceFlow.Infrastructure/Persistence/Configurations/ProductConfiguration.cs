using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommerceFlow.Infrastructure.Persistence.Configurations;

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> product)
    {
        product.ToTable("Products", "catalog");
        product.HasKey(x => x.Id);
        product.Property(x => x.Id).ValueGeneratedNever();
        product.Property(x => x.Name).HasMaxLength(200).IsRequired();
        product.Property(x => x.Slug).HasMaxLength(160).IsRequired();
        product.Property(x => x.Description).HasMaxLength(4000).IsRequired();
        product.HasIndex(x => x.Slug).IsUnique();
        product.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        product.Property<byte[]>("RowVersion").IsRowVersion();
        // Explicit filters at query boundaries avoid hiding historical references.
        // Deleted products must be excluded by customer catalog/checkout use cases.
    }
}

