using System.Security.Claims;
using CommerceFlow.API.Security;
using CommerceFlow.Application.Administration;
using CommerceFlow.Contracts.Administration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CommerceFlow.API.Controllers;

[ApiController, Authorize(Policy = ManagementPolicies.Inventory), Route("api/v1/admin/inventory")]
public sealed class InventoryManagementController(IManagement management) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue("sub")!);
    [HttpGet("{id:guid}")]
    public Task<ManagedInventoryDto> Find(Guid id, CancellationToken ct) => management.InventoryAsync(id, ct);
    [HttpPost("{id:guid}/receipts")]
    public async Task<IActionResult> Receive(Guid id, ReceiveStockRequest request, CancellationToken ct)
    {
        await management.ReceiveAsync(id, request, Actor, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }
    [HttpPut("{id:guid}/threshold")]
    public async Task<IActionResult> Threshold(Guid id, ThresholdRequest request, CancellationToken ct)
    {
        await management.ThresholdAsync(id, request, Actor, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }
}

