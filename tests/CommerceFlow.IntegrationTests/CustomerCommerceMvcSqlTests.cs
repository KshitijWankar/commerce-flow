using System.Net;
using System.Security.Cryptography;
using CommerceFlow.API;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;
[Trait("Category","SqlServer")]
public sealed class CustomerCommerceMvcSqlTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static Uri Address(WebApplication app) => new(Assert.Single(app.Services.GetRequiredService<IServer>()
        .Features.Get<IServerAddressesFeature>()!.Addresses));

    private async Task<string> PersistedOrderSnapshot(Guid orderId,Guid stockId)
    {
        await using var db=fixture.CreateDbContext();
        return System.Text.Json.JsonSerializer.Serialize(new {
            Order=await db.Orders.Where(x=>x.Id==orderId).Select(x=>new {
                x.CustomerId,x.Status,History=x.History.Count,Total=x.Items.Sum(i=>i.UnitPrice*i.Quantity)
            }).SingleAsync(),
            Stock=await db.InventoryItems.Where(x=>x.Id==stockId).Select(x=>new {
                x.Available,x.Reserved,x.Sold,Movements=x.Movements.Count
            }).SingleAsync(),
            Reservations=await db.Reservations.Where(x=>x.OrderId==orderId).OrderBy(x=>x.Id)
                .Select(x=>new {x.Id,x.Status,x.Quantity}).ToArrayAsync(),
            Receipts=await db.CommerceOperations.CountAsync(x=>x.OrderId==orderId),
            Payments=await db.Payments.CountAsync(x=>x.OrderId==orderId),
            Refunds=await db.Refunds.CountAsync(x=>x.OrderId==orderId),
            Audits=await db.AuditLogs.CountAsync(x=>x.ResourceId==orderId)
        });
    }
    [Theory]
    [InlineData("Success")]
    [InlineData("Failure")]
    [InlineData("PendingThenFailure")]
    [InlineData("CancelUnpaid")]
    public async Task Real_mvc_customer_commerce_preserves_stock_money_ownership_and_checkout_identity(string outcome)
    {
        Guid productId,variantId,stockId;
        await using(var db=fixture.CreateDbContext())
        {
            var suffix=Guid.NewGuid().ToString("N");
            var category=new Category(Guid.NewGuid(),"MVC","mvc-"+suffix);
            var product=new Product(Guid.NewGuid(),category.Id,"MVC product","mvc-product-"+suffix,"Real customer journey");
            var variant=new ProductVariant(Guid.NewGuid(),product.Id,"MVC-"+suffix,"Standard",42.50m);
            var stock=new InventoryItem(Guid.NewGuid(),variant.Id,5,DateTimeOffset.UtcNow);
            db.AddRange(category,product,variant,stock); await db.SaveChangesAsync();
            productId=product.Id;variantId=variant.Id;stockId=stock.Id;
        }
        await using var connection=fixture.CreateDbContext();
        await using var api=ApiHost.Build(["--environment","Development",
            "--ConnectionStrings:CommerceFlow",connection.Database.GetConnectionString()!,
            "--Jwt:SigningKey",Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Commerce:EnableExpiryWorker","false","--Logging:EventLog:LogLevel:Default","None"]);
        await using(var scope=api.Services.CreateAsyncScope())
            await IdentitySetup.EnsureRolesAsync(scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>());
        api.Urls.Add("http://127.0.0.1:0"); await api.StartAsync();
        await using var web=CommerceFlow.Web.WebHost.Build(["--environment","Development","--CommerceApi:BaseUrl",Address(api).ToString(),
            "--Logging:EventLog:LogLevel:Default","None"],services=>services.AddDataProtection().UseEphemeralDataProtectionProvider());
        web.Urls.Add("http://127.0.0.1:0"); await web.StartAsync();
        try
        {
            using var customer=new CommerceBrowser(Address(web)); await customer.RegisterAndLogin();
            var productPage=await customer.Page("/Catalog/Details/"+productId);
            using(var add=await customer.Submit(productPage,"/Store/Add",new() { ["variantId"]=variantId.ToString(),["quantity"]="1" }))
                Assert.Equal(HttpStatusCode.Redirect,add.StatusCode);
            var cart=await customer.Page("/Store/Cart");
            using(var update=await customer.Submit(cart,"/Store/Quantity",new() {
                ["variantId"]=variantId.ToString(),["Version"]=CommerceBrowser.Field(cart,"Version"),["Quantity"]="2" }))
                Assert.Equal(HttpStatusCode.Redirect,update.StatusCode);
            await using(var db=fixture.CreateDbContext())
                Assert.Equal(2,(await db.Carts.Include(x=>x.Items).SingleAsync(x=>x.Items.Any(i=>i.VariantId==variantId))).Items.Single().Quantity);
            cart=await customer.Page("/Store/Cart");
            using(var remove=await customer.Submit(cart,"/Store/Remove",new() {
                ["variantId"]=variantId.ToString(),["Version"]=CommerceBrowser.Field(cart,"Version") }))
                Assert.Equal(HttpStatusCode.Redirect,remove.StatusCode);
            Assert.Contains("Your cart is empty",await customer.Page("/Store/Cart"));
            using(var add=await customer.Submit(await customer.Page("/Catalog/Details/"+productId),"/Store/Add",
                new() { ["variantId"]=variantId.ToString(),["quantity"]="1" }))
                Assert.Equal(HttpStatusCode.Redirect,add.StatusCode);
            var checkout=await customer.Page("/Store/Checkout");
            Dictionary<string,string> Shipping()=>new() {
                ["IdempotencyKey"]=CommerceBrowser.Field(checkout,"IdempotencyKey"),
                ["CartVersion"]=CommerceBrowser.Field(checkout,"CartVersion"),["Quote"]=CommerceBrowser.Field(checkout,"Quote"),
                ["Shipping.Recipient"]="Demo Customer",["Shipping.Line1"]="12 Road",["Shipping.City"]="Pune",
                ["Shipping.Region"]="MH",["Shipping.PostalCode"]="411001",["Shipping.CountryCode"]="IN",
                ["total"]="0",["customerId"]=Guid.NewGuid().ToString() };
            var invalid=Shipping(); invalid.Remove("Shipping.City");
            using(var rejected=await customer.Submit(checkout,"/Store/Checkout",invalid))
            {
                Assert.Equal(HttpStatusCode.OK,rejected.StatusCode);
                Assert.Equal(Shipping()["IdempotencyKey"],CommerceBrowser.Field(await rejected.Content.ReadAsStringAsync(),"IdempotencyKey"));
            }
            await using(var db=fixture.CreateDbContext())
                Assert.False(await db.Orders.AnyAsync(x=>x.Items.Any(i=>i.VariantId==variantId)));
            string orderUrl;
            using(var placed=await customer.Submit(checkout,"/Store/Checkout",Shipping()))
            {
                Assert.Equal(HttpStatusCode.Redirect,placed.StatusCode); orderUrl=placed.Headers.Location!.ToString();
            }
            using(var replay=await customer.Submit(checkout,"/Store/Checkout",Shipping()))
            { Assert.Equal(HttpStatusCode.Redirect,replay.StatusCode); Assert.Equal(orderUrl,replay.Headers.Location!.ToString()); }
            Guid orderId;
            await using(var db=fixture.CreateDbContext())
            {
                var order=await db.Orders.Include(x=>x.Items).SingleAsync(x=>x.Items.Any(i=>i.VariantId==variantId));
                orderId=order.Id;Assert.Equal(42.50m,order.Total);
                Assert.Equal("PaymentPending",order.Status.ToString());
                var variant=await db.Variants.SingleAsync(x=>x.Id==variantId);
                variant.ChangePrice(99m); await db.SaveChangesAsync();
            }
            using var stranger=new CommerceBrowser(Address(web)); await stranger.RegisterAndLogin();
            using(var hidden=await stranger.Get(orderUrl)) Assert.Equal(HttpStatusCode.NotFound,hidden.StatusCode);
            var beforeDeniedCancellation=await PersistedOrderSnapshot(orderId,stockId);
            using(var attack=await stranger.Submit(await stranger.Page("/Account"),"/Store/Cancel",new() {
                ["id"]=orderId.ToString(),["IdempotencyKey"]=Guid.NewGuid().ToString("N"),["Reason"]="Another customer's order" }))
            {
                // Phase 6 preserves the API's ownership-denial status. A denied
                // financial operation is not an uncertain command to retry.
                Assert.Equal(HttpStatusCode.NotFound,attack.StatusCode);
                var denied=await attack.Content.ReadAsStringAsync();
                Assert.DoesNotContain("Retry original operation",denied);
                Assert.DoesNotContain("name=\"IdempotencyKey\"",denied);
            }
            Assert.Equal(beforeDeniedCancellation,await PersistedOrderSnapshot(orderId,stockId));
            await using(var db=fixture.CreateDbContext())
                Assert.Equal("PaymentPending",(await db.Orders.SingleAsync(x=>x.Id==orderId)).Status.ToString());
            var detail=await customer.Page(orderUrl);
            Assert.Contains("42.50",detail); Assert.Contains("PaymentPending",detail);
            if(outcome!="CancelUnpaid")
            {
                var paymentFields=new Dictionary<string,string> {
                    ["id"]=orderId.ToString(),["IdempotencyKey"]=CommerceBrowser.Field(detail,"IdempotencyKey"),
                    ["Outcome"]=outcome=="PendingThenFailure"?"Pending":outcome,["settle"]="false" };
                using(var payment=await customer.Submit(detail,"/Store/Payment",paymentFields))
                    Assert.Equal(HttpStatusCode.Redirect,payment.StatusCode);
                using(var duplicate=await customer.Submit(detail,"/Store/Payment",new(paymentFields)))
                    Assert.Equal(HttpStatusCode.Redirect,duplicate.StatusCode);
                detail=await customer.Page(orderUrl);
                if(outcome=="PendingThenFailure")
                {
                    using var settle=await customer.Submit(detail,"/Store/Payment",new() {
                        ["id"]=orderId.ToString(),["IdempotencyKey"]=CommerceBrowser.Field(detail,"IdempotencyKey"),
                        ["Outcome"]="Failure",["settle"]="true" });
                    Assert.Equal(HttpStatusCode.Redirect,settle.StatusCode);
                    detail=await customer.Page(orderUrl);
                }
            }
            if(outcome is "Success" or "CancelUnpaid")
            {
                // Separate cancellation key: the detail page may also contain a payment form.
                using var cancel=await customer.Submit(detail,"/Store/Cancel",new() {
                    ["id"]=orderId.ToString(),["IdempotencyKey"]=Guid.NewGuid().ToString("N"),
                    ["Reason"]="Cancel demo",["refund"]=outcome=="Success"?"true":"false" });
                Assert.Equal(HttpStatusCode.Redirect,cancel.StatusCode);
                detail=await customer.Page(orderUrl);
            }
            var expected=outcome=="Success"?"Refunded":outcome=="CancelUnpaid"?"Cancelled":"Failed";
            Assert.Contains(expected,detail);
            Assert.Contains(orderId.ToString(),await customer.Page("/Store/Orders"));
            await using(var db=fixture.CreateDbContext())
            {
                var order=await db.Orders.Include(x=>x.Items).SingleAsync(x=>x.Id==orderId);
                Assert.Equal(expected,order.Status.ToString()); Assert.Equal(42.50m,order.Total);
                Assert.Equal(outcome=="CancelUnpaid"?0:1,await db.Payments.CountAsync(x=>x.OrderId==orderId));
                Assert.Equal(outcome=="Success"?1:0,await db.Refunds.CountAsync(x=>x.OrderId==orderId));
                var stock=await db.InventoryItems.Include(x=>x.Movements).SingleAsync(x=>x.Id==stockId);
                Assert.Equal((5,0,0),(stock.Available,stock.Reserved,stock.Sold));
                Assert.Equal(5L,stock.Movements.Sum(x=>(long)x.AvailableDelta));
                Assert.Equal(0L,stock.Movements.Sum(x=>(long)x.ReservedDelta));
                Assert.Equal(0L,stock.Movements.Sum(x=>(long)x.SoldDelta));
            }
        }
        finally { await web.StopAsync(); await api.StopAsync(); }
    }
}


