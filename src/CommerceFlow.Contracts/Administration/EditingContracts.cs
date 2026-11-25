using System.ComponentModel.DataAnnotations;
namespace CommerceFlow.Contracts.Administration;
public sealed record EditVariantRequest([Required,StringLength(200)] string Name,
    [Range(typeof(decimal),"0","9999999999999999.99")] decimal Price,
    [Required,Base64String,StringLength(12,MinimumLength=12)] string Version);
public sealed record AdjustStockRequest(int Delta,[Required,StringLength(256)] string Reason,
    [Required,Base64String,StringLength(12,MinimumLength=12)] string Version);
public sealed record CustomerStateRequest(bool Active,[Required,StringLength(64)] string Version,[Required,StringLength(256)] string Reason);
public sealed record CustomerDetailDto(Guid Id,string Email,bool Active,string Version,bool Editable=true);
public sealed record AdminProductListDto(Guid Id,string Name,string Slug,bool Retired);


