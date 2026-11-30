using CommerceFlow.Application.Commerce;
using CommerceFlow.Infrastructure.Distributed;
using System.Text.Json;
using CommerceFlow.Application.Administration;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Catalog;
using CommerceFlow.Domain.Administration;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.Infrastructure.Administration;

public sealed class SqlManagement(IDbContextFactory<CommerceFlowDbContext> factory, TimeProvider clock,ProcessingProfile? profile=null) : IManagement
{
    private static void Version<TEntity>(CommerceFlowDbContext db, TEntity entity, string version) where TEntity : class
    {
        var bytes = Convert.FromBase64String(version);
        if (bytes.Length != 8) throw new ArgumentException("Supply the resource's eight-byte rowversion.");
        db.Entry(entity).State = EntityState.Modified;
        db.Entry(entity).Property("RowVersion").OriginalValue = bytes;
    }
    private void Audit(CommerceFlowDbContext db, Guid actor, Guid resource, string action, string correlation, object details) =>
        db.AuditLogs.Add(new AuditLog(actor, resource, action, correlation, JsonSerializer.Serialize(details), clock.GetUtcNow()));

    public async Task<CatalogCategoryDto> CreateCategoryAsync(CreateCategoryRequest request, Guid actor, string correlation, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var category = new Category(Guid.NewGuid(), request.Name, request.Slug);
        db.Categories.Add(category);
        Audit(db, actor, category.Id, "CategoryCreated", correlation, new { category.Name, category.Slug });
        await db.SaveChangesAsync(ct);
        return new(category.Id, category.Name, category.Slug);
    }

