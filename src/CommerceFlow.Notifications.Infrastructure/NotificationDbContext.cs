using CommerceFlow.Notifications.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
namespace CommerceFlow.Notifications.Infrastructure;

public static class NotificationDatabase
{
    public static string Validate(string connection)
    {
        var name=new SqlConnectionStringBuilder(connection).InitialCatalog;
        if(!name.StartsWith("CommerceFlowNotifications",StringComparison.Ordinal)||name.Length>128)
            throw new InvalidOperationException("Use an independently named CommerceFlowNotifications database.");
        return connection;
    }
}
public sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> options):DbContext(options)
{
    public DbSet<DeliveryJob> Jobs=>Set<DeliveryJob>();
    public DbSet<DeliveryAudit> Audits=>Set<DeliveryAudit>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        CommerceNoticeRow.Configure(model);
        var reads=model.Entity<CommerceNoticeRead>();
        reads.ToTable("CommerceNoticeReads", "notifications"); reads.HasKey(x=>new{x.NoticeId,x.ReaderId});
        reads.HasOne<CommerceNoticeRow>().WithMany().HasForeignKey(x=>x.NoticeId).OnDelete(DeleteBehavior.Restrict);
        var noticeAudit=model.Entity<CommerceNoticeAudit>();noticeAudit.ToTable("CommerceNoticeAudit","notifications");
        noticeAudit.HasKey(x=>x.Id);noticeAudit.Property(x=>x.Id).ValueGeneratedNever();noticeAudit.Property(x=>x.Action).HasMaxLength(32);
        noticeAudit.HasOne<CommerceNoticeRow>().WithMany().HasForeignKey(x=>x.NoticeId).OnDelete(DeleteBehavior.Restrict);
        noticeAudit.HasIndex(x=>new{x.NoticeId,x.AtUtc});
        var j=model.Entity<DeliveryJob>();
        j.ToTable("DeliveryJobs","notifications",t=>{
            t.HasCheckConstraint("CK_Jobs_State","[State] BETWEEN 0 AND 4 AND [Attempts] BETWEEN 0 AND 3");
            t.HasCheckConstraint("CK_Jobs_Utc","DATEPART(TZOFFSET,[CreatedAtUtc])=0 AND DATEPART(TZOFFSET,[ExpiresAtUtc])=0 AND DATEPART(TZOFFSET,[NextAttemptAtUtc])=0 AND [ExpiresAtUtc]>[CreatedAtUtc] AND ([LeaseUntilUtc] IS NULL OR DATEPART(TZOFFSET,[LeaseUntilUtc])=0)");
            t.HasCheckConstraint("CK_Jobs_Lease","([State]=1 AND [LeaseId] IS NOT NULL AND [LeaseUntilUtc] IS NOT NULL) OR ([State]<>1 AND [LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL)");
            t.HasCheckConstraint("CK_Jobs_Payload","([State] IN (0,1) AND [ProtectedPayload] IS NOT NULL) OR ([State] IN (2,3,4) AND [ProtectedPayload] IS NULL)");
        });
        j.HasKey(x=>x.Id);j.Property(x=>x.Id).ValueGeneratedNever();
        j.Property(x=>x.ClientId).HasMaxLength(80).IsRequired();
        j.Property(x=>x.Fingerprint).HasColumnType("char(64)").IsRequired();
        j.Property(x=>x.ProtectedPayload).HasMaxLength(20000);
        j.Property(x=>x.CorrelationId).HasMaxLength(80).IsRequired();
        j.Property(x=>x.ErrorCode).HasMaxLength(64);
        j.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        j.HasIndex(x=>new{x.State,x.NextAttemptAtUtc});
        j.HasIndex(x=>new{x.State,x.LeaseUntilUtc});
        j.HasIndex(x=>x.ExpiresAtUtc);
        var a=model.Entity<DeliveryAudit>();a.ToTable("DeliveryAudit","notifications",t=>t.HasCheckConstraint("CK_Audit_Utc","DATEPART(TZOFFSET,[AtUtc])=0"));
        a.HasKey(x=>x.Id);a.Property(x=>x.Id).ValueGeneratedNever();a.Property(x=>x.Event).HasMaxLength(32).IsRequired();
        a.HasOne<DeliveryJob>().WithMany().HasForeignKey(x=>x.DeliveryId).OnDelete(DeleteBehavior.Restrict);
        a.HasIndex(x=>new{x.DeliveryId,x.AtUtc});
    }
}
public sealed class NotificationDbContextFactory:IDesignTimeDbContextFactory<NotificationDbContext>
{
    public NotificationDbContext CreateDbContext(string[] args)
    {
        var value=Environment.GetEnvironmentVariable("ConnectionStrings__Notifications") ??
            @"Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowNotifications;Integrated Security=true;Encrypt=true;TrustServerCertificate=true";
        return new(new DbContextOptionsBuilder<NotificationDbContext>().UseSqlServer(NotificationDatabase.Validate(value)).Options);
    }
}
