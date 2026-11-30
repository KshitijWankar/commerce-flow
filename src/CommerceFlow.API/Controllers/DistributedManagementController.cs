using System.Security.Claims;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Infrastructure.Distributed;
using CommerceFlow.Infrastructure.Persistence;
using CommerceFlow.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.API.Controllers;

[ApiController, Authorize(Roles = "Administrator"), Route("api/v2/commerce/admin"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DistributedManagementController(IOwnedCommerceServices services, IDbContextFactory<CommerceFlowDbContext> factory, ReliableConsumer<CommerceFlowDbContext> consumer) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue("sub")!);
    [HttpGet("inventory")]
    public async Task<IReadOnlyList<StockStatusDto>> Inventory(CancellationToken ct)
    {
        var rows = await services.StockAsync(ct); await using var db = await factory.CreateDbContextAsync(ct); var ids = rows.Select(x => x.VariantId).ToArray();
        var names = await (from v in db.Variants join p in db.Products on v.ProductId equals p.Id where ids.Contains(v.Id) select new { v.Id, v.Sku, Name = p.Name + " / " + v.Name }).ToDictionaryAsync(x => x.Id, ct);
        return rows.Select(x => names.TryGetValue(x.VariantId, out var n) ? x with { Sku = n.Sku, Name = n.Name } : x).ToArray();
    }
    [HttpGet("inventory/{variant:guid}")] public async Task<IActionResult> Stock(Guid variant, CancellationToken ct) => await services.StockAsync(variant, ct) is { } item ? Ok(item) : NotFound();
    [HttpGet("inventory/{variant:guid}/movements")] public Task<IReadOnlyList<StockMovementDto>> Movements(Guid variant, CancellationToken ct) => services.MovementsAsync(variant, ct);
    [HttpPost("inventory/{variant:guid}/adjustments")]
    public async Task<StockStatusDto> Adjust(Guid variant, StockAdjustmentCommand command, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Variants.AnyAsync(x => x.Id == variant, ct)) throw new CommerceFlow.Application.Administration.ResourceNotFoundException();
        return await services.AdjustAsync(variant, command, Actor, ct);
    }
    [HttpGet("payments/{order:guid}")] public async Task<IActionResult> Payment(Guid order, CancellationToken ct) => await services.PaymentAsync(order, ct) is { } item ? Ok(item) : NotFound();
    [HttpGet("dashboard")]
    public async Task<DistributedDashboardDto> Dashboard(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct); var all = db.Set<CommerceFlow.Domain.Distributed.CheckoutProcess>();
        var money = db.Set<FinancialProjection>();
        return new(await all.CountAsync(ct), await all.CountAsync(x => x.Phase <= CommerceFlow.Domain.Distributed.CheckoutPhase.Capturing || x.Phase == CommerceFlow.Domain.Distributed.CheckoutPhase.Compensating, ct), await all.CountAsync(x => x.Phase == CommerceFlow.Domain.Distributed.CheckoutPhase.Confirmed, ct),
            await money.SumAsync(x => (decimal?)x.Captured, ct) ?? 0, await money.SumAsync(x => (decimal?)x.Refunded, ct) ?? 0, await money.MaxAsync(x => (DateTimeOffset?)x.UpdatedAtUtc, ct));
    }
    [HttpGet("messages/{owner}")]
    public async Task<IReadOnlyList<QuarantinedMessageDto>> Quarantine(string owner, CancellationToken ct)
    {
        if (owner != "ordering") return await services.QuarantineAsync(owner, ct);
        await using var db = await factory.CreateDbContextAsync(ct); return await db.Set<IncomingMessage>().Where(x => x.State == "Quarantined").OrderBy(x => x.CreatedAtUtc).Take(100).Select(x => new QuarantinedMessageDto(x.Id, x.Consumer, x.State, x.Failures, x.ErrorCode, x.CreatedAtUtc, x.Body != "")).ToListAsync(ct);
    }
    [HttpPost("messages/{owner}/{message:guid}/replay")]
    public async Task<IActionResult> Replay(string owner, Guid message, ReplayCommand request, CancellationToken ct)
    {
        if (owner == "ordering") await consumer.ReplayAsync(message, Actor, request.Reason, ct);
        else await services.ReplayAsync(owner, message, Actor, request.Reason, ct); return Accepted();
    }
}
public sealed record ReplayCommand([System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.StringLength(256)] string Reason);
