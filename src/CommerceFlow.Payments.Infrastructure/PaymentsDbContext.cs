using CommerceFlow.Domain.Distributed;
using CommerceFlow.Domain.Payments;
using CommerceFlow.Messaging;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
namespace CommerceFlow.Payments.Infrastructure;
public sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options):DbContext(options)
{
    public DbSet<PaymentAuthorization> Processes=>Set<PaymentAuthorization>();
    public DbSet<Payment> Payments=>Set<Payment>();
    public DbSet<Refund> Refunds=>Set<Refund>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        MessageSchema.Configure(model);
        var flow=model.Entity<PaymentAuthorization>();flow.ToTable("Processes","payments",t=>t.HasCheckConstraint("CK_Financial_Amount","[Amount]>=0 AND [State] IN ('None','Authorized','Pending','Captured','Failed','Cancelled','Refunded')"));
        flow.HasKey(x=>x.OrderId);flow.Property(x=>x.Amount).HasPrecision(18,2);flow.Property(x=>x.Agreement).HasMaxLength(64).IsFixedLength();flow.Property(x=>x.State).HasMaxLength(20);flow.Property<byte[]>("RowVersion").IsRowVersion();
        var payment=model.Entity<Payment>();payment.ToTable("Payments","payments",t=>t.HasCheckConstraint("CK_Capture_Values","[Amount]>=0 AND [State] BETWEEN 0 AND 2"));
        payment.HasKey(x=>x.Id);payment.Property(x=>x.Id).ValueGeneratedNever();payment.HasIndex(x=>x.OrderId).IsUnique();
        payment.Property(x=>x.Amount).HasPrecision(18,2);payment.Property(x=>x.Currency).HasMaxLength(3);payment.Property(x=>x.Reason).HasMaxLength(256);payment.Property<byte[]>("RowVersion").IsRowVersion();
        var refund=model.Entity<Refund>();refund.ToTable("Refunds","payments",t=>t.HasCheckConstraint("CK_Refund_Amount","[Amount]>=0"));
        refund.HasKey(x=>x.Id);refund.Property(x=>x.Id).ValueGeneratedNever();refund.Property(x=>x.Amount).HasPrecision(18,2);refund.Property(x=>x.Reason).HasMaxLength(256);
        refund.HasIndex(x=>x.OrderId).IsUnique();refund.HasIndex(x=>x.PaymentId).IsUnique();refund.HasOne<Payment>().WithOne().HasForeignKey<Refund>(x=>x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        // Customer/order IDs are logical references, never cross-database FKs.
    }
}
public static class PaymentsDatabase
{
    public static string Validate(string connection)
    {
        if(!new SqlConnectionStringBuilder(connection).InitialCatalog.StartsWith("CommerceFlowPayments",StringComparison.Ordinal))throw new InvalidOperationException("Payments requires its separately owned database.");
        return connection;
    }
}
public sealed class PaymentsDesignFactory:IDesignTimeDbContextFactory<PaymentsDbContext>
{
    public PaymentsDbContext CreateDbContext(string[] args)=>new(new DbContextOptionsBuilder<PaymentsDbContext>().UseSqlServer(PaymentsDatabase.Validate(
        Environment.GetEnvironmentVariable("ConnectionStrings__Payments")??@"Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowPayments;Integrated Security=true;Encrypt=true;TrustServerCertificate=true")).Options);
}
