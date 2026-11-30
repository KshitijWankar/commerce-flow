using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using CommerceFlow.Contracts.Monitoring;
using CommerceFlow.Domain.Administration;
using CommerceFlow.Infrastructure.Caching;
using CommerceFlow.Infrastructure.Notifications;
using CommerceFlow.Infrastructure.Persistence;
using CommerceFlow.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.API.Controllers;

[ApiController,Authorize(Policy="FulfillOrders"),Route("api/v1/admin/system")]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class SystemCapabilitiesController(IDbContextFactory<CommerceFlowDbContext> factory,
    IServiceProvider services,IConfiguration configuration,TimeProvider clock):ControllerBase
{
    [HttpGet("health")]
    public async Task<ActionResult<CapabilitySnapshot>> Health(CancellationToken ct)
    {
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);budget.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await using var db=await factory.CreateDbContextAsync(budget.Token);
            var ready=await db.Database.CanConnectAsync(budget.Token)&&!(await db.Database.GetPendingMigrationsAsync(budget.Token)).Any();
            if(!ready)return StatusCode(503,new CapabilitySnapshot(clock.GetUtcNow(),false,false,"unavailable","unknown","unknown",0,0,0,null));
            var distributed=configuration["Commerce:ProcessingProfile"]=="Distributed";
            var connected=services.GetService<IMessageTransportHealth>()?.IsConnected??false;
            var pending=distributed?await db.Set<OutgoingMessage>().CountAsync(x=>x.PublishedAtUtc==null,budget.Token):0;
            var quarantine=distributed?await db.Set<IncomingMessage>().CountAsync(x=>x.State=="Quarantined",budget.Token):0;
            var oldest=distributed?await db.Set<OutgoingMessage>().Where(x=>x.PublishedAtUtc==null).Select(x=>(DateTimeOffset?)x.CreatedAtUtc).MinAsync(budget.Token):null;
            var failed=await db.Set<NotificationIntent>().CountAsync(x=>x.AcceptedAtUtc==null&&x.Attempts>=6,budget.Token);
            var cache=services.GetService<CommerceReadCache>();
            var cacheReady=cache is null||await cache.AvailableAsync(budget.Token);
            var noticeEnabled=configuration.GetValue<bool>("Notifications:CommerceEnabled");
            var noticeReady=!noticeEnabled;
            if(noticeEnabled)
            {
                using var noticeBudget=CancellationTokenSource.CreateLinkedTokenSource(budget.Token);noticeBudget.CancelAfter(TimeSpan.FromMilliseconds(300));
                try{await services.GetRequiredService<NoticeDeliveryClient>().ReadyAsync(noticeBudget.Token);noticeReady=true;}
                catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
                catch(Exception e) when(e is HttpRequestException or OperationCanceledException){}
            }
            var backlogAge=oldest is null?(double?)null:Math.Max(0,(clock.GetUtcNow()-oldest.Value).TotalSeconds);
            // A connected TCP socket does not establish healthy asynchronous progress.
            var processing=!distributed?"available":!connected?"delayed_broker_unavailable":quarantine>0?"degraded_quarantine":backlogAge>30?"delayed_backlog":"available";
            return new CapabilitySnapshot(clock.GetUtcNow(),true,true,processing,
                cache is null?"disabled":!cacheReady?"degraded_sql_fallback":"enabled",noticeEnabled?failed>0||!noticeReady?"degraded":"available":"disabled",
                pending,quarantine,failed,backlogAge);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception){return Problem(statusCode:503,title:"Capability monitoring is unavailable.");}
    }
    [HttpGet("notification-mail")]
    public async Task<ActionResult<IReadOnlyList<FailedNoticeIntent>>> FailedMail(CancellationToken ct)
    {
        if(!configuration.GetValue<bool>("Notifications:CommerceEnabled"))return Ok(Array.Empty<FailedNoticeIntent>());
        try{return Ok(await services.GetRequiredService<NoticeDeliveryClient>().FailedMailAsync(ct));}
        catch(Exception e) when(e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {return Problem(statusCode:503,title:"Notification delivery history is unavailable.");}
    }
    [HttpPost("notification-mail/{id:guid}/replay")]
    public async Task<IActionResult> ReplayMail(Guid id,ReplayNoticeIntent request,CancellationToken ct)
    {
        if(!configuration.GetValue<bool>("Notifications:CommerceEnabled"))return Problem(statusCode:503,title:"Notifications disabled.");
        try{await services.GetRequiredService<NoticeDeliveryClient>().ReplayMailAsync(id,new(Guid.Parse(User.FindFirstValue("sub")!),request.Version,request.Reason),ct);return Accepted();}
        catch(HttpRequestException e) when(e.StatusCode==System.Net.HttpStatusCode.Conflict){return Conflict();}
        catch(HttpRequestException e) when(e.StatusCode==System.Net.HttpStatusCode.NotFound){return NotFound();}
        catch(Exception e) when(e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {return Problem(statusCode:503,title:"Mail retry could not be confirmed. Inspect current delivery state.");}
    }
    [HttpGet("notification-intents")]
    public async Task<IReadOnlyList<FailedNoticeIntent>> Failed(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        return await db.Set<NotificationIntent>().Where(x=>x.AcceptedAtUtc==null&&x.Attempts>=6).OrderBy(x=>x.DueAtUtc).Take(100)
            .Select(x=>new FailedNoticeIntent(x.Id,x.Kind,x.State,x.Attempts,Convert.ToBase64String(EF.Property<byte[]>(x,"RowVersion")))).ToListAsync(ct);
    }
    [HttpPost("notification-intents/{id:guid}/replay")]
    public async Task<IActionResult> Replay(Guid id,ReplayNoticeIntent request,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(request.Reason)||request.Reason.Length>256)return BadRequest();
        await using var db=await factory.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        var row=await db.Set<NotificationIntent>().FromSqlInterpolated($"SELECT * FROM [messaging].[NotificationIntents] WITH(UPDLOCK,READCOMMITTEDLOCK) WHERE [Id]={id}").SingleOrDefaultAsync(ct);
        if(row is null)return NotFound();
        if(row.AcceptedAtUtc is not null||row.Attempts<6||row.LeaseUntilUtc>clock.GetUtcNow()||request.Version!=Convert.ToBase64String(db.Entry(row).Property<byte[]>("RowVersion").CurrentValue!))return Conflict();
        row.Attempts=0;row.DueAtUtc=clock.GetUtcNow();row.LeaseId=null;row.LeaseUntilUtc=null;
        db.AuditLogs.Add(new AuditLog(Guid.Parse(User.FindFirstValue("sub")!),id,"NotificationIntentReplay",HttpContext.TraceIdentifier,request.Reason.Trim(),clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Accepted();
    }
}
