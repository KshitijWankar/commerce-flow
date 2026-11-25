using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommerceFlow.Infrastructure.Persistence.Configurations;

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> category)
    {
        category.ToTable("Categories", "catalog");
        category.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        category.HasKey(x => x.Id);
        category.Property(x => x.Id).ValueGeneratedNever();
        category.Property(x => x.Name).HasMaxLength(100).IsRequired();
        category.Property(x => x.Slug).HasMaxLength(160).IsRequired();
        category.HasIndex(x => x.Slug).IsUnique();
    }
}



