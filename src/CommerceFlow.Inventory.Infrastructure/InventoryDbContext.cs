using CommerceFlow.Domain.Inventory;
using CommerceFlow.Messaging;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
namespace CommerceFlow.Inventory.Infrastructure;

public sealed class ReservationFence
{
    public Guid OrderId {get;set;}
    public Guid CustomerId {get;set;}
    public string Agreement {get;set;}="";
    public string State {get;set;}="None";
    public DateTimeOffset ExpiresAtUtc {get;set;}
    public string Envelope {get;set;}="";
}
public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options, InventoryNoticeOptions? notices=null):DbContext(options)
{
    public DbSet<InventoryItem> Stock=>Set<InventoryItem>();
    public DbSet<InventoryReservation> Reservations=>Set<InventoryReservation>();
    public DbSet<InventoryMovement> Movements=>Set<InventoryMovement>();
    public DbSet<ReservationFence> Fences=>Set<ReservationFence>();
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,CancellationToken ct=default)
    {
        ChangeTracker.DetectChanges();
        if(notices?.Enabled==true)
        {
            foreach(var entry in ChangeTracker.Entries<InventoryItem>().Where(x=>x.State is EntityState.Added or EntityState.Modified).ToArray())
            {
                var stock=entry.Entity;
                if(stock.Available>stock.LowStockThreshold||entry.State==EntityState.Modified&&
                    entry.OriginalValues.GetValue<int>(nameof(InventoryItem.Available))<=entry.OriginalValues.GetValue<int>(nameof(InventoryItem.LowStockThreshold)))continue;
                var version=entry.Property<byte[]>("RowVersion").OriginalValue;
                var id=CommerceFlow.Contracts.Distributed.V1.CommerceMessage.Identity("low-stock:"+stock.Id.ToString("N")+":"+
                    (version is null?stock.Movements.Last().Id.ToString("N"):Convert.ToHexString(version))+":"+stock.LowStockThreshold);
                if(ChangeTracker.Entries<CommerceFlow.Messaging.OutgoingMessage>().Any(x=>x.Entity.Id==id))continue;
                var now=notices.Clock.GetUtcNow();
                CommerceFlow.Messaging.MessageSchema.Enqueue(this,new(id,Guid.Empty,Guid.Empty,id,id,"inventory",
                    CommerceFlow.Contracts.Distributed.V1.WorkKind.LowStockAlert,0,"INR",[new(stock.VariantId,1)],"Success",now,now.AddDays(30)),now);
            }
        }
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess,ct);
    }
    protected override void OnModelCreating(ModelBuilder model)
    {
        MessageSchema.Configure(model);
        var stock=model.Entity<InventoryItem>();stock.ToTable("Stock","inventory",t=>t.HasCheckConstraint("CK_Stock_Nonnegative","[Available]>=0 AND [Reserved]>=0 AND [Sold]>=0 AND [LowStockThreshold]>=0"));
        stock.HasKey(x=>x.Id);stock.Property(x=>x.Id).ValueGeneratedNever();stock.HasIndex(x=>x.VariantId).IsUnique();stock.Property<byte[]>("RowVersion").IsRowVersion();
        stock.HasMany(x=>x.Movements).WithOne().HasForeignKey(x=>x.InventoryItemId).OnDelete(DeleteBehavior.Restrict);
        stock.Navigation(x=>x.Movements).HasField("_movements").UsePropertyAccessMode(PropertyAccessMode.Field);
        var reservation=model.Entity<InventoryReservation>();reservation.ToTable("Reservations","inventory",t=>t.HasCheckConstraint("CK_Reservation_Values","[Quantity]>0 AND [Status] BETWEEN 0 AND 4 AND [ExpiresAtUtc]>[CreatedAtUtc]"));
        reservation.HasKey(x=>x.Id);reservation.Property(x=>x.Id).ValueGeneratedNever();reservation.Property<byte[]>("RowVersion").IsRowVersion();
        reservation.HasIndex(x=>new{x.OrderId,x.InventoryItemId}).IsUnique();reservation.HasIndex(x=>new{x.Status,x.ExpiresAtUtc});
        reservation.HasOne<InventoryItem>().WithMany().HasForeignKey(x=>x.InventoryItemId).OnDelete(DeleteBehavior.Restrict);
        var movement=model.Entity<InventoryMovement>();movement.ToTable("Movements","inventory");movement.ToTable("Movements","inventory",t=>t.HasCheckConstraint("CK_Movement_Conservation","([Kind] IN(0,5,7) AND [ReservedDelta]=0 AND [SoldDelta]=0) OR ([Kind] IN(1,3,4) AND [AvailableDelta]+[ReservedDelta]=0 AND [SoldDelta]=0) OR ([Kind]=2 AND [AvailableDelta]=0 AND [ReservedDelta]+[SoldDelta]=0) OR ([Kind]=6 AND [AvailableDelta]+[SoldDelta]=0 AND [ReservedDelta]=0)"));movement.HasKey(x=>x.Id);movement.Property(x=>x.Id).ValueGeneratedNever();
        movement.Property(x=>x.Reason).HasMaxLength(256);movement.HasIndex(x=>new{x.InventoryItemId,x.ReservationId,x.Kind}).IsUnique().HasFilter("[ReservationId] IS NOT NULL");
        movement.HasIndex(x=>x.InventoryItemId,"UX_StockOpening").IsUnique().HasFilter("[Kind]=0");
        movement.HasOne<InventoryReservation>().WithMany().HasForeignKey(x=>x.ReservationId).OnDelete(DeleteBehavior.Restrict);
        var fence=model.Entity<ReservationFence>();fence.ToTable("ReservationFences","inventory");fence.HasKey(x=>x.OrderId);
        fence.Property(x=>x.Agreement).HasMaxLength(64).IsFixedLength();fence.Property(x=>x.State).HasMaxLength(20);fence.Property(x=>x.Envelope).HasMaxLength(65536);fence.Property<byte[]>("RowVersion").IsRowVersion();
        // Order/customer/product IDs are external references: never map their tables.
    }
}
public static class InventoryDatabase
{
    public static string Validate(string connection)
    {
        if(!new SqlConnectionStringBuilder(connection).InitialCatalog.StartsWith("CommerceFlowInventory",StringComparison.Ordinal))
            throw new InvalidOperationException("Inventory requires its separately owned database.");
        return connection;
    }
}
public sealed class InventoryDesignFactory:IDesignTimeDbContextFactory<InventoryDbContext>
{
    public InventoryDbContext CreateDbContext(string[] args)=>new(new DbContextOptionsBuilder<InventoryDbContext>().UseSqlServer(InventoryDatabase.Validate(
        Environment.GetEnvironmentVariable("ConnectionStrings__Inventory")??@"Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowInventory;Integrated Security=true;Encrypt=true;TrustServerCertificate=true")).Options);
}

public sealed class InventoryNoticeOptions { public bool Enabled {get;init;} public TimeProvider Clock {get;init;}=TimeProvider.System; }
