using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Application;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Notifications.Infrastructure;

public sealed class CommerceNoticeRow
{
    public Guid Id { get; set; }
    public Guid RecipientId { get; set; }
    public Guid ResourceId { get; set; }
    public string Kind { get; set; } = "";
    public string State { get; set; } = "";
    public string Audience { get; set; } = "";
    public string? TraceParent { get; set; }
    public string Fingerprint { get; set; } = "";
    public DateTimeOffset OccurredAtUtc { get; set; }
    public DateTimeOffset? ReadAtUtc { get; set; }
    public DateTimeOffset? MailCompletedAtUtc { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset DueAtUtc { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTimeOffset? LeaseUntilUtc { get; set; }
    public static void Configure(ModelBuilder model)
    {
        var r = model.Entity<CommerceNoticeRow>();
        r.ToTable("CommerceNotices", "notifications", t => {
            t.HasCheckConstraint("CK_CommerceNotices_Attempts", "[Attempts] BETWEEN 0 AND 6");
            t.HasCheckConstraint("CK_CommerceNotices_Lease", "([LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL) OR ([LeaseId] IS NOT NULL AND [LeaseUntilUtc] IS NOT NULL)");
            t.HasCheckConstraint("CK_CommerceNotices_Utc", "DATEPART(TZOFFSET,[OccurredAtUtc])=0 AND DATEPART(TZOFFSET,[DueAtUtc])=0 AND ([LeaseUntilUtc] IS NULL OR DATEPART(TZOFFSET,[LeaseUntilUtc])=0) AND ([ReadAtUtc] IS NULL OR DATEPART(TZOFFSET,[ReadAtUtc])=0) AND ([MailCompletedAtUtc] IS NULL OR DATEPART(TZOFFSET,[MailCompletedAtUtc])=0)");
        });
        r.HasKey(x => x.Id); r.Property(x => x.Id).ValueGeneratedNever();
        r.Property(x => x.Kind).HasMaxLength(32); r.Property(x => x.State).HasMaxLength(32); r.Property(x => x.Audience).HasMaxLength(20);
        r.Property(x=>x.TraceParent).HasMaxLength(55);
        r.Property(x => x.Fingerprint).HasColumnType("char(64)"); r.Property<byte[]>("RowVersion").IsRowVersion();
        r.HasIndex(x => new { x.RecipientId, x.Audience, x.OccurredAtUtc });
        r.HasIndex(x => new { x.MailCompletedAtUtc, x.DueAtUtc });
    }
}
public sealed class CommerceNoticeAudit
{
    public Guid Id {get;set;}
    public Guid NoticeId {get;set;}
    public Guid? ActorId {get;set;}
    public string Action {get;set;}="";
    public DateTimeOffset AtUtc {get;set;}
}
public sealed class CommerceNoticeRead
{
    public Guid NoticeId { get; set; }
    public Guid ReaderId { get; set; }
    public DateTimeOffset AtUtc { get; set; }
}
public sealed class CommerceNoticeStore(IDbContextFactory<NotificationDbContext> factory, TimeProvider clock)
{
    public async Task AcceptAsync(CommerceNotice fact, CancellationToken ct)
    {
        fact.Validate();
        var now = clock.GetUtcNow();
        if (fact.OccurredAtUtc > now.AddMinutes(1)) throw new ArgumentException("Notification timestamp is in the future.");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fact))));
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @r int;
            EXEC @r=sys.sp_getapplock @Resource={"notice:"+fact.Id.ToString("N")}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000;
            IF @r<0 THROW 51000,'Notification contention',1;
            """, ct);
        var existing = await db.Set<CommerceNoticeRow>().SingleOrDefaultAsync(x => x.Id == fact.Id, ct);
        if (existing is not null)
        {
            if (existing.Fingerprint != hash) throw new DeliveryConflictException();
            await tx.CommitAsync(ct); return;
        }
        db.Add(new CommerceNoticeRow { Id = fact.Id, RecipientId = fact.RecipientId, ResourceId = fact.ResourceId,
            Kind = fact.Kind, State = fact.State, Audience = fact.Audience, Fingerprint = hash, TraceParent=System.Diagnostics.Activity.Current?.Id, OccurredAtUtc = fact.OccurredAtUtc, DueAtUtc = now });
        db.Add(new CommerceNoticeAudit{Id=Guid.NewGuid(),NoticeId=fact.Id,Action="Accepted",AtUtc=now});
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
    private IQueryable<CommerceNoticeRow> Owned(NotificationDbContext db, Guid owner, bool admin) =>
        db.Set<CommerceNoticeRow>().Where(x => admin ? x.Audience == "administrator" : x.Audience == "customer" && x.RecipientId == owner).Where(x=>x.OccurredAtUtc>=clock.GetUtcNow().AddDays(-30));
    public async Task<CommerceNoticePage> ListAsync(Guid owner, bool admin, int page, CancellationToken ct)
    {
        if (owner == Guid.Empty || page is < 1 or > 10000) throw new ArgumentException("Invalid notification page.");
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = Owned(db, owner, admin);
        var read = db.Set<CommerceNoticeRead>().Where(x => x.ReaderId == owner);
        var unread = await query.CountAsync(x => !read.Any(r => r.NoticeId == x.Id), ct);
        var rows = await query.OrderByDescending(x => x.OccurredAtUtc).ThenBy(x => x.Id).Skip((page-1)*20).Take(20)
            .Select(x => new CommerceNoticeView(x.Id, x.ResourceId, x.Kind, x.State, x.OccurredAtUtc,
                read.Where(r => r.NoticeId == x.Id).Select(r => (DateTimeOffset?)r.AtUtc).SingleOrDefault())).ToArrayAsync(ct);
        return new(rows, unread, page, 20);
    }
    public async Task<IReadOnlyList<CommerceFlow.Contracts.Monitoring.FailedNoticeIntent>> FailedMailAsync(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        return await db.Set<CommerceNoticeRow>().Where(x=>x.MailCompletedAtUtc==null&&x.Attempts>=6).OrderBy(x=>x.DueAtUtc).Take(100)
            .Select(x=>new CommerceFlow.Contracts.Monitoring.FailedNoticeIntent(x.Id,x.Kind,x.State,x.Attempts,Convert.ToBase64String(EF.Property<byte[]>(x,"RowVersion")))).ToListAsync(ct);
    }
    public async Task ReplayMailAsync(Guid id,ReplayCommerceNotice request,CancellationToken ct)
    {
        if(request.ActorId==Guid.Empty||string.IsNullOrWhiteSpace(request.Reason)||request.Reason.Length>256)throw new ArgumentException("Invalid mail replay.");
        await using var db=await factory.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        var row=await db.Set<CommerceNoticeRow>().FromSqlInterpolated($"SELECT * FROM [notifications].[CommerceNotices] WITH(UPDLOCK,READCOMMITTEDLOCK) WHERE [Id]={id}").SingleOrDefaultAsync(ct)??throw new DeliveryHiddenException();
        if(row.MailCompletedAtUtc is not null||row.Attempts<6||row.LeaseUntilUtc>clock.GetUtcNow()||request.Version!=Convert.ToBase64String(db.Entry(row).Property<byte[]>("RowVersion").CurrentValue!))throw new DeliveryConflictException();
        row.Attempts=0;row.LeaseId=null;row.LeaseUntilUtc=null;row.DueAtUtc=clock.GetUtcNow();
        var reasonHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Reason)))[..12];
        db.Add(new CommerceNoticeAudit{Id=Guid.NewGuid(),NoticeId=id,ActorId=request.ActorId,Action="MailReplay:"+reasonHash,AtUtc=clock.GetUtcNow()});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
    public async Task MarkReadAsync(Guid owner, bool admin, Guid id, CancellationToken ct)
    {
        if(owner==Guid.Empty)throw new ArgumentException("Notification reader required.");
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await Owned(db, owner, admin).AnyAsync(x => x.Id == id, ct)) throw new DeliveryHiddenException();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        // Concurrent repeated reads are an idempotent SQL insert, not duplicate notifications.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [notifications].[CommerceNoticeReads] ([NoticeId],[ReaderId],[AtUtc])
            SELECT {id},{owner},{clock.GetUtcNow()} WHERE NOT EXISTS
            (SELECT 1 FROM [notifications].[CommerceNoticeReads] WITH(UPDLOCK,HOLDLOCK) WHERE [NoticeId]={id} AND [ReaderId]={owner});
            IF @@ROWCOUNT=1 INSERT INTO [notifications].[CommerceNoticeAudit] ([Id],[NoticeId],[ActorId],[Action],[AtUtc])
            VALUES({Guid.NewGuid()},{id},{owner},N'Read',{clock.GetUtcNow()});
            """, ct);
        await tx.CommitAsync(ct);
    }
}
