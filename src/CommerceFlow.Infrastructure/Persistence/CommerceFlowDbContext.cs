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

public sealed class CommerceFlowDbContext(DbContextOptions<CommerceFlowDbContext> options)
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
        Configurations.CommerceMappings.Apply(model);
        model.ApplyConfigurationsFromAssembly(typeof(CommerceFlowDbContext).Assembly);
    }
}



