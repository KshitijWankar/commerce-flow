using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace CommerceFlow.Notifications.Worker;

[ApiController, Route("internal/v1/commerce-notices"), RequestSizeLimit(2048), EnableRateLimiting("deliveries")]
[ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
public sealed class CommerceNoticesController(CommerceNoticeStore store):ControllerBase
{
    [HttpPost, Authorize(Policy="SubmitCommerceNotice")]
    public async Task<IActionResult> Submit(CommerceNotice fact, CancellationToken ct)
    { await store.AcceptAsync(fact, ct); return Accepted(new DeliveryAcceptedDto(fact.Id,"Accepted")); }
    [HttpGet("{owner:guid}"), Authorize(Policy="ReadCommerceNotice")]
    public async Task<CommerceNoticePage> List(Guid owner, bool administrator=false, int page=1, CancellationToken ct=default) =>
        await store.ListAsync(owner, administrator, page, ct);
    [HttpPost("{owner:guid}/{id:guid}/read"), Authorize(Policy="ReadCommerceNotice")]
    public async Task<IActionResult> Read(Guid owner, Guid id, bool administrator=false, CancellationToken ct=default)
    { await store.MarkReadAsync(owner, administrator, id, ct); return NoContent(); }
    [HttpGet("admin/failed"),Authorize(Policy="ManageCommerceNotice")]
    public Task<IReadOnlyList<CommerceFlow.Contracts.Monitoring.FailedNoticeIntent>> Failed(CancellationToken ct)=>store.FailedMailAsync(ct);
    [HttpPost("admin/{id:guid}/replay"),Authorize(Policy="ManageCommerceNotice")]
    public async Task<IActionResult> Replay(Guid id,ReplayCommerceNotice request,CancellationToken ct)
    {await store.ReplayMailAsync(id,request,ct);return Accepted();}

}
