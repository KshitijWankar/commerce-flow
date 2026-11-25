using CommerceFlow.Contracts.Catalog;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Infrastructure.Catalog;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.IntegrationTests;

[Trait("Category", "SqlServer")]
public sealed class SqlCatalogQueryTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Category_filter_and_price_pagination_use_database_ordering()
    {
        var category = new Category(Guid.NewGuid(), "Query tests", "query-" + Guid.NewGuid().ToString("N"));
        var low = new Product(Guid.NewGuid(), category.Id, "Low", "low-" + Guid.NewGuid().ToString("N"), "Description");
        var high = new Product(Guid.NewGuid(), category.Id, "High", "high-" + Guid.NewGuid().ToString("N"), "Description");
        var a = new ProductVariant(Guid.NewGuid(), low.Id, Guid.NewGuid().ToString("N"), "Low variant", 10m);
        var b = new ProductVariant(Guid.NewGuid(), high.Id, Guid.NewGuid().ToString("N"), "High variant", 20m);
        await using (var db = fixture.CreateDbContext())
        {
            db.AddRange(category, low, high, a, b,
                new InventoryItem(Guid.NewGuid(), a.Id, 3, Now), new InventoryItem(Guid.NewGuid(), b.Id, 0, Now));
            await db.SaveChangesAsync();
        }
        var queries = new SqlCatalogQueries(fixture);
        var first = await queries.SearchAsync(new() { CategoryId = category.Id, PageSize = 1, Sort = "price-desc" });
        var second = await queries.SearchAsync(new() { CategoryId = category.Id, PageSize = 1, Page = 2, Sort = "price-desc" });
        Assert.Equal(2, first.TotalCount);
        Assert.Equal(high.Id, Assert.Single(first.Items).Id);
        Assert.Equal(low.Id, Assert.Single(second.Items).Id);
        Assert.Equal(0L, first.Items[0].Available);
        Assert.Equal(3L, second.Items[0].Available);
    }

    [Fact]
    public async Task Soft_deleted_products_and_variants_are_hidden_in_list_and_details()
    {
        var category = new Category(Guid.NewGuid(), "Visibility", "visibility-" + Guid.NewGuid().ToString("N"));
        Product Make(string name) => new(Guid.NewGuid(), category.Id, name, Guid.NewGuid().ToString("N"), "Description");
        var visible = Make("Visible");
        var deleted = Make("Deleted");
        var unfinished = Make("No active variants");
        deleted.Delete();
        ProductVariant Variant(Guid productId, decimal price) => new(Guid.NewGuid(), productId,
            Guid.NewGuid().ToString("N"), "Variant", price);
        var good = Variant(visible.Id, 10m);
        var cheapDeleted = Variant(visible.Id, 1m);
        var deletedProductVariant = Variant(deleted.Id, 2m);
        var deletedOnly = Variant(unfinished.Id, 3m);
        cheapDeleted.Delete();
        deletedOnly.Delete();
        await using (var db = fixture.CreateDbContext())
        {
            db.AddRange(category, visible, deleted, unfinished, good, cheapDeleted, deletedProductVariant, deletedOnly,
                new InventoryItem(Guid.NewGuid(), good.Id, 3, Now),
                new InventoryItem(Guid.NewGuid(), cheapDeleted.Id, 100, Now));
            await db.SaveChangesAsync();
        }
        var queries = new SqlCatalogQueries(fixture);
        var list = await queries.SearchAsync(new() { CategoryId = category.Id });
        var result = Assert.Single(list.Items);
        Assert.Equal(visible.Id, result.Id);
        Assert.Equal(10m, result.FromPrice);
        Assert.Equal(3L, result.Available);
        Assert.Null(await queries.FindAsync(deleted.Id));
        Assert.Null(await queries.FindAsync(unfinished.Id));
        var detail = await queries.FindAsync(visible.Id);
        Assert.NotNull(detail);
        Assert.Equal(good.Id, Assert.Single(detail.Variants).Id);
    }

    [Fact]
    public async Task Missing_inventory_displays_zero_availability()
    {
        var category = new Category(Guid.NewGuid(), "Unstocked", "unstocked-" + Guid.NewGuid().ToString("N"));
        var product = new Product(Guid.NewGuid(), category.Id, "Unstocked", Guid.NewGuid().ToString("N"), "Description");
        var variant = new ProductVariant(Guid.NewGuid(), product.Id, Guid.NewGuid().ToString("N"), "Variant", 25m);
        await using (var db = fixture.CreateDbContext())
        {
            db.AddRange(category, product, variant);
            await db.SaveChangesAsync();
        }
        var queries = new SqlCatalogQueries(fixture);
        Assert.Equal(0L, Assert.Single((await queries.SearchAsync(new() { CategoryId = category.Id })).Items).Available);
        var detail = await queries.FindAsync(product.Id);
        Assert.NotNull(detail);
        Assert.Equal(0, Assert.Single(detail.Variants).Available);
    }

    [Fact]
    public async Task Search_treats_percent_as_literal_text_not_user_supplied_wildcard()
    {
        var category = new Category(Guid.NewGuid(), "Search", "search-" + Guid.NewGuid().ToString("N"));
        var literal = new Product(Guid.NewGuid(), category.Id, "USB% Hub", Guid.NewGuid().ToString("N"), "Description");
        var other = new Product(Guid.NewGuid(), category.Id, "USBC Hub", Guid.NewGuid().ToString("N"), "Description");
        await using (var db = fixture.CreateDbContext())
        {
            db.AddRange(category, literal, other,
                new ProductVariant(Guid.NewGuid(), literal.Id, Guid.NewGuid().ToString("N"), "Variant", 1m),
                new ProductVariant(Guid.NewGuid(), other.Id, Guid.NewGuid().ToString("N"), "Variant", 1m));
            await db.SaveChangesAsync();
        }
        var result = await new SqlCatalogQueries(fixture).SearchAsync(new() { CategoryId = category.Id, Search = "USB%" });
        Assert.Equal(literal.Id, Assert.Single(result.Items).Id);
    }
}

