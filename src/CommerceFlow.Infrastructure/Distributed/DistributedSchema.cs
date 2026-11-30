using CommerceFlow.Domain.Distributed;
using CommerceFlow.Messaging;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Infrastructure.Distributed;
public sealed class InventoryProjection
{
    public Guid VariantId {get;set;}
    public int Available {get;set;}
    public int Reserved {get;set;}
    public int Sold {get;set;}
    public string Revision {get;set;}="";
    public DateTimeOffset UpdatedAtUtc {get;set;}
}
public sealed class FinancialProjection
{
    public Guid OrderId {get;set;}
    public decimal Captured {get;set;}
    public decimal Refunded {get;set;}
    public string State {get;set;}="";
    public string Revision {get;set;}="";
    public DateTimeOffset UpdatedAtUtc {get;set;}
}
public sealed class OrderFact
{
    public Guid Id {get;set;}
    public Guid OrderId {get;set;}
    public Guid OperationId {get;set;}
    public string Kind {get;set;}="";
    public decimal Amount {get;set;}
    public DateTimeOffset AtUtc {get;set;}
}
public sealed class DistributedProfileMarker
{
    // SQL owns this identity key; startup locking enforces the singleton.
    public int Id {get;private set;}
    public string Profile {get;set;}="Distributed";
}
public static class DistributedSchema
{
    public static string Validate(string connection)
    {
        if(!new SqlConnectionStringBuilder(connection).InitialCatalog.StartsWith("CommerceFlowDistributed",StringComparison.Ordinal))
            throw new InvalidOperationException("Distributed commerce requires its isolated database/profile.");return connection;
    }
    public static void Configure(ModelBuilder model)
    {
        MessageSchema.Configure(model);
        var saga=model.Entity<CheckoutProcess>();saga.ToTable("CheckoutSagas","ordering",t=>{t.HasCheckConstraint("CK_Saga_Values","[Amount]>=0 AND [Phase] BETWEEN 0 AND 13 AND [ExpiresAtUtc]>[CreatedAtUtc]");t.HasCheckConstraint("CK_Saga_Utc","DATEPART(TZOFFSET,[CreatedAtUtc])=0 AND DATEPART(TZOFFSET,[ExpiresAtUtc])=0");});saga.HasKey(x=>x.Id);saga.HasOne<CommerceFlow.Domain.Ordering.Order>().WithOne().HasForeignKey<CheckoutProcess>(x=>x.Id).OnDelete(DeleteBehavior.Restrict);saga.Property(x=>x.Id).ValueGeneratedNever();
        saga.Property(x=>x.Amount).HasPrecision(18,2);saga.Property(x=>x.Outcome).HasMaxLength(10);saga.Property(x=>x.Target).HasMaxLength(20);
        saga.Ignore(x=>x.Terminal);saga.Ignore(x=>x.InFlight);saga.HasIndex(x=>new{x.Phase,x.ExpiresAtUtc});saga.Property<byte[]>("RowVersion").IsRowVersion();
        var projection=model.Entity<InventoryProjection>();projection.ToTable("InventoryProjection","ordering");projection.HasKey(x=>x.VariantId);
        projection.Property(x=>x.Revision).HasMaxLength(16).IsFixedLength();projection.Property<byte[]>("RowVersion").IsRowVersion();
        var money=model.Entity<FinancialProjection>();money.ToTable("FinancialProjection","ordering");money.HasKey(x=>x.OrderId);
        money.Property(x=>x.Captured).HasPrecision(18,2);money.Property(x=>x.Refunded).HasPrecision(18,2);money.Property(x=>x.Revision).HasMaxLength(16).IsFixedLength();money.Property(x=>x.State).HasMaxLength(20);
        var fact=model.Entity<OrderFact>();fact.ToTable("OrderFacts","ordering");fact.HasKey(x=>x.Id);fact.Property(x=>x.Id).ValueGeneratedNever();fact.Property(x=>x.Kind).HasMaxLength(32);fact.Property(x=>x.Amount).HasPrecision(18,2);fact.HasIndex(x=>new{x.OrderId,x.OperationId,x.Kind}).IsUnique();
        var marker=model.Entity<DistributedProfileMarker>();marker.ToTable("ProcessingProfile","ordering");marker.HasKey(x=>x.Id);marker.Property(x=>x.Profile).HasMaxLength(20);
    }
}
