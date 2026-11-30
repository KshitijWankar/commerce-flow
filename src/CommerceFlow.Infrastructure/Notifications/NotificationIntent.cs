using CommerceFlow.Contracts.Notifications.V1;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Infrastructure.Notifications;

public sealed class NoticeProductionOptions { public bool Enabled { get; init; } public TimeProvider Clock {get;init;}=TimeProvider.System; }

public sealed class NotificationIntent
{
    public Guid Id { get; set; }
    public Guid RecipientId { get; set; }
    public Guid ResourceId { get; set; }
    public string Kind { get; set; } = "";
    public string State { get; set; } = "";
    public string Audience { get; set; } = "customer";
    public DateTimeOffset OccurredAtUtc { get; set; }
    public string? TraceParent { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset DueAtUtc { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTimeOffset? LeaseUntilUtc { get; set; }
    public DateTimeOffset? AcceptedAtUtc { get; set; }
    public CommerceNotice Fact() => new(Id, RecipientId, ResourceId, Kind, State, OccurredAtUtc, Audience);
    public static void Configure(ModelBuilder model)
    {
        var row = model.Entity<NotificationIntent>();
        row.ToTable("NotificationIntents", "messaging", t => {
            t.HasCheckConstraint("CK_NoticeIntent_Attempts", "[Attempts] BETWEEN 0 AND 6");
            t.HasCheckConstraint("CK_NoticeIntent_Lease", "([LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL) OR ([LeaseId] IS NOT NULL AND [LeaseUntilUtc] IS NOT NULL)");
            t.HasCheckConstraint("CK_NoticeIntent_Utc", "DATEPART(TZOFFSET,[OccurredAtUtc])=0 AND DATEPART(TZOFFSET,[DueAtUtc])=0 AND ([LeaseUntilUtc] IS NULL OR DATEPART(TZOFFSET,[LeaseUntilUtc])=0) AND ([AcceptedAtUtc] IS NULL OR DATEPART(TZOFFSET,[AcceptedAtUtc])=0)");
        });
        row.HasKey(x => x.Id); row.Property(x => x.Id).ValueGeneratedNever();
        row.Property(x => x.Kind).HasMaxLength(32); row.Property(x => x.State).HasMaxLength(32); row.Property(x => x.Audience).HasMaxLength(20);
        row.Property(x=>x.TraceParent).HasMaxLength(55);
        row.Property<byte[]>("RowVersion").IsRowVersion();
        row.HasIndex(x => new { x.AcceptedAtUtc, x.DueAtUtc });
    }
}
