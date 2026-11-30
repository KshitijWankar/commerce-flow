using CommerceFlow.Application.Commerce;
using CommerceFlow.Infrastructure.Distributed;
using System.ComponentModel.DataAnnotations;
using CommerceFlow.Application.Catalog;
using CommerceFlow.Contracts.Catalog;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.Infrastructure.Catalog;

public sealed class SqlCatalogQueries(IDbContextFactory<CommerceFlowDbContext> factory,ProcessingProfile? profile=null, Caching.CommerceReadCache? cache=null) : ICatalogQueries
{
    public async Task<CatalogPageDto> SearchAsync(CatalogSearchRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validator.ValidateObject(request, new ValidationContext(request), validateAllProperties: true);
        if (cache?.Enabled == true)
            return await cache.CatalogAsync("search", new { request.Page, request.PageSize, Search=request.Search?.Trim(), request.CategoryId, request.Sort }, () => new SqlCatalogQueries(factory, profile).SearchAsync(request, cancellationToken), cancellationToken);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var activeVariants =
            from variant in db.Variants
            where !variant.IsDeleted
            join stock in DistributedCatalog.Availability(db,profile?.Distributed==true) on variant.Id equals stock.VariantId into inventory
            from stock in inventory.DefaultIfEmpty()
            select new { variant.ProductId, variant.Price, Available = stock.Available ?? 0 };
        var summaries = activeVariants.GroupBy(x => x.ProductId)
            .Select(group => new
            {
                ProductId = group.Key,
                FromPrice = group.Min(x => x.Price),
                Available = group.Sum(x => (long)x.Available)
            });
        var products = db.Products.AsNoTracking().Where(x => !x.IsDeleted);
        if (request.CategoryId is Guid categoryId)
            products = products.Where(x => x.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            products = products.Where(x => x.Name.Contains(search));
        }
        var query = from product in products
                    join summary in summaries on product.Id equals summary.ProductId
                    join image in db.ProductImages on product.Id equals image.ProductId into artwork
                    from image in artwork.DefaultIfEmpty()
                    select new { product.Id, product.CategoryId, product.Name, product.Slug, summary.FromPrice, summary.Available,ImageKey=image==null ? "" : image.AssetKey };
        var count = await query.CountAsync(cancellationToken);
        var sorted = request.Sort switch
        {
            "price-asc" => query.OrderBy(x => x.FromPrice).ThenBy(x => x.Id),
            "price-desc" => query.OrderByDescending(x => x.FromPrice).ThenBy(x => x.Id),
            _ => query.OrderBy(x => x.Name).ThenBy(x => x.Id)
        };
        var items = await sorted.Skip((request.Page - 1) * request.PageSize).Take(request.PageSize)
            .Select(x => new CatalogProductDto(x.Id, x.CategoryId, x.Name, x.Slug, x.FromPrice, "INR", x.Available,x.ImageKey))
            .ToListAsync(cancellationToken);
        return new(items, request.Page, request.PageSize, count);
    }

    public async Task<CatalogProductDetailsDto?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (cache?.Enabled == true)
            return await cache.CatalogAsync("product", id, () => new SqlCatalogQueries(factory, profile).FindAsync(id, cancellationToken), cancellationToken);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (product is null) return null;
        var variants = await (from variant in db.Variants.AsNoTracking()
                              where variant.ProductId == id && !variant.IsDeleted
                              join stock in DistributedCatalog.Availability(db,profile?.Distributed==true) on variant.Id equals stock.VariantId into inventory
                              from stock in inventory.DefaultIfEmpty()
                              orderby variant.Price, variant.Id
                              select new CatalogVariantDto(variant.Id, variant.Sku, variant.Name,
                                  variant.Price, variant.Currency, stock.Available ?? 0))
            .ToListAsync(cancellationToken);
        // Products still being configured (no active variant) are not publicly listed.
        return variants.Count == 0 ? null :
            new(product.Id, product.CategoryId, product.Name, product.Slug, product.Description, variants,await db.ProductImages.Where(x=>x.ProductId==id).Select(x=>x.AssetKey).SingleOrDefaultAsync(cancellationToken) ?? "");
    }

    public async Task<IReadOnlyList<CatalogCategoryDto>> CategoriesAsync(CancellationToken cancellationToken = default)
    {
        if (cache?.Enabled == true)
            return await cache.CatalogAsync("categories", 0, () => new SqlCatalogQueries(factory, profile).CategoriesAsync(cancellationToken), cancellationToken);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Categories.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new CatalogCategoryDto(x.Id, x.Name, x.Slug)).ToListAsync(cancellationToken);
    }
}






