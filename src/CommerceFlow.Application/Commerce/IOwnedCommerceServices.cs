using CommerceFlow.Contracts.Distributed.V1;
namespace CommerceFlow.Application.Commerce;
public sealed class OwnedServiceUnavailableException:Exception;
public interface IOwnedCommerceServices
{
    Task<IReadOnlyList<StockStatusDto>> StockAsync(CancellationToken ct=default);
    Task<StockStatusDto?> StockAsync(Guid variant,CancellationToken ct=default);
    Task<StockStatusDto> AdjustAsync(Guid variant,StockAdjustmentCommand command,Guid actor,CancellationToken ct=default);
    Task<IReadOnlyList<StockMovementDto>> MovementsAsync(Guid variant,CancellationToken ct=default);
    Task<ReservationStatusDto?> ReservationAsync(Guid order,CancellationToken ct=default);
    Task<PaymentStatusDto?> PaymentAsync(Guid order,CancellationToken ct=default);
    Task<IReadOnlyList<QuarantinedMessageDto>> QuarantineAsync(string owner,CancellationToken ct=default);
    Task ReplayAsync(string owner,Guid message,Guid actor,string reason,CancellationToken ct=default);
}
