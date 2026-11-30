using System.Security.Claims;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Infrastructure.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace CommerceFlow.API.Controllers;

[ApiController, Authorize(Roles="Customer,Administrator"), Route("api/v1/notifications")]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class NotificationsController(IServiceProvider services,IConfiguration configuration):ControllerBase
{
    private Guid Owner => Guid.Parse(User.FindFirstValue("sub")!);
    private bool Administrator => User.IsInRole("Administrator");
    [HttpGet]
    public async Task<ActionResult<CommerceNoticePage>> List([System.ComponentModel.DataAnnotations.Range(1,10000)]int page=1,CancellationToken ct=default)
    {
        if(!configuration.GetValue<bool>("Notifications:CommerceEnabled"))return Problem(statusCode:503,title:"Notifications are disabled.");
        try { return await services.GetRequiredService<NoticeDeliveryClient>().ListAsync(Owner,Administrator,page,ct); }
        catch(Exception error) when(error is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {return Problem(statusCode:503,title:"Notifications are temporarily unavailable.");}
    }
    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> Read(Guid id,CancellationToken ct)
    {
        if(!configuration.GetValue<bool>("Notifications:CommerceEnabled"))return Problem(statusCode:503,title:"Notifications are disabled.");
        try {await services.GetRequiredService<NoticeDeliveryClient>().ReadAsync(Owner,Administrator,id,ct);return NoContent();}
        catch(HttpRequestException e) when(e.StatusCode==System.Net.HttpStatusCode.NotFound){return NotFound();}
        catch(Exception error) when(error is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {return Problem(statusCode:503,title:"Notifications are temporarily unavailable.");}
    }
}
