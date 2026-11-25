using CommerceFlow.Domain.Common;
namespace CommerceFlow.Domain.Cart;

public sealed class ShoppingCart
{
    private readonly List<CartItem> _items = [];
    public Guid Id { get; private set; }
    public Guid CustomerId { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public IReadOnlyList<CartItem> Items => _items.AsReadOnly();
    private ShoppingCart() { }
    public ShoppingCart(Guid customerId, DateTimeOffset now)
    {
        Id = Guid.NewGuid(); CustomerId = Guard.Id(customerId, nameof(customerId)); Touch(now);
    }
    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAtUtc;
    public void Set(Guid variantId, int quantity, DateTimeOffset now)
    {
        Guard.Id(variantId, nameof(variantId));
        if (quantity is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(quantity));
        var item = _items.SingleOrDefault(x => x.VariantId == variantId);
        if (item is null && _items.Count >= 100) throw new InvalidOperationException("Cart is limited to 100 lines.");
        Touch(now);
        if (item is null) _items.Add(new CartItem(variantId, quantity));
        else item.SetQuantity(quantity);
    }
    public void Remove(Guid variantId, DateTimeOffset now) { Touch(now); _items.RemoveAll(x => x.VariantId == variantId); }
    public void Clear(DateTimeOffset now) { Touch(now); _items.Clear(); }
    private void Touch(DateTimeOffset now)
    {
        Guard.Utc(now, nameof(now));
        if (now < UpdatedAtUtc) throw new ArgumentException("Cart time cannot move backwards.");
        var expiry = now.AddDays(30);
        UpdatedAtUtc = now; ExpiresAtUtc = expiry;
    }
}
public sealed class CartItem
{
    public Guid Id { get; private set; }
    public Guid VariantId { get; private set; }
    public int Quantity { get; private set; }
    private CartItem() { }
    internal CartItem(Guid variantId, int quantity) { Id = Guid.NewGuid(); VariantId = variantId; SetQuantity(quantity); }
    internal void SetQuantity(int quantity)
    {
        if (quantity is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(quantity));
        Quantity = quantity;
    }
}

