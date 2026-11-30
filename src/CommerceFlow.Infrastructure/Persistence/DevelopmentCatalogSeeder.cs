using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.Infrastructure.Persistence;

// Explicit development operation; never invoked automatically by the API.
// Caller must enforce Development environment and apply migrations first.
public static class DevelopmentCatalogSeeder
{
    public static async Task SeedAsync(CommerceFlowDbContext db, TimeProvider clock, CancellationToken cancellationToken = default,bool distributed=false)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if(distributed){Distributed.DistributedSchema.Validate(db.Database.GetConnectionString()!);if(await db.InventoryItems.AnyAsync(cancellationToken)||await db.Payments.AnyAsync(cancellationToken))throw new InvalidOperationException("Distributed seeding requires a dataset without legacy inventory or payment authority.");}
        var categoryId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        if (await db.Categories.FindAsync([categoryId], cancellationToken) is null)
            db.Categories.Add(new Category(categoryId, "Workspace essentials", "workspace-essentials"));

        var samples = new[]
        {
            (Key: 1, Name: "Compact mechanical keyboard", Slug: "compact-mechanical-keyboard", Sku: "CF-KB-01", Price: 3499m, Stock: 20),
            (Key: 2, Name: "USB-C desk hub", Slug: "usb-c-desk-hub", Sku: "CF-HUB-01", Price: 2499m, Stock: 12),
            (Key: 3, Name: "Studio wireless headphones", Slug: "studio-wireless-headphones", Sku: "CF-HP-01", Price: 5999m, Stock: 1)
        };
        foreach (var sample in samples)
        {
            var productId = Guid.Parse($"20000000-0000-0000-0000-{sample.Key:D12}");
            var variantId = Guid.Parse($"30000000-0000-0000-0000-{sample.Key:D12}");
            var stockId = Guid.Parse($"40000000-0000-0000-0000-{sample.Key:D12}");
            if (await db.Products.FindAsync([productId], cancellationToken) is null)
                db.Products.Add(new Product(productId, categoryId, sample.Name, sample.Slug, "Development demonstration product."));
            if (await db.Variants.FindAsync([variantId], cancellationToken) is null)
                db.Variants.Add(new ProductVariant(variantId, productId, sample.Sku, sample.Name, sample.Price));
            if(distributed)
                await Distributed.DistributedCatalog.ProvisionAsync(db,variantId,sample.Stock,Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"),clock.GetUtcNow(),cancellationToken);
            else if (await db.InventoryItems.FindAsync([stockId], cancellationToken) is null)
                db.InventoryItems.Add(new InventoryItem(stockId, variantId, sample.Stock, clock.GetUtcNow()));
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}


