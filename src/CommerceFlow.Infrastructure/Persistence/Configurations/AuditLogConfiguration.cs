using CommerceFlow.Domain.Administration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace CommerceFlow.Infrastructure.Persistence.Configurations;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> audit)
    {
        audit.ToTable("AuditLogs", "administration", table =>
            table.HasCheckConstraint("CK_AuditLogs_Utc", "DATEPART(TZOFFSET, [OccurredAtUtc]) = 0"));
        audit.HasKey(x => x.Id);
        audit.Property(x => x.Id).ValueGeneratedNever();
        audit.Property(x => x.Action).HasMaxLength(64).IsRequired();
        audit.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        audit.Property(x => x.Details).HasMaxLength(1000).IsRequired();
        audit.HasIndex(x => x.OccurredAtUtc);
        audit.HasIndex(x => x.CorrelationId);
        audit.HasIndex(x => new { x.ResourceId, x.OccurredAtUtc });
    }
}

