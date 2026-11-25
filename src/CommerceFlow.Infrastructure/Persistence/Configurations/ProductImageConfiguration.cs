using CommerceFlow.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace CommerceFlow.Infrastructure.Persistence.Configurations;
internal sealed class ProductImageConfiguration : IEntityTypeConfiguration<ProductImage>
{
    public void Configure(EntityTypeBuilder<ProductImage> image)
    {
        image.ToTable("ProductImages","catalog",table=>table.HasCheckConstraint("CK_ProductImages_AssetKey","[AssetKey] IN ('product','keyboard','hub','headphones')"));
        image.HasKey(x=>x.ProductId);image.Property(x=>x.ProductId).ValueGeneratedNever();
        image.Property(x=>x.AssetKey).HasMaxLength(32).IsRequired();
        image.HasOne<Product>().WithOne().HasForeignKey<ProductImage>(x=>x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

