using CommerceFlow.Contracts.Monitoring;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace CommerceFlow.Web.Controllers;

public sealed record MonitoringView(CapabilitySnapshot Health,IReadOnlyList<FailedNoticeIntent> Failed,IReadOnlyList<FailedNoticeIntent> FailedMail,bool MailAvailable);
[Authorize(Roles="Administrator"),ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class MonitoringController(AccountApi api):Controller
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        try
        {
            var token=await HttpContext.GetTokenAsync("access_token");
            using var health=await api.SendAsync(HttpMethod.Get,"api/v1/admin/system/health",null,token,ct);
            if(health.StatusCode==System.Net.HttpStatusCode.Unauthorized)return Challenge();
            if(health.StatusCode==System.Net.HttpStatusCode.Forbidden)return Forbid();
            health.EnsureSuccessStatusCode();
            using var failed=await api.SendAsync(HttpMethod.Get,"api/v1/admin/system/notification-intents",null,token,ct);failed.EnsureSuccessStatusCode();
            using var mail=await api.SendAsync(HttpMethod.Get,"api/v1/admin/system/notification-mail",null,token,ct);
            IReadOnlyList<FailedNoticeIntent>? mailRows=mail.IsSuccessStatusCode?await mail.Content.ReadFromJsonAsync<List<FailedNoticeIntent>>(ct):Array.Empty<FailedNoticeIntent>();
            return View(new MonitoringView((await health.Content.ReadFromJsonAsync<CapabilitySnapshot>(ct))!,
                (await failed.Content.ReadFromJsonAsync<List<FailedNoticeIntent>>(ct))!,mailRows??[],mail.IsSuccessStatusCode));
        }
        catch(Exception e) when(e is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException && !ct.IsCancellationRequested)
        {Response.StatusCode=503;return View("Unavailable");}
    }
    [HttpPost]
    public async Task<IActionResult> Replay(Guid id,string version,string reason,bool mail,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(version)||string.IsNullOrWhiteSpace(reason)||reason.Length>256)return BadRequest();
        try
        {
            using var result=await api.SendAsync(HttpMethod.Post,"api/v1/admin/system/"+(mail?"notification-mail/":"notification-intents/")+id+"/replay",
                new ReplayNoticeIntent(version,reason),await HttpContext.GetTokenAsync("access_token"),ct);
            if(result.StatusCode==System.Net.HttpStatusCode.Unauthorized)return Challenge();
            if(result.StatusCode==System.Net.HttpStatusCode.Forbidden)return Forbid();
            if(!result.IsSuccessStatusCode){Response.StatusCode=(int)result.StatusCode;return View("Unavailable");}
            return RedirectToAction(nameof(Index));
        }
        catch(Exception e) when(e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {Response.StatusCode=503;return View("Unavailable");}
    }
}
