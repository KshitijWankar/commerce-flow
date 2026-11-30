using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Web.Models;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
namespace CommerceFlow.Web.Controllers;

[Authorize(Roles = CommerceRoles.Customer), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DistributedStoreController(AccountApi api, IDataProtectionProvider protection, IConfiguration configuration) : Controller
{
    public override void OnActionExecuting(ActionExecutingContext context)
    { if (configuration["Commerce:ProcessingProfile"] != "Distributed") context.Result = NotFound(); base.OnActionExecuting(context); }
    public override void OnActionExecuted(ActionExecutedContext context)
    {
        if (context.Exception is HttpRequestException error)
        {
            context.ExceptionHandled = true;
            context.Result = error.StatusCode is HttpStatusCode.Unauthorized ? Challenge() : error.StatusCode is HttpStatusCode.Forbidden ? Forbid() : error.StatusCode is HttpStatusCode.NotFound ? NotFound() :
                new ViewResult { ViewName = "Unavailable", StatusCode = 503 };
        }
        else if (context.Exception is JsonException or OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
        { context.ExceptionHandled = true; context.Result = new ViewResult { ViewName = "Unavailable", StatusCode = 503 }; }
        base.OnActionExecuted(context);
    }
    private string Owner => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private IDataProtector Protector => protection.CreateProtector("CommerceFlow.distributed-command.v1", Owner);
    private async Task<T> Read<T>(string path, CancellationToken ct)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "api/v2/commerce/" + path, null, await HttpContext.GetTokenAsync("access_token"), ct);
        response.EnsureSuccessStatusCode(); return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new JsonException();
    }
    [HttpGet] public async Task<IActionResult> Cart(CancellationToken ct) => View(await Read<CartDto>("cart", ct));
    [HttpPost]
    public async Task<IActionResult> Add(Guid variantId, [Range(1, 1000)] int quantity, CancellationToken ct)
    {
        if (!ModelState.IsValid || variantId == Guid.Empty) return BadRequest();
        var cart = await Read<CartDto>("cart", ct);
        using var response = await api.SendAsync(HttpMethod.Put, $"api/v2/commerce/cart/items/{variantId}", new CartItemRequest(quantity, cart.Version), await HttpContext.GetTokenAsync("access_token"), ct);
        response.EnsureSuccessStatusCode(); return RedirectToAction(nameof(Cart));
    }
    [HttpPost]
    public async Task<IActionResult> Quantity(Guid variantId, [Range(1, 1000)] int quantity, string version, bool remove, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        using var response = await api.SendAsync(remove ? HttpMethod.Delete : HttpMethod.Put, $"api/v2/commerce/cart/items/{variantId}", remove ? (object)new CartVersionRequest(version) : new CartItemRequest(quantity, version), await HttpContext.GetTokenAsync("access_token"), ct);
        response.EnsureSuccessStatusCode(); return RedirectToAction(nameof(Cart));
    }
    [HttpGet]
    public async Task<IActionResult> Checkout(CancellationToken ct)
    {
        var cart = await Read<CartDto>("cart", ct); if (cart.Items.Count == 0) return RedirectToAction(nameof(Cart));
        return View(new DistributedCheckoutForm { CartVersion = cart.Version, Quote = cart.Quote });
    }
    [HttpPost]
    public async Task<IActionResult> Checkout(DistributedCheckoutForm form, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(form);
        return await Execute("Checkout", Guid.Empty, form.Request(), null, ct);
    }
    [HttpGet] public async Task<IActionResult> Orders(CancellationToken ct) => View(await Read<List<DistributedOrderDto>>("orders", ct));
    [HttpGet] public async Task<IActionResult> Order(Guid id, CancellationToken ct) => View(await Read<DistributedOrderDto>($"orders/{id}", ct));
    [HttpGet] public async Task<IActionResult> Status(Guid id, CancellationToken ct) => Json(await Read<DistributedOrderDto>($"orders/{id}", ct));
    [HttpPost]
    public async Task<IActionResult> Payment(Guid id, [Required] string key, SimulatedPaymentOutcome outcome, bool settle, CancellationToken ct)
    { if (!ModelState.IsValid || !Enum.IsDefined(outcome)) return BadRequest(); return await Execute(settle ? "Settle" : "Pay", id, new PaymentRequest(key, outcome), null, ct); }
    [HttpPost]
    public async Task<IActionResult> Cancel(Guid id, [Required] string key, [Required, StringLength(256)] string reason, bool refund, CancellationToken ct)
    { if (!ModelState.IsValid) return BadRequest(); return await Execute(refund ? "Refund" : "Cancel", id, new OrderActionRequest(key, reason), null, ct); }
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Replay([Required, StringLength(65536)] string command, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        ProtectedCommerceCommand? parsed;
        try { parsed = JsonSerializer.Deserialize<ProtectedCommerceCommand>(Protector.Unprotect(command)); }
        catch (Exception error) when (error is CryptographicException or JsonException or FormatException) { return BadRequest(); }
        if (parsed is null || parsed.Owner != Owner || parsed.ExpiresAtUtc <= DateTimeOffset.UtcNow) return BadRequest();
        object? body = parsed.Kind switch
        {
            "Checkout" => JsonSerializer.Deserialize<CheckoutRequest>(parsed.Body),
            "Pay" or "Settle" => JsonSerializer.Deserialize<PaymentRequest>(parsed.Body),
            "Cancel" or "Refund" => JsonSerializer.Deserialize<OrderActionRequest>(parsed.Body),
            _ => null
        };
        return body is null ? BadRequest() : await Execute(parsed.Kind, parsed.OrderId, body, command, ct);
    }
    private async Task<IActionResult> Execute(string kind, Guid order, object body, string? original, CancellationToken ct)
    {
        var path = kind switch { "Checkout" => "checkout", "Pay" => $"orders/{order}/payment", "Settle" => $"orders/{order}/settlement", "Cancel" => $"orders/{order}/cancel", "Refund" => $"orders/{order}/refund", _ => throw new ArgumentException("Unknown recovery action.") };
        var command = original ?? Protector.Protect(JsonSerializer.Serialize(new ProtectedCommerceCommand(Owner, kind, order, JsonSerializer.Serialize(body, body.GetType()), DateTimeOffset.UtcNow.AddMinutes(30))));
        try
        {
            using var response = await api.SendAsync(HttpMethod.Post, "api/v2/commerce/" + path, body, await HttpContext.GetTokenAsync("access_token"), ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized) return Challenge(); if (response.StatusCode == HttpStatusCode.Forbidden) return Forbid();
            if (response.StatusCode == HttpStatusCode.NotFound) return NotFound();
            if (response.StatusCode == HttpStatusCode.Accepted)
            {
                var accepted = await response.Content.ReadFromJsonAsync<OperationAcceptedDto>(ct);
                if (accepted is not null && accepted.OrderId != Guid.Empty && accepted.OperationId != Guid.Empty && accepted.Status == "Accepted" &&
                    (order == Guid.Empty || order == accepted.OrderId) && accepted.Location == $"/api/v2/commerce/orders/{accepted.OrderId}")
                    return RedirectToAction(nameof(Order), new { id = accepted.OrderId });
            }
        }
        catch (HttpRequestException) { }
        catch (JsonException) { }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        return View("Retry", new DistributedRetryModel(command, "The request could not be confirmed. Inspect order history or resend this exact protected command. A conflict requires reviewing the cart or order; do not create a replacement payment."));
    }
}
