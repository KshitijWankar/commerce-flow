using CommerceFlow.Contracts.Administration;
namespace CommerceFlow.Application.Administration;
public interface IAdministrationQueries
{
    Task<AdminPageDto<AdminProductListDto>> ProductsAsync(int page,CancellationToken ct);
    Task<AdminPageDto<ManagedCategoryDto>> CategoriesAsync(int page,CancellationToken ct);
    Task<AdminPageDto<AdminAuditDto>> ActivityAsync(Guid id,int page,CancellationToken ct);
    Task<AdminHealthDto> HealthAsync(CancellationToken ct);
    Task<DashboardDto> DashboardAsync(CancellationToken ct);
    Task<AdminPageDto<AdminOrderDto>> OrdersAsync(int page,CancellationToken ct);
    Task<AdminPageDto<AdminCustomerDto>> CustomersAsync(int page,CancellationToken ct);
    Task<AdminPageDto<AdminStockDto>> StocksAsync(int page,CancellationToken ct);
    Task<AdminPageDto<AdminAuditDto>> AuditsAsync(int page,CancellationToken ct);
    Task<AdminPageDto<AdminMovementDto>> MovementsAsync(Guid stockId,int page,CancellationToken ct);
}




