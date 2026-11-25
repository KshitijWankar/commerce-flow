using System.Net.Http.Json;
using System.Net;
using System.Security.Cryptography;
using CommerceFlow.API;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Identity;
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
public sealed class AdminEditingMvcSqlTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static Uri Address(WebApplication app)=>new(Assert.Single(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses));
    private sealed class Hosts(WebApplication api,WebApplication web,Guid adminId,string email,string password) : IAsyncDisposable
    {
        public WebApplication Api=>api;
        public Guid AdminId=>adminId;
        public async Task<CommerceBrowser> Administrator()
        {
            var browser=new CommerceBrowser(Address(web));
            using var login=await browser.Submit(await browser.Page("/Account/Login"),"/Account/Login",new() { ["Email"]=email,["Password"]=password });
            Assert.Equal(HttpStatusCode.Redirect,login.StatusCode);return browser;
        }
        public async ValueTask DisposeAsync(){await web.StopAsync();await api.StopAsync();await web.DisposeAsync();await api.DisposeAsync();}
    }
    private async Task<Hosts> Start()
    {
        await using var db=fixture.CreateDbContext();
        var api=ApiHost.Build(["--environment","Development","--ConnectionStrings:CommerceFlow",db.Database.GetConnectionString()!,
            "--Jwt:SigningKey",Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),"--Commerce:EnableExpiryWorker","false","--Logging:EventLog:LogLevel:Default","None"]);
        var email=Guid.NewGuid().ToString("N")+"@example.test";var password="OperatorOnly!"+Guid.NewGuid().ToString("N")+"a9";Guid admin;
        await using(var scope=api.Services.CreateAsyncScope())
        {
            await IdentitySetup.EnsureRolesAsync(scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>());
            var users=scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>();
            await IdentitySetup.ProvisionAdministratorAsync(users,email,password);admin=(await users.FindByEmailAsync(email))!.Id;
        }
        api.Urls.Add("http://127.0.0.1:0");await api.StartAsync();
        var web=CommerceFlow.Web.WebHost.Build(["--environment","Development","--CommerceApi:BaseUrl",Address(api).ToString(),"--Logging:EventLog:LogLevel:Default","None"],
            services=>services.AddDataProtection().UseEphemeralDataProtectionProvider());
        web.Urls.Add("http://127.0.0.1:0");await web.StartAsync();return new(api,web,admin,email,password);
    }
    private static async Task Redirect(Task<HttpResponseMessage> pending)
    { using var response=await pending;Assert.Equal(HttpStatusCode.Redirect,response.StatusCode); }

    [Fact]
    public async Task Catalog_and_inventory_forms_use_versions_preserve_history_and_enforce_stock_bounds()
    {
        await using var hosts=await Start();using var browser=await hosts.Administrator();
        var suffix=Guid.NewGuid().ToString("N");
        await Redirect(browser.Submit(await browser.Page("/AdminManage/CreateCategory"),"/AdminManage/CreateCategory",new() { ["Name"]="Operator category",["Slug"]="op-"+suffix }));
        Guid categoryId;await using(var db=fixture.CreateDbContext()) categoryId=(await db.Categories.SingleAsync(x=>x.Slug=="op-"+suffix)).Id;
        await Redirect(browser.Submit(await browser.Page("/AdminManage/CreateProduct"),"/AdminManage/CreateProduct",new() {
            ["Name"]="Operator product",["Slug"]="op-product-"+suffix,["CategoryId"]=categoryId.ToString(),["Description"]="Real admin journey",
            ["Sku"]="OP-"+suffix,["Price"]="42.50",["InitialStock"]="5",["ImageKey"]="keyboard" }));
        Guid productId,variantId,stockId;
        await using(var db=fixture.CreateDbContext())
        { productId=(await db.Products.SingleAsync(x=>x.Slug=="op-product-"+suffix)).Id;variantId=(await db.Variants.SingleAsync(x=>x.ProductId==productId)).Id;stockId=(await db.InventoryItems.SingleAsync(x=>x.VariantId==variantId)).Id; }
        var product=await browser.Page("/AdminManage/Product/"+productId);
        var edit=CommerceBrowser.Form(product,"Product");
        await Redirect(browser.Submit(edit,"/AdminManage/Product/"+productId,new() {
            ["Name"]="Renamed product",["Description"]="Updated details",["CategoryId"]=categoryId.ToString(),["ImageKey"]="headphones",["Version"]=CommerceBrowser.Field(edit,"Version") }));
        product=await browser.Page("/AdminManage/Product/"+productId);
        edit=CommerceBrowser.Form(product,"EditVariant",variantId);
        await Redirect(browser.Submit(edit,"/AdminManage/EditVariant/"+productId+"?variantId="+variantId,new() {
            ["Name"]="Renamed variant",["Price"]="45.00",["Version"]=CommerceBrowser.Field(edit,"Version"),["Sku"]="FORGED-SKU" }));
        await using(var db=fixture.CreateDbContext())
        { var variant=await db.Variants.SingleAsync(x=>x.Id==variantId);Assert.Equal("Renamed variant",variant.Name);Assert.Equal("OP-"+suffix,variant.Sku);Assert.Equal("headphones",(await db.ProductImages.SingleAsync(x=>x.ProductId==productId)).AssetKey);Assert.Equal(45m,variant.Price); }
        product=await browser.Page("/AdminManage/Product/"+productId);edit=CommerceBrowser.Form(product,"CreateVariant");
        await Redirect(browser.Submit(edit,"/AdminManage/CreateVariant/"+productId,new() {
            ["Name"]="Second variant",["Sku"]="OP-SECOND-"+suffix,["Price"]="12.50",["InitialStock"]="2",["ProductVersion"]=CommerceBrowser.Field(edit,"ProductVersion") }));
        var stock=await browser.Page("/AdminManage/Stock/"+stockId);
        var adjustment=new Dictionary<string,string> { ["Delta"]="-2",["Reason"]="Damaged units",["Version"]=CommerceBrowser.Field(stock,"Version") };
        await Redirect(browser.Submit(stock,"/AdminManage/Adjust/"+stockId,new(adjustment)));
        using(var duplicate=await browser.Submit(stock,"/AdminManage/Adjust/"+stockId,new(adjustment))) Assert.Equal(HttpStatusCode.Conflict,duplicate.StatusCode);
        stock=await browser.Page("/AdminManage/Stock/"+stockId);
        using(var invalid=await browser.Submit(stock,"/AdminManage/Adjust/"+stockId,new() {
            ["Delta"]="-99",["Reason"]="Cannot consume unavailable stock",["Version"]=CommerceBrowser.Field(stock,"Version") })) Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
        await Redirect(browser.Submit(stock,"/AdminManage/Receive/"+stockId,new() {
            ["Quantity"]="4",["Reason"]="Delivery",["Version"]=CommerceBrowser.Field(stock,"Version") }));
        stock=await browser.Page("/AdminManage/Stock/"+stockId);
        await Redirect(browser.Submit(stock,"/AdminManage/Threshold/"+stockId,new() { ["Threshold"]="1",["Version"]=CommerceBrowser.Field(stock,"Version") }));
        await using(var db=fixture.CreateDbContext())
        {
            var item=await db.InventoryItems.Include(x=>x.Movements).SingleAsync(x=>x.Id==stockId);
            Assert.Equal((7,0,0),(item.Available,item.Reserved,item.Sold));Assert.Equal(1,item.LowStockThreshold);
            Assert.Single(item.Movements.Where(x=>x.Kind==InventoryMovementKind.Adjusted));
            Assert.Equal(7L,item.Movements.Sum(x=>(long)x.AvailableDelta));
            Assert.Equal(hosts.AdminId,item.Movements.Single(x=>x.Kind==InventoryMovementKind.Adjusted).ActorId);
        }
        var category=await browser.Page("/AdminManage/Category/"+categoryId);
        using(var inUse=await browser.Submit(category,"/AdminManage/DeleteCategory/"+categoryId,new() { ["Version"]=CommerceBrowser.Field(category,"Version") }))
            Assert.Equal(HttpStatusCode.Conflict,inUse.StatusCode);
        await Redirect(browser.Submit(category,"/AdminManage/Category/"+categoryId,new() { ["Name"]="Renamed category",["Version"]=CommerceBrowser.Field(category,"Version") }));
        product=await browser.Page("/AdminManage/Product/"+productId);edit=CommerceBrowser.Form(product,"RetireVariant",variantId);
        await Redirect(browser.Submit(edit,"/AdminManage/RetireVariant/"+productId+"?variantId="+variantId,new() { ["Version"]=CommerceBrowser.Field(edit,"Version") }));
        product=await browser.Page("/AdminManage/Product/"+productId);edit=CommerceBrowser.Form(product,"RetireProduct");
        await Redirect(browser.Submit(edit,"/AdminManage/RetireProduct/"+productId,new() { ["Version"]=CommerceBrowser.Field(edit,"Version") }));
        await using(var db=fixture.CreateDbContext()) Assert.True((await db.Products.SingleAsync(x=>x.Id==productId)).IsDeleted);
        Assert.Contains("StockAdjusted",await browser.Page("/AdminManage/Activity/"+stockId));
        Assert.Contains("Adjusted",await browser.Page("/Admin/Movements/"+stockId));
        await Redirect(browser.Submit(await browser.Page("/AdminManage/CreateCategory"),"/AdminManage/CreateCategory",new() { ["Name"]="Unused",["Slug"]="unused-"+suffix }));
        Guid unused;await using(var db=fixture.CreateDbContext()) unused=(await db.Categories.SingleAsync(x=>x.Slug=="unused-"+suffix)).Id;
        category=await browser.Page("/AdminManage/Category/"+unused);
        await Redirect(browser.Submit(category,"/AdminManage/DeleteCategory/"+unused,new() { ["Version"]=CommerceBrowser.Field(category,"Version") }));
        await using(var db=fixture.CreateDbContext()) Assert.False(await db.Categories.AnyAsync(x=>x.Id==unused));
    }

    private async Task<Guid> PaidOrder(Hosts hosts,bool capture=true)
    {
        await using var scope=hosts.Api.Services.CreateAsyncScope();
        var users=scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>();
        var customer=new CommerceUser { Id=Guid.NewGuid(),UserName=Guid.NewGuid().ToString("N")+"@example.test",Email=Guid.NewGuid().ToString("N")+"@example.test" };
        Assert.True((await users.CreateAsync(customer,"BuyerOnly!"+Guid.NewGuid().ToString("N")+"a9")).Succeeded);
        Assert.True((await users.AddToRoleAsync(customer,CommerceRoles.Customer)).Succeeded);
        Guid variantId;await using(var db=fixture.CreateDbContext())
        {
            var suffix=Guid.NewGuid().ToString("N");var category=new CommerceFlow.Domain.Catalog.Category(Guid.NewGuid(),"Financial","fin-"+suffix);
            var product=new CommerceFlow.Domain.Catalog.Product(Guid.NewGuid(),category.Id,"Financial","fin-product-"+suffix,"Admin order");
            var variant=new CommerceFlow.Domain.Catalog.ProductVariant(Guid.NewGuid(),product.Id,suffix,"Standard",20m);
            db.AddRange(category,product,variant,new InventoryItem(Guid.NewGuid(),variant.Id,2,DateTimeOffset.UtcNow));await db.SaveChangesAsync();variantId=variant.Id;
        }
        var commerce=scope.ServiceProvider.GetRequiredService<ICommerce>();var cart=await commerce.CartAsync(customer.Id);
        cart=await commerce.SetItemAsync(customer.Id,variantId,new(1,cart.Version));
        var order=await commerce.CheckoutAsync(customer.Id,new(Guid.NewGuid().ToString("N"),cart.Version,cart.Quote,new("Buyer","12 Road",null,"Pune","MH","411001","IN")),"admin-test");
        if(capture) await commerce.PayAsync(customer.Id,order.OrderId,new(Guid.NewGuid().ToString("N"),SimulatedPaymentOutcome.Success),false,"admin-test");
        return order.OrderId;
    }
    [Fact]
    public async Task Administrator_refund_is_idempotent_preserves_owner_and_records_administrator_actor()
    {
        await using var hosts=await Start();using var browser=await hosts.Administrator();var id=await PaidOrder(hosts);
        var page=await browser.Page("/AdminManage/Order/"+id);
        var fields=new Dictionary<string,string> { ["IdempotencyKey"]=CommerceBrowser.Field(page,"IdempotencyKey"),["Reason"]="Administrator approved cancellation",["refund"]="true" };
        await Redirect(browser.Submit(page,"/AdminManage/Cancel/"+id,new(fields)));
        await Redirect(browser.Submit(page,"/AdminManage/Cancel/"+id,new(fields)));
        Assert.Contains("Refunded",await browser.Page("/AdminManage/Order/"+id));
        await using var db=fixture.CreateDbContext();
        var order=await db.Orders.Include(x=>x.History).SingleAsync(x=>x.Id==id);
        Assert.NotEqual(hosts.AdminId,order.CustomerId);
        Assert.Equal(order.CustomerId,(await db.Refunds.SingleAsync(x=>x.OrderId==id)).CustomerId);
        Assert.Equal("administrator:"+hosts.AdminId.ToString("N"),order.History.Single(x=>x.To==CommerceFlow.Domain.Ordering.OrderStatus.Refunded).Actor);
        Assert.Equal(hosts.AdminId,(await db.AuditLogs.SingleAsync(x=>x.ResourceId==id && x.Action=="OrderRefunded")).ActorId);
        Assert.Equal(hosts.AdminId,(await db.Movements.SingleAsync(x=>x.OrderId==id && x.Kind==InventoryMovementKind.Returned)).ActorId);
        Assert.Equal(1,await db.Refunds.CountAsync(x=>x.OrderId==id));
    }
    [Fact]
    public async Task Fulfillment_forms_reject_skips_and_late_refunds_and_follow_valid_lifecycle()
    {
        await using var hosts=await Start();using var browser=await hosts.Administrator();var id=await PaidOrder(hosts);
        var page=await browser.Page("/AdminManage/Order/"+id);
        using(var skip=await browser.Submit(page,"/AdminManage/Fulfill/"+id,new() { ["Action"]="Deliver" })) Assert.Equal(HttpStatusCode.Conflict,skip.StatusCode);
        foreach(var action in new[]{"Process","Ship","Deliver"})
        {
            page=await browser.Page("/AdminManage/Order/"+id);
            await Redirect(browser.Submit(page,"/AdminManage/Fulfill/"+id,new() { ["Action"]=action }));
        }
        page=await browser.Page("/AdminManage/Order/"+id);Assert.Contains("Delivered",page);
        using var refund=await browser.Submit(page,"/AdminManage/Cancel/"+id,new() { ["IdempotencyKey"]=Guid.NewGuid().ToString("N"),["Reason"]="No return evidence",["refund"]="true" });
        Assert.Equal(HttpStatusCode.Conflict,refund.StatusCode);
    }
    [Fact]
    public async Task Customer_state_forms_revoke_sessions_reject_stale_updates_and_protect_administrators()
    {
        await using var hosts=await Start();using var browser=await hosts.Administrator();
        var email=Guid.NewGuid().ToString("N")+"@example.test";var password="BuyerOnly!"+Guid.NewGuid().ToString("N")+"a9";Guid id;
        await using(var scope=hosts.Api.Services.CreateAsyncScope())
        {
            var users=scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>();
            var user=new CommerceUser { Id=Guid.NewGuid(),Email=email,UserName=email };
            Assert.True((await users.CreateAsync(user,password)).Succeeded);Assert.True((await users.AddToRoleAsync(user,CommerceRoles.Customer)).Succeeded);id=user.Id;
        }
        using var client=new HttpClient { BaseAddress=Address(hosts.Api) };
        using var login=await client.PostAsJsonAsync("api/v1/auth/login",new LoginRequest(email,password));
        var token=(await login.Content.ReadFromJsonAsync<AccessTokenDto>())!;
        client.DefaultRequestHeaders.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",token.AccessToken);
        Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("api/v1/accounts/me")).StatusCode);
        var page=await browser.Page("/AdminManage/Customer/"+id);
        var fields=new Dictionary<string,string> { ["Active"]="false",["Version"]=CommerceBrowser.Field(page,"Version"),["Reason"]="Support request" };
        await Redirect(browser.Submit(page,"/AdminManage/Customer/"+id,new(fields)));
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("api/v1/accounts/me")).StatusCode);
        using(var stale=await browser.Submit(page,"/AdminManage/Customer/"+id,new(fields))) Assert.Equal(HttpStatusCode.Conflict,stale.StatusCode);
        page=await browser.Page("/AdminManage/Customer/"+id);
        await Redirect(browser.Submit(page,"/AdminManage/Customer/"+id,new() { ["Active"]="true",["Version"]=CommerceBrowser.Field(page,"Version"),["Reason"]="Support completed" }));
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("api/v1/accounts/me")).StatusCode);
        Assert.Contains("protected",await browser.Page("/AdminManage/Customer/"+hosts.AdminId));
        await using var db=fixture.CreateDbContext();
        var admin=await db.Users.SingleAsync(x=>x.Id==hosts.AdminId);
        using var forbidden=await browser.Submit(page,"/AdminManage/Customer/"+hosts.AdminId,new() { ["Active"]="false",["Version"]=admin.ConcurrencyStamp!,["Reason"]="Attempt" });
        Assert.Equal(HttpStatusCode.Conflict,forbidden.StatusCode);
    }

    [Fact]
    public async Task Administrator_can_cancel_unpaid_order_once_without_creating_a_payment()
    {
        await using var hosts=await Start();using var browser=await hosts.Administrator();var id=await PaidOrder(hosts,false);
        var page=await browser.Page("/AdminManage/Order/"+id);
        var fields=new Dictionary<string,string> { ["IdempotencyKey"]=CommerceBrowser.Field(page,"IdempotencyKey"),["Reason"]="Support cancelled unpaid order",["refund"]="false" };
        await Redirect(browser.Submit(page,"/AdminManage/Cancel/"+id,new(fields)));
        await Redirect(browser.Submit(page,"/AdminManage/Cancel/"+id,new(fields)));
        await using var db=fixture.CreateDbContext();
        var order=await db.Orders.Include(x=>x.History).SingleAsync(x=>x.Id==id);
        Assert.Equal(CommerceFlow.Domain.Ordering.OrderStatus.Cancelled,order.Status);
        Assert.Equal("administrator:"+hosts.AdminId.ToString("N"),order.History.Single(x=>x.To==CommerceFlow.Domain.Ordering.OrderStatus.Cancelled).Actor);
        Assert.False(await db.Payments.AnyAsync(x=>x.OrderId==id));Assert.False(await db.Refunds.AnyAsync(x=>x.OrderId==id));
        Assert.Equal(hosts.AdminId,(await db.AuditLogs.SingleAsync(x=>x.ResourceId==id && x.Action=="OrderCancelled")).ActorId);
        Assert.Equal(1,await db.Movements.CountAsync(x=>x.OrderId==id && x.Kind==InventoryMovementKind.Released));
    }
}
