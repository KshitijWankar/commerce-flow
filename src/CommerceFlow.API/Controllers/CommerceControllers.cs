using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Contracts.Commerce;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CommerceFlow.API.Controllers;

[ApiController, Authorize(Policy = "Shop"), Route("api/v1/cart"),
 ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CartController(ICommerce commerce) : ControllerBase
{
    private Guid Customer => Guid.Parse(User.FindFirstValue("sub")!);
    [HttpGet] public Task<CartDto> Find(CancellationToken ct) => commerce.CartAsync(Customer, ct);
    [HttpPut("items/{variantId:guid}")]
    public Task<CartDto> Set(Guid variantId, CartItemRequest request, CancellationToken ct) => commerce.SetItemAsync(Customer, variantId, request, ct);
    [HttpDelete("items/{variantId:guid}")]
    public Task<CartDto> Remove(Guid variantId, [FromBody] CartVersionRequest request, CancellationToken ct) =>
        commerce.RemoveItemAsync(Customer, variantId, request, ct);
    [HttpDelete]
    public Task<CartDto> Clear([FromBody] CartVersionRequest request, CancellationToken ct) => commerce.RemoveItemAsync(Customer, null, request, ct);
    [HttpPost("checkout"), RequestSizeLimit(8192)]
    public async Task<ActionResult<CheckoutDto>> Checkout(CheckoutRequest request, CancellationToken ct)
    {
        var result = await commerce.CheckoutAsync(Customer, request, HttpContext.TraceIdentifier, ct);
        Response.Headers.Location = $"/api/v1/orders/{result.OrderId}";
        return Ok(result);
    }
}

[ApiController, Authorize(Policy = "Shop"), Route("api/v1/orders"),
 ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OrdersController(ICommerce commerce, IHostEnvironment environment, IConfiguration configuration) : ControllerBase
{
    private Guid Customer => Guid.Parse(User.FindFirstValue("sub")!);
    [HttpGet]
    public Task<OrderPageDto> List([Range(1,10000)] int page = 1, [Range(1,100)] int pageSize = 24, CancellationToken ct = default) =>
        commerce.OrdersAsync(Customer, page, pageSize, ct);
    private bool PaymentsEnabled => configuration.GetValue<bool?>("Commerce:EnableSimulatedPayments") ?? environment.IsDevelopment();
    [HttpGet("{id:guid}")] public Task<OrderDto> Find(Guid id, CancellationToken ct) => commerce.OrderAsync(Customer, id, ct);
    [HttpPost("{id:guid}/payment")]
    public async Task<ActionResult<PaymentDto>> Pay(Guid id, PaymentRequest request, CancellationToken ct) =>
        PaymentsEnabled ? Ok(await commerce.PayAsync(Customer, id, request, false, HttpContext.TraceIdentifier, ct)) :
        Problem(statusCode: 503, title: "Simulated payments are disabled.");
    [HttpPost("{id:guid}/payment/settle")]
    public async Task<ActionResult<PaymentDto>> Settle(Guid id, PaymentRequest request, CancellationToken ct) =>
        PaymentsEnabled ? Ok(await commerce.PayAsync(Customer, id, request, true, HttpContext.TraceIdentifier, ct)) :
        Problem(statusCode: 503, title: "Simulated payments are disabled.");
    [HttpPost("{id:guid}/cancel")]
    public Task<OrderActionDto> Cancel(Guid id, OrderActionRequest request, CancellationToken ct) => commerce.CancelAsync(Customer, id, request, false, HttpContext.TraceIdentifier, ct);
    [HttpPost("{id:guid}/refund")]
    public Task<OrderActionDto> Refund(Guid id, OrderActionRequest request, CancellationToken ct) => commerce.CancelAsync(Customer, id, request, true, HttpContext.TraceIdentifier, ct);
}

[ApiController, Authorize(Policy = "FulfillOrders"), Route("api/v1/admin/orders")]
public sealed class OrderFulfillmentController(ICommerce commerce) : ControllerBase
{
    [HttpPost("{id:guid}/fulfillment")]
    public async Task<IActionResult> Fulfill(Guid id, FulfillmentRequest request, CancellationToken ct)
    {
        await commerce.FulfillAsync(Guid.Parse(User.FindFirstValue("sub")!), id, request.Action, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }
}


