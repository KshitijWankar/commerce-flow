using System.ComponentModel.DataAnnotations;
namespace CommerceFlow.Contracts.Notifications.V1;

public sealed record SubmitDeliveryRequest(
    Guid DeliveryId,
    [Required,RegularExpression("^password-reset$")] string Purpose,
    [Required,EmailAddress,StringLength(254)] string Recipient,
    [Required,StringLength(4096,MinimumLength=1)] string Token,
    DateTimeOffset ExpiresAtUtc,
    [Required,StringLength(80),RegularExpression("^[A-Za-z0-9_.:-]+$")] string CorrelationId);
public sealed record DeliveryAcceptedDto(Guid Id,string State);
public sealed record DeliveryStatusDto(Guid Id,string State,int Attempts,DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? NextAttemptAtUtc,string? ErrorCode);
public static class DeliveryProtocol
{
    public const string Issuer="CommerceFlow.ServiceClients";
    public const string Audience="CommerceFlow.Notifications";
    public const string Client="commerce-api";
    public const string SubmitScope="delivery.submit";
    public const string ReadScope="delivery.read";
}
