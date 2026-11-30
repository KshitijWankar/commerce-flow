using System.ComponentModel.DataAnnotations;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CommerceFlow.Web.Controllers;
[Authorize(Roles=CommerceRoles.Administrator),ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class AdminController(AccountApi api,IConfiguration? configuration=null) : Controller
{
    private async Task<T> Read<T>(string path,CancellationToken ct)
    {
        using var response=await api.SendAsync(HttpMethod.Get,"api/v1/admin/reports/"+path,null,await HttpContext.GetTokenAsync("access_token"),ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new HttpRequestException("Invalid report response.");
    }
    public override async Task OnActionExecutionAsync(ActionExecutingContext context,ActionExecutionDelegate next)
    {
        if(configuration?["Commerce:ProcessingProfile"]=="Distributed")
        {
            var action=context.ActionDescriptor.RouteValues["action"];
            if(action is "Index" or "Orders" or "Inventory" or "Movements")
            {context.Result=RedirectToAction(action=="Movements"?"Inventory":action,"DistributedAdmin");return;}
        }
        var result=await next();
        if(result.Exception is HttpRequestException or System.Text.Json.JsonException ||
            result.Exception is OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
        {
            Response.StatusCode=503; result.Result=View("ReportError"); result.ExceptionHandled=true;
        }
    }
    [HttpGet] public async Task<IActionResult> SystemStatus(CancellationToken ct)=>View(await Read<AdminHealthDto>("health",ct));
    [HttpGet] public async Task<IActionResult> Index(CancellationToken ct) => View(await Read<DashboardDto>("dashboard",ct));
    [HttpGet] public async Task<IActionResult> Orders([Range(1,10000)] int page=1,CancellationToken ct=default) =>
        !ModelState.IsValid ? BadRequest() : View(await Read<AdminPageDto<AdminOrderDto>>("orders?page="+page,ct));
    [HttpGet] public async Task<IActionResult> Customers([Range(1,10000)] int page=1,CancellationToken ct=default) =>
        !ModelState.IsValid ? BadRequest() : View(await Read<AdminPageDto<AdminCustomerDto>>("customers?page="+page,ct));
    [HttpGet] public async Task<IActionResult> Inventory([Range(1,10000)] int page=1,CancellationToken ct=default) =>
        !ModelState.IsValid ? BadRequest() : View(await Read<AdminPageDto<AdminStockDto>>("inventory?page="+page,ct));
    [HttpGet] public async Task<IActionResult> Audit([Range(1,10000)] int page=1,CancellationToken ct=default) =>
        !ModelState.IsValid ? BadRequest() : View(await Read<AdminPageDto<AdminAuditDto>>("audit?page="+page,ct));
    [HttpGet] public async Task<IActionResult> Movements(Guid id,[Range(1,10000)] int page=1,CancellationToken ct=default) =>
        !ModelState.IsValid ? BadRequest() : View(await Read<AdminPageDto<AdminMovementDto>>("inventory/"+id+"/movements?page="+page,ct));
}


