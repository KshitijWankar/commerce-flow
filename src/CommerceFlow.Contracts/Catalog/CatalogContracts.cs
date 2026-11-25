using System.ComponentModel.DataAnnotations;

namespace CommerceFlow.Contracts.Catalog;

public sealed class CatalogSearchRequest
{
    [Range(1, 10000)] public int Page { get; init; } = 1;
    [Range(1, 100)] public int PageSize { get; init; } = 24;
    [StringLength(100)] public string? Search { get; init; }
    public Guid? CategoryId { get; init; }
    [Required, RegularExpression("^(name|price-asc|price-desc)$")]
    public string Sort { get; init; } = "name";
}

public sealed record CatalogProductDto(Guid Id, Guid CategoryId, string Name, string Slug,
    decimal FromPrice, string Currency, long Available, string ImageKey="");

public sealed record CatalogPageDto(IReadOnlyList<CatalogProductDto> Items, int Page, int PageSize, int TotalCount);
public sealed record CatalogVariantDto(Guid Id, string Sku, string Name, decimal Price, string Currency, int Available);
public sealed record CatalogProductDetailsDto(Guid Id, Guid CategoryId, string Name, string Slug,
    string Description, IReadOnlyList<CatalogVariantDto> Variants, string ImageKey="");
public sealed record CatalogCategoryDto(Guid Id, string Name, string Slug);



