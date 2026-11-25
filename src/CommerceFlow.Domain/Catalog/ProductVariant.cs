using CommerceFlow.Domain.Common;
namespace CommerceFlow.Domain.Catalog;

public sealed class ProductVariant
{
    public Guid Id { get; private set; }
    public Guid ProductId { get; private set; }
    public string Sku { get; private set; } = "";
    public string Name { get; private set; } = "";
    public decimal Price { get; private set; }
    public string Currency { get; private set; } = "INR";
    public bool IsDeleted { get; private set; }
    private ProductVariant() { }

    public ProductVariant(Guid id, Guid productId, string sku, string name, decimal price)
    {
        Id = Guard.Id(id, nameof(id));
        ProductId = Guard.Id(productId, nameof(productId));
        Sku = Guard.Text(sku, 64, nameof(sku));
        Name = Guard.Text(name, 200, nameof(name));
        ChangePrice(price);
    }

    public void ChangePrice(decimal price) => Price = Guard.Price(price, nameof(price));
    public void Rename(string name) => Name=Guard.Text(name,200,nameof(name));
    public void Delete() => IsDeleted = true;
}


