using CommerceFlow.Domain.Cart;
using CommerceFlow.Domain.Payments;
using CommerceFlow.Domain.Ordering;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Infrastructure.Commerce;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.Infrastructure.Persistence.Configurations;

internal static class CommerceMappings
{
    public static void Apply(ModelBuilder model)
    {
        var cart = model.Entity<ShoppingCart>();
        cart.ToTable("ShoppingCarts", "cart", table => table.HasCheckConstraint("CK_Carts_Utc",
            "DATEPART(TZOFFSET,[UpdatedAtUtc]) = 0 AND DATEPART(TZOFFSET,[ExpiresAtUtc]) = 0 AND [ExpiresAtUtc] > [UpdatedAtUtc]"));
        cart.HasKey(x => x.Id); cart.Property(x => x.Id).ValueGeneratedNever();
        cart.HasIndex(x => x.CustomerId).IsUnique();
        cart.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        cart.HasMany(x => x.Items).WithOne().HasForeignKey("CartId").OnDelete(DeleteBehavior.Cascade);
        cart.Navigation(x => x.Items).HasField("_items").UsePropertyAccessMode(PropertyAccessMode.Field);
        var line = model.Entity<CartItem>();
        line.ToTable("CartItems", "cart", table => table.HasCheckConstraint("CK_CartItems_Quantity","[Quantity] BETWEEN 1 AND 1000"));
        line.HasKey(x => x.Id); line.Property(x => x.Id).ValueGeneratedNever();
        line.Property<Guid>("CartId");
        line.HasIndex("CartId", nameof(CartItem.VariantId)).IsUnique();
        line.HasOne<ProductVariant>().WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);

        var payment = model.Entity<Payment>();
        payment.ToTable("Payments", "payments", table =>
        {
            table.HasCheckConstraint("CK_Payments_Values", "[Amount] >= 0 AND [Currency] = 'INR' AND [State] BETWEEN 0 AND 2");
            table.HasCheckConstraint("CK_Payments_Completion",
                "([State] = 0 AND [CompletedAtUtc] IS NULL) OR ([State] IN (1,2) AND [CompletedAtUtc] IS NOT NULL AND [CompletedAtUtc] >= [CreatedAtUtc])");
            table.HasCheckConstraint("CK_Payments_Utc", "DATEPART(TZOFFSET,[CreatedAtUtc]) = 0 AND ([CompletedAtUtc] IS NULL OR DATEPART(TZOFFSET,[CompletedAtUtc]) = 0)");
        });
        payment.HasKey(x => x.Id); payment.Property(x => x.Id).ValueGeneratedNever();
        payment.HasIndex(x => x.OrderId).IsUnique();
        payment.Property(x => x.Amount).HasPrecision(18,2);
        payment.Property(x => x.Currency).HasColumnType("char(3)").IsRequired();
        payment.Property(x => x.Reason).HasMaxLength(256);
        payment.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        payment.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);

        var refund = model.Entity<Refund>();
        refund.ToTable("Refunds","payments", table =>
        {
            table.HasCheckConstraint("CK_Refunds_Amount","[Amount] >= 0");
            table.HasCheckConstraint("CK_Refunds_Utc","DATEPART(TZOFFSET,[CreatedAtUtc]) = 0");
        });
        refund.HasKey(x => x.Id); refund.Property(x => x.Id).ValueGeneratedNever();
        refund.HasIndex(x => x.PaymentId).IsUnique(); refund.HasIndex(x => x.OrderId).IsUnique();
        refund.Property(x => x.Amount).HasPrecision(18,2);
        refund.Property(x => x.Reason).HasMaxLength(256).IsRequired();
        refund.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        refund.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);

        var receipt = model.Entity<CommerceOperation>();
        receipt.ToTable("CommerceOperations", "reliability", table =>
            table.HasCheckConstraint("CK_CommerceOperations_Utc","DATEPART(TZOFFSET,[CreatedAtUtc]) = 0"));
        receipt.HasKey(x => x.Id); receipt.Property(x => x.Id).ValueGeneratedNever();
        receipt.Property(x => x.Operation).HasMaxLength(16).IsRequired();
        receipt.Property(x => x.Key).HasMaxLength(80).UseCollation("Latin1_General_100_BIN2").IsRequired();
        receipt.Property(x => x.RequestHash).HasColumnType("char(64)").IsRequired();
        receipt.Property(x => x.ResponseJson).HasColumnType("nvarchar(max)").IsRequired();
        receipt.HasIndex(x => new { x.CustomerId, x.Operation, x.Key }).IsUnique();
        receipt.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
    }
}