    public async Task<ManagedProductDto> CreateProductAsync(CreateProductRequest request, Guid actor, string correlation, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Categories.AnyAsync(x => x.Id == request.CategoryId, ct)) throw new ResourceNotFoundException();
        var product = new Product(Guid.NewGuid(), request.CategoryId, request.Name, request.Slug, request.Description);
        var variant = new ProductVariant(Guid.NewGuid(), product.Id, request.Sku, request.Name, request.Price);
        db.AddRange(product,variant);
        if(profile?.Distributed==true)await DistributedCatalog.ProvisionAsync(db,variant.Id,request.InitialStock,actor,clock.GetUtcNow(),ct);
        else db.Add(new InventoryItem(Guid.NewGuid(),variant.Id,request.InitialStock,clock.GetUtcNow()));
        if(request.ImageKey is not null) db.ProductImages.Add(new ProductImage(product.Id,request.ImageKey));
        Audit(db, actor, product.Id, "ProductCreated", correlation, new { product.Name, variant.Sku, variant.Price, request.InitialStock,request.ImageKey });
        await db.SaveChangesAsync(ct);
        return await ProductAsync(product.Id, ct);
    }

    public async Task<ManagedProductDto> ProductAsync(Guid id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var product = await db.Products.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ResourceNotFoundException();
        var variants = await db.Variants.Where(x => x.ProductId == id).OrderBy(x => x.Id).ToListAsync(ct);
        return new(product.Id, product.CategoryId, product.Name, product.Slug, product.Description, product.IsDeleted,
            Convert.ToBase64String(db.Entry(product).Property<byte[]>("RowVersion").CurrentValue!),
            variants.Select(x => new ManagedVariantDto(x.Id, x.Sku, x.Name, x.Price, x.IsDeleted,
                Convert.ToBase64String(db.Entry(x).Property<byte[]>("RowVersion").CurrentValue!))).ToArray(),
            await db.ProductImages.Where(x=>x.ProductId==id).Select(x=>x.AssetKey).SingleOrDefaultAsync(ct) ?? "");
    }

    public async Task UpdateProductAsync(Guid id, EditProductRequest request, Guid actor, string correlation, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var product = await db.Products.SingleOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct) ?? throw new ResourceNotFoundException();
        if (!await db.Categories.AnyAsync(x => x.Id == request.CategoryId, ct)) throw new ResourceNotFoundException();
        Version(db, product, request.Version);
        product.UpdateDetails(request.CategoryId, request.Name, request.Description);
        if(request.ImageKey is not null)
        {
            var image=await db.ProductImages.FindAsync([id],ct);
            if(image is null) db.ProductImages.Add(new ProductImage(id,request.ImageKey)); else image.Change(request.ImageKey);
        }
        Audit(db, actor, id, "ProductUpdated", correlation, new { product.Name, product.CategoryId,request.ImageKey });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteProductAsync(Guid id, VersionRequest request, Guid actor, string correlation, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var product = await db.Products.SingleOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct) ?? throw new ResourceNotFoundException();
        Version(db, product, request.Version);
        product.Delete();
        Audit(db, actor, id, "ProductDeleted", correlation, new { product.Name });
        await db.SaveChangesAsync(ct);
    }

    public async Task PriceAsync(Guid productId, Guid variantId, PriceRequest request, Guid actor, string correlation, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Products.AnyAsync(x => x.Id == productId && !x.IsDeleted, ct)) throw new ResourceNotFoundException();
        var variant = await db.Variants.SingleOrDefaultAsync(x => x.Id == variantId && x.ProductId == productId && !x.IsDeleted, ct)
            ?? throw new ResourceNotFoundException();
        Version(db, variant, request.Version);
        var before = variant.Price;
        variant.ChangePrice(request.Price);
        Audit(db, actor, variantId, "PriceChanged", correlation, new { Before = before, After = variant.Price });
        await db.SaveChangesAsync(ct);
    }

    public async Task<ManagedInventoryDto> InventoryAsync(Guid id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var item = await db.InventoryItems.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ResourceNotFoundException();
        return new(item.Id, item.VariantId, item.Available, item.Reserved, item.Sold, item.LowStockThreshold,
            Convert.ToBase64String(db.Entry(item).Property<byte[]>("RowVersion").CurrentValue!));
    }

    public async Task ReceiveAsync(Guid id, ReceiveStockRequest request, Guid actor, string correlation, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var item = await db.InventoryItems.Include(x => x.Movements).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new ResourceNotFoundException();
        Version(db, item, request.Version);
        item.Receive(request.Quantity, request.Reason, actor, clock.GetUtcNow());
        Audit(db, actor, id, "InventoryReceived", correlation, new { request.Quantity, request.Reason });
        await db.SaveChangesAsync(ct);
    }

    public async Task ThresholdAsync(Guid id, ThresholdRequest request, Guid actor, string correlation, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var item = await db.InventoryItems.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ResourceNotFoundException();
        Version(db, item, request.Version);
        item.SetLowStockThreshold(request.Threshold);
        Audit(db, actor, id, "StockThresholdChanged", correlation, new { request.Threshold });
        await db.SaveChangesAsync(ct);
    }

    public async Task<ManagedCategoryDto> CategoryAsync(Guid id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var category = await db.Categories.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ResourceNotFoundException();
        return new(category.Id, category.Name, category.Slug,
            Convert.ToBase64String(db.Entry(category).Property<byte[]>("RowVersion").CurrentValue!));
    }

    public async Task RenameCategoryAsync(Guid id, EditCategoryRequest request, Guid actor, string correlation, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var category = await db.Categories.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ResourceNotFoundException();
        Version(db, category, request.Version);
        category.Rename(request.Name);
        Audit(db, actor, id, "CategoryRenamed", correlation, new { category.Name });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteCategoryAsync(Guid id, VersionRequest request, Guid actor, string correlation, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var category = await db.Categories.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new ResourceNotFoundException();
        if (await db.Products.AnyAsync(x => x.CategoryId == id, ct))
            throw new ResourceConflictException("A category referenced by products cannot be deleted.");
        Version(db, category, request.Version);
        db.Categories.Remove(category);
        Audit(db, actor, id, "CategoryDeleted", correlation, new { category.Name });
        await db.SaveChangesAsync(ct);
    }

    public async Task<ManagedProductDto> CreateVariantAsync(Guid productId, CreateVariantRequest request, Guid actor, string correlation, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var product = await db.Products.SingleOrDefaultAsync(x => x.Id == productId && !x.IsDeleted, ct) ?? throw new ResourceNotFoundException();
        // Touch the versioned parent too: a concurrent retirement of the product
        // must not race a variant creation into the same aggregate.
        Version(db, product, request.ProductVersion);
        var variant = new ProductVariant(Guid.NewGuid(), product.Id, request.Sku, request.Name, request.Price);
        db.Add(variant);
        if(profile?.Distributed==true)await DistributedCatalog.ProvisionAsync(db,variant.Id,request.InitialStock,actor,clock.GetUtcNow(),ct);
        else db.Add(new InventoryItem(Guid.NewGuid(),variant.Id,request.InitialStock,clock.GetUtcNow()));
        Audit(db, actor, variant.Id, "VariantCreated", correlation, new { productId, variant.Sku, variant.Price, request.InitialStock });
        await db.SaveChangesAsync(ct);
        return await ProductAsync(productId, ct);
    }

    public async Task DeleteVariantAsync(Guid productId, Guid variantId, VersionRequest request, Guid actor, string correlation, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Products.AnyAsync(x => x.Id == productId && !x.IsDeleted, ct)) throw new ResourceNotFoundException();
        var variant = await db.Variants.SingleOrDefaultAsync(x => x.Id == variantId && x.ProductId == productId && !x.IsDeleted, ct)
            ?? throw new ResourceNotFoundException();
        Version(db, variant, request.Version);
        variant.Delete(); // History and existing reservations keep their references.
        Audit(db, actor, variant.Id, "VariantDeleted", correlation, new { productId, variant.Sku });
        await db.SaveChangesAsync(ct);
    }

    public async Task EditVariantAsync(Guid productId,Guid variantId,EditVariantRequest request,Guid actor,string correlation,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        if(!await db.Products.AnyAsync(x=>x.Id==productId && !x.IsDeleted,ct)) throw new ResourceNotFoundException();
        var variant=await db.Variants.SingleOrDefaultAsync(x=>x.Id==variantId && x.ProductId==productId && !x.IsDeleted,ct) ?? throw new ResourceNotFoundException();
        Version(db,variant,request.Version); variant.Rename(request.Name); variant.ChangePrice(request.Price);
        Audit(db,actor,variantId,"VariantUpdated",correlation,new { variant.Name,variant.Price });
        await db.SaveChangesAsync(ct);
    }
    public async Task AdjustAsync(Guid id,AdjustStockRequest request,Guid actor,string correlation,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        var stock=await db.InventoryItems.Include(x=>x.Movements).SingleOrDefaultAsync(x=>x.Id==id,ct) ?? throw new ResourceNotFoundException();
        Version(db,stock,request.Version); stock.Adjust(request.Delta,request.Reason,actor,clock.GetUtcNow());
        Audit(db,actor,id,"StockAdjusted",correlation,new { request.Delta,request.Reason });
        await db.SaveChangesAsync(ct);
    }
}




