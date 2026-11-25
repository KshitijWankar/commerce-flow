using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;

namespace CommerceFlow.UnitTests;

public class ManagementRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Received_stock_reconciles_with_ledger_and_keeps_actor_reason()
    {
        var stock = new InventoryItem(Guid.NewGuid(), Guid.NewGuid(), 3, Now);
        var actor = Guid.NewGuid();
        stock.Receive(7, "Supplier delivery", actor, Now.AddMinutes(1));
        Assert.Equal(10, stock.Available);
        Assert.Equal(InventoryMovementKind.Received, stock.Movements[^1].Kind);
        Assert.Equal(actor, stock.Movements[^1].ActorId);
        Assert.Equal("Supplier delivery", stock.Movements[^1].Reason);
        Assert.Equal((long)stock.Available, stock.Movements.Sum(x => (long)x.AvailableDelta));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void Invalid_receipt_is_atomic(int quantity)
    {
        var stock = new InventoryItem(Guid.NewGuid(), Guid.NewGuid(), 3, Now);
        Assert.Throws<ArgumentOutOfRangeException>(() => stock.Receive(quantity, "Delivery", Guid.NewGuid(), Now));
        Assert.Equal(3, stock.Available);
        Assert.Single(stock.Movements);
    }

    [Fact]
    public void Receipt_capacity_includes_reserved_and_sold_stock()
    {
        var stock = new InventoryItem(Guid.NewGuid(), Guid.NewGuid(), int.MaxValue, Now);
        var reservation = stock.Reserve(Guid.NewGuid(), Guid.NewGuid(), 2, Now, TimeSpan.FromMinutes(10));
        reservation.Capture(stock, Now);
        Assert.Throws<ArgumentOutOfRangeException>(() => stock.Receive(1, "Delivery", Guid.NewGuid(), Now));
        Assert.Equal((int.MaxValue - 2, 0, 2), (stock.Available, stock.Reserved, stock.Sold));
    }

    [Fact]
    public void Receipt_validation_does_not_append_invalid_audit_metadata()
    {
        var stock = new InventoryItem(Guid.NewGuid(), Guid.NewGuid(), 3, Now);
        Assert.Throws<ArgumentException>(() => stock.Receive(1, " ", Guid.NewGuid(), Now));
        Assert.Throws<ArgumentException>(() => stock.Receive(1, "Delivery", Guid.Empty, Now));
        Assert.Equal(3, stock.Available);
        Assert.Single(stock.Movements);
    }

    [Fact]
    public void Invalid_product_edit_cannot_partially_change_category()
    {
        var product = new Product(Guid.NewGuid(), Guid.NewGuid(), "Product", "product", "Description");
        var category = product.CategoryId;
        Assert.Throws<ArgumentException>(() => product.UpdateDetails(Guid.NewGuid(), "New name", " "));
        Assert.Equal(category, product.CategoryId);
        Assert.Equal("Product", product.Name);
    }

    [Fact]
    public void Threshold_is_nonnegative_and_zero_is_allowed()
    {
        var stock = new InventoryItem(Guid.NewGuid(), Guid.NewGuid(), 3, Now);
        stock.SetLowStockThreshold(0);
        Assert.Throws<ArgumentOutOfRangeException>(() => stock.SetLowStockThreshold(-1));
        Assert.Equal(0, stock.LowStockThreshold);
    }

    [Fact]
    public void Category_rename_preserves_permalink_and_rejects_invalid_names_atomically()
    {
        var category = new Category(Guid.NewGuid(), "Original", "stable-link");
        var id = category.Id;
        category.Rename("Renamed");
        Assert.Throws<ArgumentException>(() => category.Rename(" "));
        Assert.Equal("Renamed", category.Name);
        Assert.Equal("stable-link", category.Slug);
        Assert.Equal(id, category.Id);
    }
}


