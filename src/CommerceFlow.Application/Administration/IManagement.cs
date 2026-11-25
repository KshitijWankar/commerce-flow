using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Catalog;
namespace CommerceFlow.Application.Administration;

public sealed class ResourceNotFoundException() : Exception("The resource was not found.") { }
public sealed class ResourceConflictException(string message) : Exception(message) { }
public interface IManagement
{
    Task EditVariantAsync(Guid productId,Guid variantId,EditVariantRequest request,Guid actor,string correlation,CancellationToken ct);
    Task AdjustAsync(Guid id,AdjustStockRequest request,Guid actor,string correlation,CancellationToken ct);
    Task<CatalogCategoryDto> CreateCategoryAsync(CreateCategoryRequest request, Guid actor, string correlation, CancellationToken ct);
    Task<ManagedProductDto> CreateProductAsync(CreateProductRequest request, Guid actor, string correlation, CancellationToken ct);
    Task<ManagedProductDto> ProductAsync(Guid id, CancellationToken ct);
    Task UpdateProductAsync(Guid id, EditProductRequest request, Guid actor, string correlation, CancellationToken ct);
    Task DeleteProductAsync(Guid id, VersionRequest request, Guid actor, string correlation, CancellationToken ct);
    Task PriceAsync(Guid productId, Guid variantId, PriceRequest request, Guid actor, string correlation, CancellationToken ct);
    Task<ManagedInventoryDto> InventoryAsync(Guid id, CancellationToken ct);
    Task ReceiveAsync(Guid id, ReceiveStockRequest request, Guid actor, string correlation, CancellationToken ct);
    Task ThresholdAsync(Guid id, ThresholdRequest request, Guid actor, string correlation, CancellationToken ct);
    Task<ManagedCategoryDto> CategoryAsync(Guid id, CancellationToken ct);
    Task RenameCategoryAsync(Guid id, EditCategoryRequest request, Guid actor, string correlation, CancellationToken ct);
    Task DeleteCategoryAsync(Guid id, VersionRequest request, Guid actor, string correlation, CancellationToken ct);
    Task<ManagedProductDto> CreateVariantAsync(Guid productId, CreateVariantRequest request, Guid actor, string correlation, CancellationToken ct);
    Task DeleteVariantAsync(Guid productId, Guid variantId, VersionRequest request, Guid actor, string correlation, CancellationToken ct);
}




