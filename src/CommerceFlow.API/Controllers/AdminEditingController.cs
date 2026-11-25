using System.Security.Claims;
using CommerceFlow.Application.Administration;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CommerceFlow.API.Controllers;
[ApiController,Authorize(Roles=CommerceRoles.Administrator),Route("api/v1/admin"),
 ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class AdminEditingController(IManagement management,IAdminCustomers customers,IAdminCommerce orders) : ControllerBase
{
    private Guid Actor=>Guid.Parse(User.FindFirstValue("sub")!);
    [HttpPut("products/{productId:guid}/variants/{variantId:guid}")]
    public async Task<IActionResult> Variant(Guid productId,Guid variantId,EditVariantRequest request,CancellationToken ct)
    { await management.EditVariantAsync(productId,variantId,request,Actor,HttpContext.TraceIdentifier,ct); return NoContent(); }
    [HttpPost("inventory/{id:guid}/adjustments")]
    public async Task<IActionResult> Adjust(Guid id,AdjustStockRequest request,CancellationToken ct)
    { await management.AdjustAsync(id,request,Actor,HttpContext.TraceIdentifier,ct);return NoContent(); }
    [HttpGet("customers/{id:guid}")] public Task<CustomerDetailDto> Customer(Guid id,CancellationToken ct)=>customers.FindAsync(id,ct);
    [HttpPut("customers/{id:guid}/state")]
    public async Task<IActionResult> State(Guid id,CustomerStateRequest request,CancellationToken ct)
    { await customers.SetStateAsync(id,request,Actor,HttpContext.TraceIdentifier,ct);return NoContent(); }
    [HttpGet("orders/{id:guid}")] public Task<OrderDto> Order(Guid id,CancellationToken ct)=>orders.OrderAsync(id,ct);
    [HttpPost("orders/{id:guid}/cancel")]
    public Task<OrderActionDto> Cancel(Guid id,OrderActionRequest request,CancellationToken ct)=>orders.CancelAsync(Actor,id,request,false,HttpContext.TraceIdentifier,ct);
    [HttpPost("orders/{id:guid}/refund")]
    public Task<OrderActionDto> Refund(Guid id,OrderActionRequest request,CancellationToken ct)=>orders.CancelAsync(Actor,id,request,true,HttpContext.TraceIdentifier,ct);
}

