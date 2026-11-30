using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using CommerceFlow.API;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Infrastructure.Identity;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;
[Trait("Category","SqlServer")]
public sealed partial class Phase6ReplayHttpSqlTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private readonly string _key=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private async Task<WebApplication> Start()
    {
        await using var db=fixture.CreateDbContext();
        var app=ApiHost.Build(["--environment","Development","--ConnectionStrings:CommerceFlow",db.Database.GetConnectionString()!,
            "--Jwt:SigningKey",_key,"--Commerce:EnableExpiryWorker","false","--Logging:EventLog:LogLevel:Default","None"]);
        app.Urls.Add("http://127.0.0.1:0");await app.StartAsync();return app;
    }
    private static HttpClient Client(WebApplication app,string? token=null)
    {
        var client=new HttpClient {BaseAddress=new(Assert.Single(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses))};
        if(token is not null) client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token);
        return client;
    }
    private static async Task<string> Register(HttpClient client)
    {
        var email=Guid.NewGuid().ToString("N")+"@example.test";var password="ReliabilityOnly!"+Guid.NewGuid().ToString("N")+"a9";
        using var registration=await client.PostAsJsonAsync("api/v1/auth/register",new RegistrationRequest(email,password));
        Assert.Equal(HttpStatusCode.Created,registration.StatusCode);
        using var login=await client.PostAsJsonAsync("api/v1/auth/login",new LoginRequest(email,password));login.EnsureSuccessStatusCode();
        return (await login.Content.ReadFromJsonAsync<AccessTokenDto>())!.AccessToken;
    }
    private async Task Seed(WebApplication app)
    {
        await using var scope=app.Services.CreateAsyncScope();
        await IdentitySetup.EnsureRolesAsync(scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>());
        await using var db=fixture.CreateDbContext();await DevelopmentCatalogSeeder.SeedAsync(db,TimeProvider.System);
    }
    [Fact]
    public async Task Independent_api_hosts_and_restart_replay_committed_checkout_and_payment_without_duplicate_effects()
    {
        await using var first=await Start();await Seed(first);
        await using var second=await Start();using var a=Client(first);
        var token=await Register(a);a.DefaultRequestHeaders.Authorization=new("Bearer",token);using var b=Client(second,token);
        var cart=(await a.GetFromJsonAsync<CartDto>("api/v1/cart"))!;
        using var add=await a.PutAsJsonAsync("api/v1/cart/items/30000000-0000-0000-0000-000000000001",new CartItemRequest(1,cart.Version));
        add.EnsureSuccessStatusCode();cart=(await add.Content.ReadFromJsonAsync<CartDto>())!;
        var request=new CheckoutRequest(Guid.NewGuid().ToString("N"),cart.Version,cart.Quote,
            new("Replay buyer","12 Test Road",null,"Pune","MH","411001","IN"));
        var start=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<CheckoutDto> Checkout(HttpClient client)
        {await start.Task;using var result=await client.PostAsJsonAsync("api/v1/cart/checkout",request);result.EnsureSuccessStatusCode();return (await result.Content.ReadFromJsonAsync<CheckoutDto>())!;}
        var one=Checkout(a);var two=Checkout(b);start.SetResult();var orders=await Task.WhenAll(one,two).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(orders[0],orders[1]);var id=orders[0].OrderId;
        var pay=new PaymentRequest(Guid.NewGuid().ToString("N"),SimulatedPaymentOutcome.Success);
        // Observe successful completion, intentionally discard the body: the client
        // must later recover through the durable operation identity, not memory.
        using(var lost=await a.PostAsJsonAsync($"api/v1/orders/{id}/payment",pay)) lost.EnsureSuccessStatusCode();
        await first.StopAsync();await second.StopAsync();
        await using var restarted=await Start();using var recovered=Client(restarted,token);
        using var checkoutReplay=await recovered.PostAsJsonAsync("api/v1/cart/checkout",request);
        checkoutReplay.EnsureSuccessStatusCode();Assert.Equal(orders[0],await checkoutReplay.Content.ReadFromJsonAsync<CheckoutDto>());
        using var paymentReplay=await recovered.PostAsJsonAsync($"api/v1/orders/{id}/payment",pay);
        paymentReplay.EnsureSuccessStatusCode();Assert.Equal("Succeeded",(await paymentReplay.Content.ReadFromJsonAsync<PaymentDto>())!.State);
        using var changed=await recovered.PostAsJsonAsync($"api/v1/orders/{id}/payment",pay with {Outcome=SimulatedPaymentOutcome.Failure});
        Assert.Equal(HttpStatusCode.Conflict,changed.StatusCode);
        var details=JsonDocument.Parse(await changed.Content.ReadAsStringAsync());
        Assert.Equal("resource_conflict",details.RootElement.GetProperty("code").GetString());
        Assert.False(details.RootElement.GetProperty("retryable").GetBoolean());Assert.False(string.IsNullOrEmpty(details.RootElement.GetProperty("traceId").GetString()));
        using var outsider=Client(restarted);var otherToken=await Register(outsider);outsider.DefaultRequestHeaders.Authorization=new("Bearer",otherToken);
        using var denied=await outsider.PostAsJsonAsync($"api/v1/orders/{id}/payment",pay);Assert.Equal(HttpStatusCode.NotFound,denied.StatusCode);
        await using var db=fixture.CreateDbContext();
        Assert.Equal(1,await db.Payments.CountAsync(x=>x.OrderId==id));
        Assert.Equal(2,await db.CommerceOperations.CountAsync(x=>x.OrderId==id));
        Assert.Equal(1,await db.Movements.CountAsync(x=>x.OrderId==id&&x.Kind==CommerceFlow.Domain.Inventory.InventoryMovementKind.Captured));
        Assert.Equal(1,await db.Orders.CountAsync(x=>x.Id==id));
    }
}
