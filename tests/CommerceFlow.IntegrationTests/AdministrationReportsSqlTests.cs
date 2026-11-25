using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Infrastructure.Administration;
using CommerceFlow.Infrastructure.Commerce;
using CommerceFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.IntegrationTests;
[Trait("Category","SqlServer")]
public sealed class AdministrationReportsSqlTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private sealed class Clock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026,11,25,12,0,0,TimeSpan.Zero); }
    [Fact]
    public async Task Dashboard_and_reports_derive_totals_from_captured_refunded_and_failed_real_transactions()
    {
        var clock=new Clock(); var customer=Guid.NewGuid(); var suffix=Guid.NewGuid().ToString("N");
        Guid variantId; Guid stockId;
        await using(var db=fixture.CreateDbContext())
        {
            var role=new IdentityRole<Guid>("Customer") { Id=Guid.NewGuid(), NormalizedName="CUSTOMER" };
            var user=new CommerceUser { Id=customer,UserName=suffix,NormalizedUserName=suffix.ToUpperInvariant(),
                Email=suffix+"@example.test",NormalizedEmail=suffix.ToUpperInvariant()+"@EXAMPLE.TEST" };
            var category=new Category(Guid.NewGuid(),"Reports","reports-"+suffix);
            var product=new Product(Guid.NewGuid(),category.Id,"Reports","report-product-"+suffix,"Report scenario");
            var variant=new ProductVariant(Guid.NewGuid(),product.Id,suffix,"Report variant",123.45m);
            var stock=new InventoryItem(Guid.NewGuid(),variant.Id,5,clock.GetUtcNow());
            db.AddRange(role,user,new IdentityUserRole<Guid> { UserId=customer,RoleId=role.Id },category,product,variant,stock);
            await db.SaveChangesAsync(); variantId=variant.Id; stockId=stock.Id;
        }
        var commerce=new SqlCommerce(fixture,clock);
        async Task<Guid> Buy(SimulatedPaymentOutcome outcome)
        {
            var cart=await commerce.CartAsync(customer);
            cart=await commerce.SetItemAsync(customer,variantId,new(1,cart.Version));
            var order=await commerce.CheckoutAsync(customer,new(Guid.NewGuid().ToString("N"),cart.Version,cart.Quote,
                new ShippingDto("Demo","12 Road",null,"Pune","MH","411001","IN")),"report-test");
            await commerce.PayAsync(customer,order.OrderId,new(Guid.NewGuid().ToString("N"),outcome),false,"report-test");
            return order.OrderId;
        }
        await Buy(SimulatedPaymentOutcome.Success);
        var refundOrder=await Buy(SimulatedPaymentOutcome.Success);
        await commerce.CancelAsync(customer,refundOrder,new(Guid.NewGuid().ToString("N"),"Report refund"),true,"report-test");
        await Buy(SimulatedPaymentOutcome.Failure);
        var reports=new SqlAdministrationQueries(fixture,clock);
        var dashboard=await reports.DashboardAsync(default);
        Assert.Equal(3,dashboard.OrderCount); Assert.Equal(1,dashboard.CustomerCount);
        Assert.Equal(246.90m,dashboard.Captured); Assert.Equal(123.45m,dashboard.Refunded);
        Assert.Equal(123.45m,dashboard.NetReceipts); Assert.Equal(1,dashboard.LowStockCount);
        Assert.Equal(6,dashboard.Months.Count);
        Assert.Equal(dashboard.Captured,dashboard.Months.Sum(x=>x.Captured));
        Assert.Equal(dashboard.Refunded,dashboard.Months.Sum(x=>x.Refunded));
        Assert.Equal(new[]{"Confirmed","Failed","Refunded"},dashboard.Statuses.Select(x=>x.Status).Order().ToArray());
        Assert.All(dashboard.Statuses,x=>Assert.Equal(1,x.Count));
        Assert.Equal(3,(await reports.OrdersAsync(1,default)).Items.Count);
        Assert.Empty((await reports.OrdersAsync(2,default)).Items);
        Assert.Equal(customer,Assert.Single((await reports.CustomersAsync(1,default)).Items).Id);
        Assert.Equal(4,Assert.Single((await reports.StocksAsync(1,default)).Items).Available);
        Assert.NotEmpty((await reports.AuditsAsync(1,default)).Items);
        var movements=await reports.MovementsAsync(stockId,1,default);
        Assert.Contains(movements.Items,x=>x.Kind=="Returned");
        Assert.Contains(movements.Items,x=>x.Kind=="Released");
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(()=>reports.OrdersAsync(0,default));
    }
}

