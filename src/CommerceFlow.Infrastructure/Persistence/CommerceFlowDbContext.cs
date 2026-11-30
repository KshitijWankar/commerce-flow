using CommerceFlow.Domain.Cart;
using CommerceFlow.Domain.Payments;
using CommerceFlow.Infrastructure.Commerce;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using CommerceFlow.Domain.Administration;
using CommerceFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.Infrastructure.Persistence;

public sealed class CommerceFlowDbContext(DbContextOptions<CommerceFlowDbContext> options, Notifications.NoticeProductionOptions? notificationOptions=null)
    : IdentityDbContext<CommerceUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> Variants => Set<ProductVariant>();
    public DbSet<InventoryItem> InventoryItems => Set<InventoryItem>();
    public DbSet<InventoryReservation> Reservations => Set<InventoryReservation>();
    public DbSet<InventoryMovement> Movements => Set<InventoryMovement>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<ShoppingCart> Carts => Set<ShoppingCart>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<CommerceOperation> CommerceOperations => Set<CommerceOperation>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<CommerceUser>().ToTable("Users", "identity");
        model.Entity<CommerceUser>().HasIndex(x => x.NormalizedEmail).IsUnique().HasFilter("[NormalizedEmail] IS NOT NULL");
        model.Entity<IdentityRole<Guid>>().ToTable("Roles", "identity");
        model.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles", "identity");
        model.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims", "identity");
        model.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins", "identity");
        model.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens", "identity");
        model.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaims", "identity");
        Caching.CacheRevision.Configure(model);
        Notifications.NotificationIntent.Configure(model);
        Configurations.CommerceMappings.Apply(model);
        Distributed.DistributedSchema.Configure(model);
        model.ApplyConfigurationsFromAssembly(typeof(CommerceFlowDbContext).Assembly);
    }
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        var changesCatalog = PrepareChanges();
        if (!changesCatalog) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
        // Enlist revision and effect together even when a management caller has no explicit transaction.
        var owned = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(ct) : null;
        try
        {
            var count = await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
            await Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [catalog].[CacheRevision] SET [Generation]=[Generation]+1 WHERE [Id]={1};
                IF @@ROWCOUNT<>1 THROW 51000,'Catalog cache revision is missing',1;
                """,ct);
            if (owned is not null) await owned.CommitAsync(ct);
            return count;
        }
        finally { if (owned is not null) await owned.DisposeAsync(); }
    }

    private bool PrepareChanges()
    {
        ChangeTracker.DetectChanges();
        // Derive facts only from new durable history, never from 202 acceptance or a UI request.
        foreach (var entry in ChangeTracker.Entries<OrderStatusChange>().Where(x => notificationOptions != null && notificationOptions.Enabled && x.State == EntityState.Added).ToArray())
        {
            var history = entry.Entity;
            if (history.To is not (OrderStatus.Confirmed or OrderStatus.Processing or OrderStatus.Shipped or OrderStatus.Delivered or OrderStatus.Cancelled or OrderStatus.Failed or OrderStatus.Refunded)) continue;
            var orderId = entry.Property<Guid>("OrderId").CurrentValue;
            var order = ChangeTracker.Entries<Order>().FirstOrDefault(x => x.Entity.Id == orderId)?.Entity;
            if (order is null) throw new InvalidOperationException("Order notification requires its tracked owner.");
            if (ChangeTracker.Entries<Notifications.NotificationIntent>().Any(x => x.Entity.Id == history.Id)) continue;
            Add(new Notifications.NotificationIntent { Id = history.Id, ResourceId = order.Id, RecipientId = order.CustomerId,
                Kind = "OrderStatus", State = history.To.ToString(), OccurredAtUtc = history.OccurredAtUtc, DueAtUtc = history.OccurredAtUtc, TraceParent=System.Diagnostics.Activity.Current?.Id });
        }

        if(notificationOptions?.Enabled==true)
        {
            foreach(var stock in ChangeTracker.Entries<InventoryItem>().Where(x=>x.State is EntityState.Added or EntityState.Modified).ToArray())
            {
                var item=stock.Entity;
                if(item.Available>item.LowStockThreshold || stock.State==EntityState.Modified&&
                    stock.OriginalValues.GetValue<int>(nameof(InventoryItem.Available))<=stock.OriginalValues.GetValue<int>(nameof(InventoryItem.LowStockThreshold)))continue;
                var movement=item.Movements.LastOrDefault();if(movement is null)continue;
                var id=CommerceFlow.Contracts.Distributed.V1.CommerceMessage.Identity("low-stock:"+item.Id.ToString("N")+":"+(stock.Property<byte[]>("RowVersion").OriginalValue is {} version?Convert.ToHexString(version):movement.Id.ToString("N"))+":"+item.LowStockThreshold);
                if(!ChangeTracker.Entries<Notifications.NotificationIntent>().Any(x=>x.Entity.Id==id))
                    Add(new Notifications.NotificationIntent{Id=id,RecipientId=Guid.Empty,ResourceId=item.VariantId,Kind="LowStock",State="Low",Audience="administrator",OccurredAtUtc=notificationOptions.Clock.GetUtcNow(),DueAtUtc=notificationOptions.Clock.GetUtcNow(),TraceParent=System.Diagnostics.Activity.Current?.Id});
            }
        }
        return  ChangeTracker.Entries().Any(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted &&
            x.Entity is Category or Product or ProductVariant or ProductImage or InventoryItem or Distributed.InventoryProjection);
    }
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var changed=PrepareChanges();
        if(!changed)return base.SaveChanges(acceptAllChangesOnSuccess);
        using var owned=Database.CurrentTransaction is null?Database.BeginTransaction():null;
        var count=base.SaveChanges(acceptAllChangesOnSuccess);
        Database.ExecuteSqlInterpolated($"""
            UPDATE [catalog].[CacheRevision] SET [Generation]=[Generation]+1 WHERE [Id]={1};
            IF @@ROWCOUNT<>1 THROW 51000,'Catalog cache revision is missing',1;
            """);
        owned?.Commit();return count;
    }

}



