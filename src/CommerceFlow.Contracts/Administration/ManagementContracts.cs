using System.ComponentModel.DataAnnotations;
namespace CommerceFlow.Contracts.Administration;

public sealed record CreateCategoryRequest(
    [Required, StringLength(100)] string Name,
    [Required, StringLength(160), RegularExpression("^[a-z0-9]+(-[a-z0-9]+)*$")] string Slug);
public sealed record CreateProductRequest(
    Guid CategoryId,
    [Required, StringLength(200)] string Name,
    [Required, StringLength(160), RegularExpression("^[a-z0-9]+(-[a-z0-9]+)*$")] string Slug,
    [Required, StringLength(4000)] string Description,
    [Required, StringLength(64)] string Sku,
    [Range(typeof(decimal), "0", "9999999999999999.99")] decimal Price,
    [Range(0, int.MaxValue)] int InitialStock,
    [RegularExpression("^(product|keyboard|hub|headphones)$")] string? ImageKey=null);
public sealed record EditProductRequest(
    Guid CategoryId,
    [Required, StringLength(200)] string Name,
    [Required, StringLength(4000)] string Description,
    [Required, Base64String, StringLength(12, MinimumLength = 12)] string Version,
    [RegularExpression("^(product|keyboard|hub|headphones)$")] string? ImageKey=null);
public sealed record VersionRequest(
    [Required, Base64String, StringLength(12, MinimumLength = 12)] string Version);
public sealed record PriceRequest(
    [Range(typeof(decimal), "0", "9999999999999999.99")] decimal Price,
    [Required, Base64String, StringLength(12, MinimumLength = 12)] string Version);
public sealed record ReceiveStockRequest(
    [Range(1, int.MaxValue)] int Quantity,
    [Required, StringLength(256)] string Reason,
    [Required, Base64String, StringLength(12, MinimumLength = 12)] string Version);
public sealed record ThresholdRequest(
    [Range(0, int.MaxValue)] int Threshold,
    [Required, Base64String, StringLength(12, MinimumLength = 12)] string Version);
public sealed record ManagedVariantDto(Guid Id, string Sku, string Name, decimal Price, bool IsDeleted, string Version);
public sealed record ManagedProductDto(Guid Id, Guid CategoryId, string Name, string Slug, string Description,
    bool IsDeleted, string Version, IReadOnlyList<ManagedVariantDto> Variants, string ImageKey="");
public sealed record ManagedInventoryDto(Guid Id, Guid VariantId, int Available, int Reserved, int Sold,
    int LowStockThreshold, string Version);



public sealed record ManagedCategoryDto(Guid Id, string Name, string Slug, string Version);
public sealed record EditCategoryRequest(
    [Required, StringLength(100)] string Name,
    [Required, Base64String, StringLength(12, MinimumLength = 12)] string Version);
public sealed record CreateVariantRequest(
    [Required, StringLength(200)] string Name,
    [Required, StringLength(64)] string Sku,
    [Range(typeof(decimal), "0", "9999999999999999.99")] decimal Price,
    [Range(0, int.MaxValue)] int InitialStock,
    [Required, Base64String, StringLength(12, MinimumLength = 12)] string ProductVersion);




