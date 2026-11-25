using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommerceFlow.Infrastructure.Persistence.Configurations;

internal sealed class OrderStatusChangeConfiguration : IEntityTypeConfiguration<OrderStatusChange>
{
    public void Configure(EntityTypeBuilder<OrderStatusChange> history)
    {
        history.ToTable("OrderStatusHistory", "ordering", table =>
        {
            table.HasCheckConstraint("CK_OrderHistory_Status", "([From] IS NULL OR [From] BETWEEN 0 AND 9) AND [To] BETWEEN 0 AND 9");
            table.HasCheckConstraint("CK_OrderHistory_Utc", "DATEPART(TZOFFSET, [OccurredAtUtc]) = 0");
        });
        history.HasKey(x => x.Id);
        history.Property(x => x.Id).ValueGeneratedNever();
        history.Property<Guid>("OrderId");
        history.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        history.Property(x => x.Actor).HasMaxLength(200).IsRequired();
        history.HasIndex("OrderId", nameof(OrderStatusChange.OccurredAtUtc));
        history.HasIndex(x => x.CorrelationId);
    }
}

