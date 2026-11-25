using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Ordering;

namespace CommerceFlow.UnitTests;

public class CatalogAndOrderSnapshotTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
    private static ShippingAddress Address(string recipient = "Demo Customer") =>
        new(recipient, "12 Lake Road", "Floor 2", "Pune", "Maharashtra", "411001", "IN");
    private static OrderItem Line() => OrderItem.Snapshot(
        new ProductVariant(Guid.NewGuid(), Guid.NewGuid(), "CF-KB-01", "Keyboard", 3499m), 1);
    private static Order Create(ShippingAddress? address = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), [Line()], Now, address ?? Address());

    [Theory]
    [InlineData("Uppercase")]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    [InlineData("double--hyphen")]
    [InlineData("has spaces")]
    [InlineData("with/slash")]
    public void Category_rejects_invalid_slugs(string slug) =>
        Assert.Throws<ArgumentException>(() => new Category(Guid.NewGuid(), "Category", slug));

    [Fact]
    public void Product_name_changes_preserve_permalink_and_deletion_preserves_identity()
    {
        var category = new Category(Guid.NewGuid(), " Workspace ", " workspace ");
        var product = new Product(Guid.NewGuid(), category.Id, "Keyboard", "keyboard", "Compact keyboard");
        var id = product.Id;
        product.Rename("New keyboard name");
        product.Delete();
        product.Delete();
        Assert.Equal("Workspace", category.Name);
        Assert.Equal("workspace", category.Slug);
        Assert.Equal("keyboard", product.Slug);
        Assert.Equal(id, product.Id);
        Assert.True(product.IsDeleted);
    }

    [Fact]
    public void Invalid_rename_leaves_previous_name_intact()
    {
        var product = new Product(Guid.NewGuid(), Guid.NewGuid(), "Keyboard", "keyboard", "Compact keyboard");
        Assert.Throws<ArgumentException>(() => product.Rename(new string('a', 201)));
        Assert.Equal("Keyboard", product.Name);
    }

    [Fact]
    public void Order_owns_address_snapshot_independent_of_account_address_replacement()
    {
        var accountAddress = Address();
        var order = Create(accountAddress);
        accountAddress = Address("New recipient");
        Assert.Equal("Demo Customer", order.ShippingAddress.Recipient);
        Assert.Equal("New recipient", accountAddress.Recipient);
        Assert.NotSame(accountAddress, order.ShippingAddress);
    }

    [Fact]
    public void Orders_copy_shipping_values_instead_of_sharing_ef_owned_instances()
    {
        var address = Address();
        var first = Create(address);
        var second = Create(address);
        Assert.NotSame(address, first.ShippingAddress);
        Assert.NotSame(first.ShippingAddress, second.ShippingAddress);
        Assert.Equal(first.ShippingAddress.Line1, second.ShippingAddress.Line1);
    }

    [Fact]
    public void Reusing_an_input_line_does_not_share_persistence_identity_between_orders()
    {
        var line = Line();
        var first = new Order(Guid.NewGuid(), Guid.NewGuid(), [line], Now, Address());
        var second = new Order(Guid.NewGuid(), Guid.NewGuid(), [line], Now, Address());
        Assert.NotEqual(first.Items[0].Id, second.Items[0].Id);
        Assert.Equal(first.Total, second.Total);
    }

    [Fact]
    public void Shipping_requires_recipient_and_country_syntax()
    {
        Assert.Throws<ArgumentException>(() => Address(" "));
        Assert.Throws<ArgumentException>(() =>
            new ShippingAddress("Customer", "Road", null, "City", "Region", "100001", "in"));
        Assert.Throws<ArgumentException>(() =>
            new ShippingAddress("Customer", "Road", null, "City", "Region", "100001", "I"));
    }

    [Fact]
    public void Shipping_normalizes_empty_second_line()
    {
        var address = new ShippingAddress("Customer", "Road", " ", "City", "Region", "100001", "IN");
        Assert.Null(address.Line2);
    }

    [Fact]
    public void Missing_shipping_snapshot_is_rejected() =>
        Assert.Throws<ArgumentNullException>(() =>
            new Order(Guid.NewGuid(), Guid.NewGuid(), [Line()], Now, null!));

    [Fact]
    public void History_carries_authenticated_actor_and_correlation_supplied_by_use_case()
    {
        var order = Create();
        var correlationId = Guid.NewGuid();
        order.TransitionTo(OrderStatus.Cancelled, "Requested cancellation", Now,
            $"customer:{order.CustomerId:N}", correlationId);
        Assert.Equal($"customer:{order.CustomerId:N}", order.History[0].Actor);
        Assert.Equal(correlationId, order.History[1].CorrelationId);
        Assert.Equal(order.History[0].To, order.History[1].From);
        Assert.NotEqual(order.History[0].Id, order.History[1].Id);
    }

    [Fact]
    public void Invalid_history_metadata_cannot_change_status_or_append_history()
    {
        var order = Create();
        Assert.Throws<ArgumentException>(() => order.TransitionTo(OrderStatus.Cancelled,
            "Cancel", Now, " "));
        Assert.Throws<ArgumentException>(() => order.TransitionTo(OrderStatus.Cancelled,
            "Cancel", Now, "system:ordering", Guid.Empty));
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.Single(order.History);
    }

    [Fact]
    public void Order_number_is_stable_derived_from_unique_order_id()
    {
        var order = Create();
        Assert.Equal($"CF-{order.Id:N}".ToUpperInvariant(), order.OrderNumber);
        Assert.Equal(35, order.OrderNumber.Length);
        order.TransitionTo(OrderStatus.Cancelled, "Cancel", Now);
        Assert.Equal($"CF-{order.Id:N}".ToUpperInvariant(), order.OrderNumber);
    }
}

