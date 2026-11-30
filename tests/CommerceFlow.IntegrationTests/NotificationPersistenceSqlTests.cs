using System.Security.Cryptography;
using System.Text.Json;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Application;
using CommerceFlow.Notifications.Domain;
using CommerceFlow.Notifications.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CommerceFlow.IntegrationTests;
[Trait("Category","SqlServer")]
public sealed class NotificationPersistenceSqlTests:IAsyncLifetime
{
    private readonly NotificationSqlFixture _db=new();
    private readonly string _directory=Path.Combine(Path.GetTempPath(),"CommerceFlowNotificationTests_"+Guid.NewGuid().ToString("N"));
    private readonly Clock _clock=new();
    private sealed class Clock:TimeProvider
    {
        private long _ticks=DateTimeOffset.UtcNow.UtcTicks;
        public override DateTimeOffset GetUtcNow()=>new(Interlocked.Read(ref _ticks),TimeSpan.Zero);
        public void Advance(int seconds)=>Interlocked.Add(ref _ticks,TimeSpan.FromSeconds(seconds).Ticks);
    }
    private IDataProtectionProvider Protection()=>DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(_directory,"keys")),
        x=>x.SetApplicationName("NotificationPersistenceTests"));
    private PrivateMailSink Sink()=>new(Path.Combine(_directory,"mail"));
    private SqlDeliveries Service(IDeliverySink? sink=null)=>new(_db,Protection(),sink??Sink(),_clock,NullLogger<SqlDeliveries>.Instance);
    private SubmitDeliveryRequest Request()=>new(Guid.NewGuid(),"password-reset","private@example.test","sensitive-test-token",_clock.GetUtcNow().AddMinutes(15),"test-correlation");
    public async Task InitializeAsync(){Directory.CreateDirectory(_directory);await _db.InitializeAsync();}
    public async Task DisposeAsync()
    {
        try{await _db.DisposeAsync();}
        finally
        {
            var root=Path.GetFullPath(Path.GetTempPath())+Path.DirectorySeparatorChar;
            var target=Path.GetFullPath(_directory);
            if(!target.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||
                !Path.GetFileName(target).StartsWith("CommerceFlowNotificationTests_",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe private fixture cleanup.");
            if(Directory.Exists(target))Directory.Delete(target,true);
        }
    }
    [Fact]
    public async Task Independent_schema_migrates_repeatedly_and_contains_only_owned_tables()
    {
        await using var db=_db.CreateDbContext();await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var tables=await db.Database.SqlQueryRaw<string>("SELECT [TABLE_SCHEMA]+'.'+[TABLE_NAME] AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE='BASE TABLE'").ToListAsync();
        Assert.Contains("notifications.DeliveryJobs",tables);Assert.Contains("notifications.DeliveryAudit",tables);
        var owned=new[]{"notifications.DeliveryJobs","notifications.DeliveryAudit","notifications.CommerceNotices",
            "notifications.CommerceNoticeAudit","notifications.CommerceNoticeReads","dbo.__EFMigrationsHistory"};
        Assert.Equal(owned.Length,tables.Count);
        Assert.All(owned,x=>Assert.Contains(x,tables));
        Assert.All(tables,x=>Assert.Contains(x,owned));
        Assert.DoesNotContain(tables,x=>x.StartsWith("identity.",StringComparison.Ordinal)||x.StartsWith("ordering.",StringComparison.Ordinal));
    }
    [Fact]
    public async Task Concurrent_duplicate_acceptance_persists_one_encrypted_job_and_one_acceptance_audit()
    {
        var request=Request();var start=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks=Enumerable.Range(0,6).Select(async _=>{await start.Task;return await Service().SubmitAsync("commerce-api",request);}).ToArray();
        start.SetResult();var results=await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.All(results,x=>Assert.Equal(new DeliveryAcceptedDto(request.DeliveryId,"Accepted"),x));
        await using var db=_db.CreateDbContext();var job=Assert.Single(await db.Jobs.ToListAsync());
        Assert.DoesNotContain(request.Token,job.ProtectedPayload!);Assert.DoesNotContain(request.Recipient,job.ProtectedPayload!);
        Assert.Single(await db.Audits.Where(x=>x.Event=="Accepted").ToListAsync());
        await Assert.ThrowsAsync<DeliveryConflictException>(()=>Service().SubmitAsync("commerce-api",request with{Token="changed"}));
        await Assert.ThrowsAsync<DeliveryHiddenException>(()=>Service().SubmitAsync("another-client",request));
        Assert.Null(await Service().StatusAsync("another-client",request.DeliveryId));
    }
    [Fact]
    public async Task Concurrent_workers_claim_once_and_status_never_exposes_credentials()
    {
        var request=Request();await Service().SubmitAsync("commerce-api",request);
        var start=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<int> Run(){await start.Task;return await Service().DispatchAsync(1);}
        var first=Run();var second=Run();start.SetResult();Assert.Equal(1,(await Task.WhenAll(first,second)).Sum());
        await using var db=_db.CreateDbContext();var job=await db.Jobs.SingleAsync();
        Assert.Equal(DeliveryState.Delivered,job.State);Assert.Equal(1,job.Attempts);Assert.Null(job.ProtectedPayload);
        Assert.Single(Directory.GetFiles(Path.Combine(_directory,"mail"),"*.json"));
        var status=await Service().StatusAsync("commerce-api",request.DeliveryId);
        var text=JsonSerializer.Serialize(status);
        Assert.DoesNotContain(request.Token,text);Assert.DoesNotContain(request.Recipient,text);Assert.DoesNotContain("ProtectedPayload",text);
        Assert.Equal(1,await db.Audits.CountAsync(x=>x.Event=="Claimed"));
    }
    private async Task Fault(string name,Guid id,string? action,bool create)
    {
        await using var db=_db.CreateDbContext();await db.Database.OpenConnectionAsync();
        await using var command=db.Database.GetDbConnection().CreateCommand();
        command.CommandText=create?$"CREATE TRIGGER [notifications].[{name}] ON [notifications].[DeliveryAudit] AFTER INSERT AS BEGIN IF EXISTS(SELECT 1 FROM inserted WHERE DeliveryId='{id:D}'"+(action is null?"":$" AND [Event]='{action}'")+") THROW 51001,'Test audit fault',1; END"
            :$"DROP TRIGGER [notifications].[{name}]";
        await command.ExecuteNonQueryAsync();
    }
    [Fact]
    public async Task Acceptance_audit_failure_rolls_back_job_and_same_request_recovers()
    {
        var request=Request();var trigger="Test_"+Guid.NewGuid().ToString("N");await Fault(trigger,request.DeliveryId,null,true);
        try{await Assert.ThrowsAsync<DbUpdateException>(()=>Service().SubmitAsync("commerce-api",request));}
        finally{await Fault(trigger,request.DeliveryId,null,false);}
        await using var db=_db.CreateDbContext();Assert.False(await db.Jobs.AnyAsync());Assert.False(await db.Audits.AnyAsync());
        await Service().SubmitAsync("commerce-api",request);Assert.Single(await db.Jobs.ToListAsync());
    }
    [Fact]
    public async Task Crash_after_file_write_before_completion_recovers_lease_without_duplicate_file()
    {
        var request=Request();await Service().SubmitAsync("commerce-api",request);
        var trigger="Test_"+Guid.NewGuid().ToString("N");await Fault(trigger,request.DeliveryId,"Delivered",true);
        try{await Assert.ThrowsAsync<DbUpdateException>(()=>Service().DispatchAsync(1));}
        finally{await Fault(trigger,request.DeliveryId,"Delivered",false);}
        await using var db=_db.CreateDbContext();var first=await db.Jobs.AsNoTracking().SingleAsync();
        Assert.Equal(DeliveryState.Processing,first.State);Assert.NotNull(first.ProtectedPayload);
        Assert.Single(Directory.GetFiles(Path.Combine(_directory,"mail"),"*.json"));
        _clock.Advance(31);Assert.Equal(1,await Service().DispatchAsync(1));
        var recovered=await db.Jobs.AsNoTracking().SingleAsync();
        Assert.Equal(DeliveryState.Delivered,recovered.State);Assert.Equal(2,recovered.Attempts);Assert.Null(recovered.ProtectedPayload);
        Assert.Single(Directory.GetFiles(Path.Combine(_directory,"mail"),"*.json"));
        Assert.Equal(1,await db.Audits.CountAsync(x=>x.Event=="Delivered"));
    }
    private sealed class FailingSink:IDeliverySink
    {
        public Task WriteAsync(DeliveryMail mail,CancellationToken ct)=>throw new IOException("Fixture offline");
        public Task PurgeExpiredAsync(DateTimeOffset now,CancellationToken ct)=>Task.CompletedTask;
    }
    [Fact]
    public async Task Transient_sink_failure_is_bounded_and_terminal_state_erases_payload()
    {
        var request=Request();await Service().SubmitAsync("commerce-api",request);
        for(var i=1;i<=3;i++)
        {
            Assert.Equal(1,await Service(new FailingSink()).DispatchAsync(1));
            Assert.Equal(0,await Service(new FailingSink()).DispatchAsync(1));
            _clock.Advance(5*i);
        }
        await using var db=_db.CreateDbContext();var job=await db.Jobs.SingleAsync();
        Assert.Equal(DeliveryState.Failed,job.State);Assert.Equal(3,job.Attempts);Assert.Null(job.ProtectedPayload);
        Assert.Equal(2,await db.Audits.CountAsync(x=>x.Event=="RetryScheduled"));
    }
    [Fact]
    public async Task Expiry_prevents_delivery_and_successful_private_files_are_purged_at_original_expiry()
    {
        var delivered=Request();await Service().SubmitAsync("commerce-api",delivered);await Service().DispatchAsync(1);
        var pending=Request();await Service().SubmitAsync("commerce-api",pending);
        _clock.Advance(900);await Service().DispatchAsync(2);
        await using var db=_db.CreateDbContext();
        var expired=await db.Jobs.SingleAsync(x=>x.Id==pending.DeliveryId);
        Assert.Equal(DeliveryState.Expired,expired.State);Assert.Null(expired.ProtectedPayload);Assert.Equal(0,expired.Attempts);
        Assert.Empty(Directory.GetFiles(Path.Combine(_directory,"mail"),"*.json"));
    }
    private sealed class BlockingSink:IDeliverySink
    {
        public TaskCompletionSource Entered {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task WriteAsync(DeliveryMail mail,CancellationToken ct){Entered.SetResult();await Task.Delay(Timeout.Infinite,ct);}
        public Task PurgeExpiredAsync(DateTimeOffset now,CancellationToken ct)=>Task.CompletedTask;
    }
    [Fact]
    public async Task Cancelled_worker_retains_recoverable_lease_in_sql_and_new_instance_finishes()
    {
        var request=Request();await Service().SubmitAsync("commerce-api",request);var blocked=new BlockingSink();
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(10));var running=Service(blocked).DispatchAsync(1,stop.Token);
        await blocked.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));stop.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>await running);
        _clock.Advance(31);Assert.Equal(1,await Service().DispatchAsync(1));
        Assert.Equal("Delivered",(await Service().StatusAsync("commerce-api",request.DeliveryId))!.State);
    }
}

