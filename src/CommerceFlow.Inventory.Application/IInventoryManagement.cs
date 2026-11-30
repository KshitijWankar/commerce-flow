using CommerceFlow.Contracts.Distributed.V1;
namespace CommerceFlow.Inventory.Application;
public interface IInventoryManagement
{
    Task<IReadOnlyList<StockStatusDto>> ListAsync(CancellationToken ct=default);
    Task<IReadOnlyList<StockMovementDto>> MovementsAsync(Guid variant,CancellationToken ct=default);
    Task<StockStatusDto?> FindAsync(Guid variant,CancellationToken ct=default);
    Task<StockStatusDto> AdjustAsync(Guid variant,StockAdjustmentRequest request,CancellationToken ct=default);
}
