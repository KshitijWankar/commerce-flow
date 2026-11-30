using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Web.Models;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
namespace CommerceFlow.Web.Controllers;

[Authorize(Roles = "Administrator"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DistributedAdminController(AccountApi api, IDataProtectionProvider protection, IConfiguration configuration) : Controller
{
    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private IDataProtector Protector => protection.CreateProtector("CommerceFlow.distributed-admin-command.v1", Actor);
    public override void OnActionExecuting(ActionExecutingContext c) { if (configuration["Commerce:ProcessingProfile"] != "Distributed") c.Result = NotFound(); base.OnActionExecuting(c); }
    public override void OnActionExecuted(ActionExecutedContext c)
    {
        if (c.Exception is HttpRequestException or JsonException or OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
        { c.ExceptionHandled = true; c.Result = new ViewResult { ViewName = "Unavailable", StatusCode = 503 }; }
        base.OnActionExecuted(c);
    }
    private async Task<T> Read<T>(string path, CancellationToken ct)
    {
        using var r = await api.SendAsync(HttpMethod.Get, "api/v2/commerce/admin/" + path, null, await HttpContext.GetTokenAsync("access_token"), ct); r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<T>(ct) ?? throw new JsonException();
    }
    [HttpGet] public async Task<IActionResult> Index(CancellationToken ct) => View(await Read<DistributedDashboardDto>("dashboard", ct));
    [HttpGet] public async Task<IActionResult> Inventory(CancellationToken ct) => View(await Read<List<StockStatusDto>>("inventory", ct));
    [HttpGet]
    public async Task<IActionResult> Stock(Guid id, CancellationToken ct)
    {
        var stock = await Read<StockStatusDto>($"inventory/{id}", ct); var moves = await Read<List<StockMovementDto>>($"inventory/{id}/movements", ct);
        return View(new DistributedStockModel(stock, moves));
    }
    [HttpPost]
    public async Task<IActionResult> Adjust(Guid id, Guid operation, int delta, [Required, StringLength(256)] string reason, [Required] string version, int? threshold, CancellationToken ct)
    {
        if (!ModelState.IsValid || operation == Guid.Empty) return BadRequest();
        return await Execute("Adjust", id, new StockAdjustmentCommand(operation, delta, reason, version, threshold), null, ct);
    }
    [HttpGet] public async Task<IActionResult> Orders(CancellationToken ct) => View(await Read<List<DistributedOrderDto>>("orders", ct));
    [HttpGet] public async Task<IActionResult> Order(Guid id, CancellationToken ct) => View(await Read<DistributedOrderDto>($"orders/{id}", ct));
    [HttpPost]
    public async Task<IActionResult> Fulfill(Guid id, FulfillmentAction action, CancellationToken ct)
    { if (!ModelState.IsValid || !Enum.IsDefined(action)) return BadRequest(); return await Execute("Fulfill", id, new FulfillmentRequest(action), null, ct); }
    [HttpPost]
    public async Task<IActionResult> Cancel(Guid id, [Required] string key, [Required, StringLength(256)] string reason, bool refund, CancellationToken ct)
    { if (!ModelState.IsValid) return BadRequest(); return await Execute(refund ? "Refund" : "Cancel", id, new OrderActionRequest(key, reason), null, ct); }
    [HttpGet]
    public async Task<IActionResult> Messages(string owner = "ordering", CancellationToken ct = default)
    { if (owner is not ("ordering" or "inventory" or "payments")) return BadRequest(); return View(new DistributedMessagesModel(owner, await Read<List<QuarantinedMessageDto>>("messages/" + owner, ct))); }
    [HttpPost]
    public async Task<IActionResult> ReplayMessage(Guid id, string owner, [Required, StringLength(256)] string reason, CancellationToken ct)
    { if (!ModelState.IsValid || owner is not ("ordering" or "inventory" or "payments")) return BadRequest(); return await Execute("Replay-" + owner, id, new ReplayBody(reason), null, ct); }
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Retry([Required, StringLength(65536)] string command, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(); ProtectedCommerceCommand? saved;
        try { saved = JsonSerializer.Deserialize<ProtectedCommerceCommand>(Protector.Unprotect(command)); }
        catch (Exception error) when (error is CryptographicException or JsonException or FormatException) { return BadRequest(); }
        if (saved is null || saved.Owner != Actor || saved.ExpiresAtUtc <= DateTimeOffset.UtcNow) return BadRequest();
        object? body = saved.Kind switch
        {
            "Adjust" => JsonSerializer.Deserialize<StockAdjustmentCommand>(saved.Body),
            "Fulfill" => JsonSerializer.Deserialize<FulfillmentRequest>(saved.Body),
            "Cancel" or "Refund" => JsonSerializer.Deserialize<OrderActionRequest>(saved.Body),
            "Replay-ordering" or "Replay-inventory" or "Replay-payments" => JsonSerializer.Deserialize<ReplayBody>(saved.Body),
            _ => null
        };
        return body is null ? BadRequest() : await Execute(saved.Kind, saved.OrderId, body, command, ct);
    }
    private async Task<IActionResult> Execute(string kind, Guid id, object body, string? original, CancellationToken ct)
    {
        var path = kind switch
        {
            "Adjust" => $"inventory/{id}/adjustments",
            "Fulfill" => $"orders/{id}/fulfillment",
            "Cancel" => $"orders/{id}/cancel",
            "Refund" => $"orders/{id}/refund",
            "Replay-ordering" or "Replay-inventory" or "Replay-payments" => $"messages/{kind[7..]}/{id}/replay",
            _ => throw new ArgumentException()
        };
        var command = original ?? Protector.Protect(JsonSerializer.Serialize(new ProtectedCommerceCommand(Actor, kind, id, JsonSerializer.Serialize(body, body.GetType()), DateTimeOffset.UtcNow.AddMinutes(30))));
        try
        {
            using var response = await api.SendAsync(HttpMethod.Post, "api/v2/commerce/admin/" + path, body, await HttpContext.GetTokenAsync("access_token"), ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized) return Challenge(); if (response.StatusCode == HttpStatusCode.Forbidden) return Forbid();
            if (response.IsSuccessStatusCode)
            {
                if (kind == "Adjust")
                { var stock = await response.Content.ReadFromJsonAsync<StockStatusDto>(ct); if (stock?.VariantId == id) return RedirectToAction(nameof(Stock), new { id }); }
                else if (kind == "Fulfill") return RedirectToAction(nameof(Order), new { id });
                else if (kind.StartsWith("Replay-", StringComparison.Ordinal)) return RedirectToAction(nameof(Messages), new { owner = kind[7..] });
                else { var accepted = await response.Content.ReadFromJsonAsync<OperationAcceptedDto>(ct); if (accepted?.OrderId == id && accepted.Status == "Accepted") return RedirectToAction(nameof(Order), new { id }); }
            }
        }
        catch (HttpRequestException) { }
        catch (JsonException) { }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        return View("Retry", new DistributedRetryModel(command, "The outcome is uncertain or conflicted. Inspect current order/stock before resending this exact protected command; do not change its operation key."));
    }
    private sealed record ReplayBody(string Reason);
}
