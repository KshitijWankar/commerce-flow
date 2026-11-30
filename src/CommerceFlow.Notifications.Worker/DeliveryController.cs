using System.Security.Claims;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace CommerceFlow.Notifications.Worker;

[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("deliveries")]
[ApiController,Route("internal/v1/deliveries"),ResponseCache(NoStore=true,Location=ResponseCacheLocation.None),RequestSizeLimit(8192)]
public sealed class DeliveryController(IDeliveries deliveries):ControllerBase
{
    [Authorize(Policy="SubmitDelivery"),HttpPost]
    public async Task<ActionResult<DeliveryAcceptedDto>> Submit(SubmitDeliveryRequest request,CancellationToken ct)
    {
        var result=await deliveries.SubmitAsync(User.FindFirstValue("sub")!,request,ct);
        return AcceptedAtAction(nameof(Status),new{id=result.Id},result);
    }
    [Authorize(Policy="ReadDelivery"),HttpGet("{id:guid}")]
    public async Task<ActionResult<DeliveryStatusDto>> Status(Guid id,CancellationToken ct)
    {
        var result=await deliveries.StatusAsync(User.FindFirstValue("sub")!,id,ct);
        return result is null?NotFound():Ok(result);
    }
}
