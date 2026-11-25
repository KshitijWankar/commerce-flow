using CommerceFlow.Contracts.Catalog;
namespace CommerceFlow.Web.Models;
public sealed record StoreModel(CatalogSearchRequest Search, CatalogPageDto? Products,
    IReadOnlyList<CatalogCategoryDto> Categories, bool Unavailable = false);

