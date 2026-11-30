using CommerceFlow.Contracts.Notifications.V1;
namespace CommerceFlow.Notifications.Application;

public interface IDeliveries
{
    Task<DeliveryAcceptedDto> SubmitAsync(string client,SubmitDeliveryRequest request,CancellationToken ct=default);
    Task<DeliveryStatusDto?> StatusAsync(string client,Guid id,CancellationToken ct=default);
    Task<int> DispatchAsync(int batchSize,CancellationToken ct=default);
}
public sealed record DeliveryMail(Guid DeliveryId,string Email,string Token,DateTimeOffset ExpiresAtUtc);
public interface IDeliverySink
{
    Task WriteAsync(DeliveryMail mail,CancellationToken ct);
    Task PurgeExpiredAsync(DateTimeOffset now,CancellationToken ct);
}
public sealed class DeliveryConflictException : Exception;
public sealed class DeliveryHiddenException : Exception;
