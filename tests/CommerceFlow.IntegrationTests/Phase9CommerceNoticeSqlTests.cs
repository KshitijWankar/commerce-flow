using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Application;
using CommerceFlow.Notifications.Infrastructure;
using CommerceFlow.Notifications.Worker;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
namespace CommerceFlow.IntegrationTests;

[Trait("Category","SqlServer")]
public sealed class Phase9CommerceNoticeSqlTests:IAsyncLifetime
{
    private readonly NotificationSqlFixture _db=new();
    private readonly Clock _clock=new();
    private sealed class Clock:TimeProvider
    {
        public DateTimeOffset Now=DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    private CommerceNoticeStore Store()=>new(_db,_clock);
    private CommerceNotice Fact()=>new(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"OrderStatus","Confirmed",_clock.Now);
    public Task InitializeAsync()=>_db.InitializeAsync();public Task DisposeAsync()=>_db.DisposeAsync();
    [Fact]
    public async Task Concurrent_duplicate_acceptance_creates_one_owned_notification_and_one_audit()
    {
        var fact=Fact();await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Store().AcceptAsync(fact,default)));
        await using var db=_db.CreateDbContext();Assert.Equal(1,await db.Set<CommerceNoticeRow>().CountAsync(x=>x.Id==fact.Id));
        Assert.Equal(1,await db.Set<CommerceNoticeAudit>().CountAsync(x=>x.NoticeId==fact.Id&&x.Action=="Accepted"));
        await Assert.ThrowsAsync<DeliveryConflictException>(()=>Store().AcceptAsync(fact with{RecipientId=Guid.NewGuid()},default));
    }
    [Fact]
    public async Task Ownership_and_idempotent_read_markers_do_not_leak_or_mutate_another_customer()
    {
        var fact=Fact();await Store().AcceptAsync(fact,default);var foreign=Guid.NewGuid();
        Assert.Empty((await Store().ListAsync(foreign,false,1,default)).Items);
        await Assert.ThrowsAsync<DeliveryHiddenException>(()=>Store().MarkReadAsync(foreign,false,fact.Id,default));
        await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Store().MarkReadAsync(fact.RecipientId,false,fact.Id,default)));
        var page=await Store().ListAsync(fact.RecipientId,false,1,default);Assert.Equal(0,page.Unread);Assert.NotNull(Assert.Single(page.Items).ReadAtUtc);
        await using var db=_db.CreateDbContext();Assert.Equal(1,await db.Set<CommerceNoticeRead>().CountAsync(x=>x.NoticeId==fact.Id));
        Assert.Equal(1,await db.Set<CommerceNoticeAudit>().CountAsync(x=>x.NoticeId==fact.Id&&x.Action=="Read"));
    }
    [Fact]
    public async Task Administrator_read_state_is_per_administrator_not_shared_between_accounts()
    {
        var fact=Fact() with{RecipientId=Guid.Empty,Audience="administrator",Kind="LowStock",State="Low"};await Store().AcceptAsync(fact,default);
        var a=Guid.NewGuid();var b=Guid.NewGuid();await Store().MarkReadAsync(a,true,fact.Id,default);
        Assert.Equal(0,(await Store().ListAsync(a,true,1,default)).Unread);Assert.Equal(1,(await Store().ListAsync(b,true,1,default)).Unread);
        Assert.Empty((await Store().ListAsync(b,false,1,default)).Items);
    }
    [Fact]
    public async Task Audit_fault_rolls_back_acceptance_then_same_identity_recovers()
    {
        var fact=Fact();await using var db=_db.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER [notifications].[Phase9NoticeAuditFault] ON [notifications].[CommerceNoticeAudit] AFTER INSERT AS
            THROW 51000,'Injected notice audit failure',1;
            """);
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(()=>Store().AcceptAsync(fact,default));
            Assert.False(await db.Set<CommerceNoticeRow>().AnyAsync(x=>x.Id==fact.Id));
        }
        finally{await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [notifications].[Phase9NoticeAuditFault]");}
        await Store().AcceptAsync(fact,default);Assert.Equal(1,await db.Set<CommerceNoticeRow>().CountAsync(x=>x.Id==fact.Id));
    }
    [Fact]
    public async Task Mail_completion_fault_recovers_with_a_new_worker_instance_without_duplicate_private_file()
    {
        var fact=Fact();await Store().AcceptAsync(fact,default);
        var directory=Path.Combine(Path.GetTempPath(),"CommerceFlowPhase9Mail_"+Guid.NewGuid().ToString("N"));
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Notifications:CommerceOutboxDirectory",directory}}).Build();
        using var services=new ServiceCollection().AddHttpClient().BuildServiceProvider();
        CommerceNoticeWorker Worker()=>new(_db,config,services.GetRequiredService<IHttpClientFactory>(),_clock,NullLogger<CommerceNoticeWorker>.Instance);
        await using var db=_db.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER [notifications].[Phase9MailCompletionFault] ON [notifications].[CommerceNoticeAudit] AFTER INSERT AS
            IF EXISTS(SELECT 1 FROM inserted WHERE [Action]='MailSimulated') THROW 51000,'Injected completion failure',1;
            """);
        try
        {
            for(var attempt=0;attempt<6;attempt++)
            {
                using(var original=Worker())await Assert.ThrowsAsync<DbUpdateException>(()=>original.DispatchOneAsync(default));
                _clock.Now=_clock.Now.AddSeconds(31);
            }
            Assert.Single(Directory.GetFiles(directory,"*.json"));
            Assert.Null((await db.Set<CommerceNoticeRow>().AsNoTracking().SingleAsync(x=>x.Id==fact.Id)).MailCompletedAtUtc);
            using(var exhausted=Worker())Assert.False(await exhausted.DispatchOneAsync(default));
            var pending=Assert.Single(await Store().FailedMailAsync(default));Assert.Equal(6,pending.Attempts);
            await Store().ReplayMailAsync(fact.Id,new(Guid.NewGuid(),pending.Version,"Repair injected completion audit fault"),default);
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [notifications].[Phase9MailCompletionFault]");
            using(var restarted=Worker())Assert.True(await restarted.DispatchOneAsync(default));
            Assert.Single(Directory.GetFiles(directory,"*.json"));
            Assert.NotNull((await db.Set<CommerceNoticeRow>().AsNoTracking().SingleAsync(x=>x.Id==fact.Id)).MailCompletedAtUtc);
            Assert.Equal(1,await db.Set<CommerceNoticeAudit>().CountAsync(x=>x.NoticeId==fact.Id&&x.Action=="MailSimulated"));
            Assert.Empty(await Store().FailedMailAsync(default));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS [notifications].[Phase9MailCompletionFault]");
            // Only delete exact files in our own freshly generated, verified directory.
            var target=Path.GetFullPath(directory);var root=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            if(!target.StartsWith(root,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(target).StartsWith("CommerceFlowPhase9Mail_",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe mail fixture cleanup.");
            if(Directory.Exists(target))Directory.Delete(target,true);
        }
    }
}
