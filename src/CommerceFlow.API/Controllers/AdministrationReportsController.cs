using System.ComponentModel.DataAnnotations;
using CommerceFlow.Application.Administration;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CommerceFlow.API.Controllers;
[ApiController,Authorize(Roles=CommerceRoles.Administrator),Route("api/v1/admin/reports"),
 ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class AdministrationReportsController(IAdministrationQueries queries) : ControllerBase
{
    [HttpGet("products")] public Task<AdminPageDto<AdminProductListDto>> Products([Range(1,10000)] int page=1,CancellationToken ct=default)=>queries.ProductsAsync(page,ct);
    [HttpGet("categories")] public Task<AdminPageDto<ManagedCategoryDto>> Categories([Range(1,10000)] int page=1,CancellationToken ct=default)=>queries.CategoriesAsync(page,ct);
    [HttpGet("resources/{id:guid}/audit")] public Task<AdminPageDto<AdminAuditDto>> Activity(Guid id,[Range(1,10000)] int page=1,CancellationToken ct=default)=>queries.ActivityAsync(id,page,ct);
    [HttpGet("health")] public Task<AdminHealthDto> Health(CancellationToken ct)=>queries.HealthAsync(ct);
    [HttpGet("dashboard")] public Task<DashboardDto> Dashboard(CancellationToken ct) => queries.DashboardAsync(ct);
    [HttpGet("orders")] public Task<AdminPageDto<AdminOrderDto>> Orders([Range(1,10000)] int page=1,CancellationToken ct=default) => queries.OrdersAsync(page,ct);
    [HttpGet("customers")] public Task<AdminPageDto<AdminCustomerDto>> Customers([Range(1,10000)] int page=1,CancellationToken ct=default) => queries.CustomersAsync(page,ct);
    [HttpGet("inventory")] public Task<AdminPageDto<AdminStockDto>> Inventory([Range(1,10000)] int page=1,CancellationToken ct=default) => queries.StocksAsync(page,ct);
    [HttpGet("audit")] public Task<AdminPageDto<AdminAuditDto>> Audit([Range(1,10000)] int page=1,CancellationToken ct=default) => queries.AuditsAsync(page,ct);
    [HttpGet("inventory/{id:guid}/movements")] public Task<AdminPageDto<AdminMovementDto>> Movements(Guid id,[Range(1,10000)] int page=1,CancellationToken ct=default) => queries.MovementsAsync(id,page,ct);
}




