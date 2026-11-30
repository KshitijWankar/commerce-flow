using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Infrastructure.Commerce;
using CommerceFlow.Infrastructure.Notifications;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.IntegrationTests;

[Trait("Category","SqlServer")]
public sealed class Phase9NotificationIntentSqlTests(SqlServerFixture sql):IClassFixture<SqlServerFixture>
{
    private sealed class EnabledFactory(SqlServerFixture sql):IDbContextFactory<CommerceFlowDbContext>
    {
        public CommerceFlowDbContext CreateDbContext()=>new(sql.Options,new NoticeProductionOptions{Enabled=true});
    }
    private async Task<(Guid Customer,Guid Variant,SqlCommerce Commerce)> Scenario()
    {
        await using var db=new EnabledFactory(sql).CreateDbContext();var unique=Guid.NewGuid().ToString("N");
        var category=new Category(Guid.NewGuid(),"Notice tests","notice-"+unique);var product=new Product(Guid.NewGuid(),category.Id,"Notice product","product-"+unique,"Source facts");
        var variant=new ProductVariant(Guid.NewGuid(),product.Id,unique,"Option",10);
        db.AddRange(category,product,variant,new InventoryItem(Guid.NewGuid(),variant.Id,10,DateTimeOffset.UtcNow));await db.SaveChangesAsync();
        return(Guid.NewGuid(),variant.Id,new SqlCommerce(new EnabledFactory(sql),TimeProvider.System));
    }
    private static async Task<CheckoutDto> Checkout(Guid customer,Guid variant,SqlCommerce commerce)
    {
        var cart=await commerce.CartAsync(customer);cart=await commerce.SetItemAsync(customer,variant,new(1,cart.Version));
        return await commerce.CheckoutAsync(customer,new(Guid.NewGuid().ToString("N"),cart.Version,cart.Quote,new("Fixture","1 Road",null,"Pune","MH","411001","IN")),"notice-sql");
    }
    [Fact]
    public async Task Confirmation_and_notification_intent_roll_back_together_then_exact_payment_replay_creates_one_fact()
    {
        var s=await Scenario();var order=await Checkout(s.Customer,s.Variant,s.Commerce);var key=Guid.NewGuid().ToString("N");
        var initial=await s.Commerce.OrderAsync(s.Customer,order.OrderId);
        await using var db=sql.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER [administration].[Phase9PaymentAuditFault] ON [administration].[AuditLogs] AFTER INSERT AS
            IF EXISTS(SELECT 1 FROM inserted WHERE [Action]='PaymentRequested') THROW 51000,'Injected source transaction fault',1;
            """);
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(()=>s.Commerce.PayAsync(s.Customer,order.OrderId,new(key,SimulatedPaymentOutcome.Success),false,"notice-sql"));
            Assert.Equal(initial.Status,(await s.Commerce.OrderAsync(s.Customer,order.OrderId)).Status);
            Assert.False(await db.Set<NotificationIntent>().AnyAsync(x=>x.ResourceId==order.OrderId&&x.State=="Confirmed"));
        }
        finally{await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [administration].[Phase9PaymentAuditFault]");}
        await s.Commerce.PayAsync(s.Customer,order.OrderId,new(key,SimulatedPaymentOutcome.Success),false,"notice-sql");
        var restarted=new SqlCommerce(new EnabledFactory(sql),TimeProvider.System);
        await restarted.PayAsync(s.Customer,order.OrderId,new(key,SimulatedPaymentOutcome.Success),false,"notice-sql");
        Assert.Equal(1,await db.Payments.CountAsync(x=>x.OrderId==order.OrderId));
        var fact=await db.Set<NotificationIntent>().SingleAsync(x=>x.ResourceId==order.OrderId&&x.State=="Confirmed");Assert.Equal(s.Customer,fact.RecipientId);
        var stock=await db.InventoryItems.Include(x=>x.Movements).SingleAsync(x=>x.VariantId==s.Variant);
        Assert.Equal(1,stock.Sold);Assert.Equal(0,stock.Reserved);Assert.Equal(stock.Sold,stock.Movements.Sum(x=>x.SoldDelta));
    }
    [Fact]
    public async Task Low_stock_alert_is_emitted_on_crossing_and_rearms_after_stock_recovers()
    {
        var s=await Scenario();var actor=Guid.NewGuid();
        async Task Adjust(int delta)
        {await using var db=new EnabledFactory(sql).CreateDbContext();var stock=await db.InventoryItems.Include(x=>x.Movements).SingleAsync(x=>x.VariantId==s.Variant);stock.Adjust(delta,"Threshold fixture",actor,DateTimeOffset.UtcNow);await db.SaveChangesAsync();}
        await Adjust(-6);await Adjust(-1);
        await using var check=sql.CreateDbContext();Assert.Equal(1,await check.Set<NotificationIntent>().CountAsync(x=>x.ResourceId==s.Variant&&x.Kind=="LowStock"));
        await Adjust(10);await Adjust(-10);
        Assert.Equal(2,await check.Set<NotificationIntent>().CountAsync(x=>x.ResourceId==s.Variant&&x.Kind=="LowStock"));
        Assert.All(await check.Set<NotificationIntent>().Where(x=>x.ResourceId==s.Variant).ToArrayAsync(),x=>{Assert.Equal(Guid.Empty,x.RecipientId);Assert.Equal("administrator",x.Audience);});
    }
    [Fact]
    public async Task Disabled_producer_does_not_backfill_historical_order_events()
    {
        var s=await Scenario();var disabled=new SqlCommerce(sql,TimeProvider.System);var order=await Checkout(s.Customer,s.Variant,disabled);
        await disabled.PayAsync(s.Customer,order.OrderId,new(Guid.NewGuid().ToString("N"),SimulatedPaymentOutcome.Success),false,"disabled-notice");
        await using var db=sql.CreateDbContext();Assert.False(await db.Set<NotificationIntent>().AnyAsync(x=>x.ResourceId==order.OrderId));
    }
    [Fact]
    public async Task Low_stock_business_identity_deduplicates_changed_transport_ids_and_quarantines_conflicting_resources()
    {
        var core=new OwnedSqlFactory<CommerceFlowDbContext>("CommerceFlowDistributedTests_"+Guid.NewGuid().ToString("N"),options=>new(options));
        await core.MigrateAsync();
        try
        {
            var operation=Guid.NewGuid();var variant=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
            var fact=new CommerceFlow.Contracts.Distributed.V1.CommerceMessage(Guid.NewGuid(),Guid.Empty,Guid.Empty,operation,operation,"inventory",
                CommerceFlow.Contracts.Distributed.V1.WorkKind.LowStockAlert,0,"INR",[new(variant,1)],"Success",now,now.AddDays(30));
            var consumer=new CommerceFlow.Messaging.ReliableConsumer<CommerceFlowDbContext>(core,new CommerceFlow.Infrastructure.Distributed.OrderingConsumer(TimeProvider.System),
                TimeProvider.System,Microsoft.Extensions.Logging.Abstractions.NullLogger<CommerceFlow.Messaging.ReliableConsumer<CommerceFlowDbContext>>.Instance);
            await consumer.AcceptAsync(fact,0);
            await consumer.AcceptAsync(fact with{MessageId=Guid.NewGuid()},0);
            var conflict=fact with{MessageId=Guid.NewGuid(),Lines=[new(Guid.NewGuid(),1)]};await consumer.AcceptAsync(conflict,0);
            await using var check=core.CreateDbContext();Assert.Equal(1,await check.Set<NotificationIntent>().CountAsync());
            Assert.Equal(variant,(await check.Set<NotificationIntent>().SingleAsync()).ResourceId);
            Assert.Equal("Quarantined",(await check.Set<CommerceFlow.Messaging.IncomingMessage>().SingleAsync(x=>x.Id==conflict.MessageId)).State);
        }
        finally{await core.DeleteAsync();}
    }

}
