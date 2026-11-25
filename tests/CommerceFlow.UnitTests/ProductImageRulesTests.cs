using CommerceFlow.Domain.Catalog;
namespace CommerceFlow.UnitTests;
public sealed class ProductImageRulesTests
{
    [Fact] public void Curated_image_selection_can_change_without_changing_product_identity()
    { var id=Guid.NewGuid();var image=new ProductImage(id,"keyboard");image.Change("headphones");Assert.Equal(id,image.ProductId);Assert.Equal("headphones",image.AssetKey); }
    [Theory] [InlineData("../secret")] [InlineData("https://example.test/image.svg")] [InlineData("data:image/svg+xml")]
    public void Arbitrary_paths_and_external_sources_are_rejected(string value)=>
        Assert.Throws<ArgumentException>(()=>new ProductImage(Guid.NewGuid(),value));
}

