using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Common;
namespace CommerceFlow.Domain.Ordering;

public sealed class OrderItem
{
    public Guid Id { get; private set; }
    public Guid VariantId { get; private set; }
    public string Sku { get; private set; } = "";
    public string Name { get; private set; } = "";
    public decimal UnitPrice { get; private set; }
    public string Currency { get; private set; } = "INR";
    public int Quantity { get; private set; }
    public decimal Total => UnitPrice * Quantity;
    private OrderItem() { }

    internal OrderItem CopyForOrder() => new()
    {
        Id = Guid.NewGuid(), VariantId = VariantId, Sku = Sku, Name = Name,
        UnitPrice = UnitPrice, Currency = Currency, Quantity = Quantity
    };

    public static OrderItem Snapshot(ProductVariant variant, int quantity)
    {
        ArgumentNullException.ThrowIfNull(variant);
        if (variant.IsDeleted) throw new InvalidOperationException("Deleted variants cannot be ordered.");
        if (quantity is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(quantity));
        Guard.Price(variant.Price * quantity, nameof(quantity));
        return new OrderItem
        {
            Id = Guid.NewGuid(), VariantId = variant.Id, Sku = variant.Sku,
            Name = variant.Name, UnitPrice = variant.Price, Currency = variant.Currency,
            Quantity = quantity
        };
    }
}


