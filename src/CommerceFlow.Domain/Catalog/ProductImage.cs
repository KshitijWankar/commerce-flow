using CommerceFlow.Domain.Common;
namespace CommerceFlow.Domain.Catalog;
// Curated original assets only. Arbitrary URLs/uploads are deliberately not accepted.
public sealed class ProductImage
{
    public Guid ProductId { get; private set; }
    public string AssetKey { get; private set; }="";
    private ProductImage() { }
    public ProductImage(Guid productId,string assetKey){ProductId=Guard.Id(productId,nameof(productId));Change(assetKey);}
    public void Change(string assetKey)
    {
        if(assetKey is not ("product" or "keyboard" or "hub" or "headphones")) throw new ArgumentException("Choose a supplied product illustration.",nameof(assetKey));
        AssetKey=assetKey;
    }
}

