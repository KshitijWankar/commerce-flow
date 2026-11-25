using CommerceFlow.Contracts.Catalog;

namespace CommerceFlow.Application.Catalog;

public interface ICatalogQueries
{
    Task<CatalogPageDto> SearchAsync(CatalogSearchRequest request, CancellationToken cancellationToken = default);
    Task<CatalogProductDetailsDto?> FindAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CatalogCategoryDto>> CategoriesAsync(CancellationToken cancellationToken = default);
}

