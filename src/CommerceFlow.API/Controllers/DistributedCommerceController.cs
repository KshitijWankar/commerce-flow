using System.Security.Claims;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Distributed.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace CommerceFlow.API.Controllers;

[ApiController, RequestSizeLimit(8192), Authorize(Policy = "Shop"), Route("api/v2/commerce"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DistributedCommerceController(IDistributedCommerce commerce, IHostEnvironment environment, IConfiguration configuration) : ControllerBase
{
    private Guid Customer => Guid.Parse(User.FindFirstValue("sub")!);
    private ActionResult<OperationAcceptedDto> Receipt(OperationAcceptedDto result) => Accepted(result.Location, result);
    [HttpGet("cart")] public Task<CartDto> Cart(CancellationToken ct) => commerce.CartAsync(Customer, ct);
    [HttpPut("cart/items/{variant:guid}")] public Task<CartDto> Set(Guid variant, CartItemRequest request, CancellationToken ct) => commerce.SetItemAsync(Customer, variant, request, ct);
    [HttpDelete("cart/items/{variant:guid}")] public Task<CartDto> Remove(Guid variant, [FromBody] CartVersionRequest request, CancellationToken ct) => commerce.RemoveAsync(Customer, variant, request, ct);
    [HttpPost("checkout")] public async Task<ActionResult<OperationAcceptedDto>> Checkout(CheckoutRequest request, CancellationToken ct) => Receipt(await commerce.CheckoutAsync(Customer, request, HttpContext.TraceIdentifier, ct));
    [HttpGet("orders")] public Task<IReadOnlyList<DistributedOrderDto>> Orders(CancellationToken ct) => commerce.ListAsync(Customer, ct: ct);
    [HttpGet("orders/{order:guid}")] public Task<DistributedOrderDto> Find(Guid order, CancellationToken ct) => commerce.FindAsync(Customer, order, ct: ct);
    private bool PaymentsEnabled => configuration.GetValue<bool?>("Commerce:EnableSimulatedPayments") ?? environment.IsDevelopment();
    [HttpPost("orders/{order:guid}/payment")] public async Task<ActionResult<OperationAcceptedDto>> Pay(Guid order, PaymentRequest request, CancellationToken ct) => PaymentsEnabled ? Receipt(await commerce.PayAsync(Customer, order, request, false, ct)) : Problem(statusCode: 503, title: "Simulated payments are disabled.");
    [HttpPost("orders/{order:guid}/settlement")] public async Task<ActionResult<OperationAcceptedDto>> Settle(Guid order, PaymentRequest request, CancellationToken ct) => PaymentsEnabled ? Receipt(await commerce.PayAsync(Customer, order, request, true, ct)) : Problem(statusCode: 503, title: "Simulated payments are disabled.");
    [HttpPost("orders/{order:guid}/cancel")] public async Task<ActionResult<OperationAcceptedDto>> Cancel(Guid order, OrderActionRequest request, CancellationToken ct) => Receipt(await commerce.CancelAsync(Customer, order, request, false, ct: ct));
    [HttpPost("orders/{order:guid}/refund")] public async Task<ActionResult<OperationAcceptedDto>> Refund(Guid order, OrderActionRequest request, CancellationToken ct) => Receipt(await commerce.CancelAsync(Customer, order, request, true, ct: ct));
}
[ApiController, Authorize(Policy = "FulfillOrders"), Route("api/v2/commerce/admin/orders"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DistributedOrderAdministrationController(IDistributedCommerce commerce) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue("sub")!);
    [HttpGet] public Task<IReadOnlyList<DistributedOrderDto>> List(CancellationToken ct) => commerce.ListAsync(Actor, true, ct);
    [HttpGet("{order:guid}")] public Task<DistributedOrderDto> Find(Guid order, CancellationToken ct) => commerce.FindAsync(Actor, order, true, ct);
    [HttpPost("{order:guid}/fulfillment")] public async Task<IActionResult> Fulfill(Guid order, FulfillmentRequest request, CancellationToken ct) { await commerce.FulfillAsync(Actor, order, request.Action, ct); return NoContent(); }
    [HttpPost("{order:guid}/cancel")] public async Task<IActionResult> Cancel(Guid order, OrderActionRequest request, CancellationToken ct) { var result = await commerce.CancelAsync(Actor, order, request, false, true, ct); return Accepted(result.Location, result); }
    [HttpPost("{order:guid}/refund")] public async Task<IActionResult> Refund(Guid order, OrderActionRequest request, CancellationToken ct) { var result = await commerce.CancelAsync(Actor, order, request, true, true, ct); return Accepted(result.Location, result); }
}
