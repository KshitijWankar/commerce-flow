using System.ComponentModel.DataAnnotations;
using CommerceFlow.Contracts.Commerce;
namespace CommerceFlow.Web.Models;

public sealed class DistributedCheckoutForm
{
    [Required, StringLength(80, MinimumLength = 8)] public string IdempotencyKey { get; set; } = Guid.NewGuid().ToString("N");
    [Required] public string CartVersion { get; set; } = "";
    [Required] public string Quote { get; set; } = "";
    [Required, StringLength(200)] public string Recipient { get; set; } = "";
    [Required, StringLength(200)] public string Line1 { get; set; } = "";
    [StringLength(200)] public string? Line2 { get; set; }
    [Required, StringLength(100)] public string City { get; set; } = "";
    [Required, StringLength(100)] public string Region { get; set; } = "";
    [Required, StringLength(20)] public string PostalCode { get; set; } = "";
    [Required, RegularExpression("^[A-Z]{2}$")] public string CountryCode { get; set; } = "IN";
    public CheckoutRequest Request() => new(IdempotencyKey, CartVersion, Quote, new(Recipient, Line1, Line2, City, Region, PostalCode, CountryCode));
}
public sealed record DistributedRetryModel(string Command, string Message);
public sealed record ProtectedCommerceCommand(string Owner, string Kind, Guid OrderId, string Body, DateTimeOffset ExpiresAtUtc);
