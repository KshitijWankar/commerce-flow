using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace CommerceFlow.Web.Controllers;

[Authorize,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class NotificationsController(AccountApi api,IConfiguration config):Controller
{
    public async Task<IActionResult> Index(int page=1,CancellationToken ct=default)
    {
        if(!config.GetValue<bool>("Notifications:CommerceEnabled"))return NotFound();
        if(page is <1 or >10000)return BadRequest();
        try
        {
            using var response=await api.SendAsync(HttpMethod.Get,"api/v1/notifications?page="+page,null,await HttpContext.GetTokenAsync("access_token"),ct);
            if(response.StatusCode==System.Net.HttpStatusCode.Unauthorized)return Challenge();
            if(response.StatusCode==System.Net.HttpStatusCode.Forbidden)return Forbid();
            if(!response.IsSuccessStatusCode){Response.StatusCode=503;return View("Unavailable");}
            return View(await response.Content.ReadFromJsonAsync<CommerceNoticePage>(ct));
        }
        catch(Exception e) when(e is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException && !ct.IsCancellationRequested)
        {Response.StatusCode=503;return View("Unavailable");}
    }
    [HttpPost]
    public async Task<IActionResult> Read(Guid id,CancellationToken ct)
    {
        if(!config.GetValue<bool>("Notifications:CommerceEnabled"))return NotFound();
        try
        {
            using var response=await api.SendAsync(HttpMethod.Post,"api/v1/notifications/"+id+"/read",null,await HttpContext.GetTokenAsync("access_token"),ct);
            if(response.StatusCode==System.Net.HttpStatusCode.Unauthorized)return Challenge();
            if(response.StatusCode==System.Net.HttpStatusCode.NotFound)return NotFound();
            if(!response.IsSuccessStatusCode){Response.StatusCode=503;return View("Unavailable");}
            return RedirectToAction(nameof(Index));
        }
        catch(Exception e) when(e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {Response.StatusCode=503;return View("Unavailable");}
    }
    public async Task<IActionResult> Count(CancellationToken ct)
    {
        if(!config.GetValue<bool>("Notifications:CommerceEnabled"))return NotFound();
        using var response=await api.SendAsync(HttpMethod.Get,"api/v1/notifications",null,await HttpContext.GetTokenAsync("access_token"),ct);
        if(!response.IsSuccessStatusCode)return StatusCode((int)response.StatusCode);
        var page=await response.Content.ReadFromJsonAsync<CommerceNoticePage>(ct);
        return Json(new { unread=page?.Unread??0 });
    }
}
