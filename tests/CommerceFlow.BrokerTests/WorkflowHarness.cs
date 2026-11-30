using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CommerceFlow.API;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Infrastructure.Identity;
using CommerceFlow.Infrastructure.Persistence;
using CommerceFlow.IntegrationTests;
using CommerceFlow.Inventory.API;
using CommerceFlow.Inventory.Infrastructure;
using CommerceFlow.Payments.API;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
namespace CommerceFlow.BrokerTests;

internal sealed class WorkflowHarness:IAsyncDisposable
{
    public DistributedSqlFixture Sql {get;}=new();public RabbitFixture Rabbit {get;}=new();
    public WebApplication Core {get;private set;}=null!;public WebApplication? Inventory {get;private set;}
    public WebApplication? Payments {get;private set;}
    public string InventoryKey {get;}=Key();public string PaymentKey {get;}=Key();
    private readonly string _jwt=Key();private X509Certificate2? _cert;private FixtureTlsMaterial? _tls;
    private Uri? _inventoryAddress;private Uri? _paymentAddress;
    public Guid Customer {get;}=Guid.NewGuid();
    internal X509Certificate2 ProcessCertificate=>_cert!;
    internal FixtureTlsMaterial ProcessTlsMaterial=>_tls??throw new InvalidOperationException("Fixture TLS material was not initialized.");
    internal Uri InventoryEndpoint=>_inventoryAddress!;
    public Guid Variant=>Guid.Parse("30000000-0000-0000-0000-000000000003");
    public static string Key()=>Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    public static Uri Address(WebApplication app)=>new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
    private void Configure(IServiceCollection services)
    {
        services.AddSingleton<TimeProvider>(Sql.Clock);
        services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(x=>x.ConfigureHttpsDefaults(https=>https.ServerCertificate=_cert!));
    }
    public async Task InitializeAsync()
    {
        await Sql.InitializeAsync();await Rabbit.InitializeAsync();_tls=FixtureTlsMaterial.Create();_cert=_tls.ImportServerCertificate();
        await StartInventory();await StartPayments();
        await StartCore();
        await using(var db=Sql.Core.CreateDbContext())await DevelopmentCatalogSeeder.SeedAsync(db,Sql.Clock,distributed:true);
        await Eventually(async()=>{await using var db=Sql.Core.CreateDbContext();return await db.Set<CommerceFlow.Infrastructure.Distributed.InventoryProjection>().CountAsync()==3;});
    }
    public async Task RestartCore()
    {
        var address=Address(Core);await Core.StopAsync();await Core.DisposeAsync();await StartCore(address.ToString());
    }
    private async Task StartCore(string address="http://127.0.0.1:0")
    {
        Core=ApiHost.Build(["--environment","Development","--ConnectionStrings:CommerceFlow",Sql.Core.Connection,"--Commerce:ProcessingProfile","Distributed", "--Jwt:SigningKey",_jwt,
            "--RabbitMQ:ConnectionUri",Rabbit.UriFor("ordering"),"--Services:inventory:BaseUrl",(_inventoryAddress??throw new InvalidOperationException("Inventory fixture endpoint was not initialized.")).ToString(),"--Services:payments:BaseUrl",(_paymentAddress??throw new InvalidOperationException("Payments fixture endpoint was not initialized.")).ToString(),
            "--Services:inventory:SigningKey",InventoryKey,"--Services:payments:SigningKey",PaymentKey,"--Logging:EventLog:LogLevel:Default","None"],services=>{
                Configure(services);
                services.AddHttpClient("owned-commerce").ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{
                    ServerCertificateCustomValidationCallback=(_,actual,_,_)=>actual is not null&&actual.RawData.SequenceEqual(_cert!.RawData)
                });
            });
        await using(var scope=Core.Services.CreateAsyncScope())await IdentitySetup.EnsureRolesAsync(scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>());
        Core.Urls.Add(address);await Core.StartAsync();
    }
    public async Task StartInventory()
    {
        Inventory=InventoryHost.Build(["--environment","Development","--ConnectionStrings:Inventory",Sql.Inventory.Connection,"--Services:inventory:SigningKey",InventoryKey,
            "--RabbitMQ:ConnectionUri",Rabbit.UriFor("inventory"),"--Logging:EventLog:LogLevel:Default","None"],Configure);
        Inventory.Urls.Add(_inventoryAddress?.ToString()??"https://127.0.0.1:0");await Inventory.StartAsync();_inventoryAddress=Address(Inventory);
    }
    public async Task StopInventory()
    {if(Inventory is not null){await Inventory.StopAsync();await Inventory.DisposeAsync();Inventory=null;}}
    public async Task StartPayments()
    {
        Payments=PaymentsHost.Build(["--environment","Development","--ConnectionStrings:Payments",Sql.Payments.Connection,"--Services:payments:SigningKey",PaymentKey,
            "--RabbitMQ:ConnectionUri",Rabbit.UriFor("payments"),"--Logging:EventLog:LogLevel:Default","None"],Configure);
        Payments.Urls.Add(_paymentAddress?.ToString()??"https://127.0.0.1:0");await Payments.StartAsync();_paymentAddress=Address(Payments);
    }
    public async Task StopPayments()
    {if(Payments is not null){await Payments.StopAsync();await Payments.DisposeAsync();Payments=null;}}
    public async Task<T> Commerce<T>(Func<IDistributedCommerce,Task<T>> action)
    {await using var scope=Core.Services.CreateAsyncScope();return await action(scope.ServiceProvider.GetRequiredService<IDistributedCommerce>());}
    public async Task<OperationAcceptedDto> Checkout(Guid? customer=null)
    {
        var owner=customer??Customer;var cart=await Commerce(c=>c.CartAsync(owner));cart=await Commerce(c=>c.SetItemAsync(owner,Variant,new(1,cart.Version)));
        return await Commerce(c=>c.CheckoutAsync(owner,new(Guid.NewGuid().ToString("N"),cart.Version,cart.Quote,new("Fixture customer","42 Test Road",null,"Pune","MH","411001","IN")),"broker-fixture"));
    }
    public Task<DistributedOrderDto> Order(Guid order,Guid? customer=null)=>Commerce(c=>c.FindAsync(customer??Customer,order));
    public async Task AwaitPhase(Guid order,string phase,Guid? customer=null)=>await Eventually(async()=>(await Order(order,customer)).Phase==phase);
    public async Task AssertBalances(int available,int reserved,int sold,int payments,int refunds)
    {
        await using var inventory=Sql.Inventory.CreateDbContext();var stock=await inventory.Stock.Include(x=>x.Movements).SingleAsync(x=>x.VariantId==Variant);
        Assert.Equal(available,stock.Available);Assert.Equal(reserved,stock.Reserved);Assert.Equal(sold,stock.Sold);
        Assert.Equal(stock.Available,stock.Movements.Sum(x=>x.AvailableDelta));Assert.Equal(stock.Reserved,stock.Movements.Sum(x=>x.ReservedDelta));Assert.Equal(stock.Sold,stock.Movements.Sum(x=>x.SoldDelta));
        await using var money=Sql.Payments.CreateDbContext();Assert.Equal(payments,await money.Payments.CountAsync());Assert.Equal(refunds,await money.Refunds.CountAsync());
    }
    public async Task<HttpClient> Administrator()
    {
        var email="broker-admin-"+Guid.NewGuid().ToString("N")+"@example.test";var password="FixtureOnly!"+Guid.NewGuid().ToString("N")+"a9";
        await using(var scope=Core.Services.CreateAsyncScope())await IdentitySetup.ProvisionAdministratorAsync(scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>(),email,password);
        var client=new HttpClient{BaseAddress=Address(Core)};
        // Business deadlines use a controlled clock. Sign a genuine fixture JWT
        // with wall time so the unmodified lifetime validator is still exercised.
        await using var authenticated=Core.Services.CreateAsyncScope();
        var account=await authenticated.ServiceProvider.GetRequiredService<CommerceFlow.Application.Identity.IAccounts>().AuthenticateAsync(new(email,password));Assert.NotNull(account);
        var token=authenticated.ServiceProvider.GetRequiredService<CommerceFlow.API.Security.JwtAccessTokens>().Issue(account,DateTimeOffset.UtcNow);
        client.DefaultRequestHeaders.Authorization=new("Bearer",token.AccessToken);return client;
    }
    public static Task Eventually(Func<Task<bool>> predicate,int seconds=60)=>Eventually(_=>predicate(),seconds);
    public static async Task Eventually(Func<CancellationToken,Task<bool>> predicate,int seconds=60)
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        string? pending=null;
        while(!deadline.IsCancellationRequested)
        {
            try{if(await predicate(deadline.Token))return;pending=null;}
            catch(RabbitObservationPendingException error){pending=error.Message;}
            catch(OperationCanceledException) when(deadline.IsCancellationRequested){break;}
            try{await Task.Delay(100,deadline.Token);}catch(OperationCanceledException) when(deadline.IsCancellationRequested){break;}
        }
        Assert.Fail("Required persisted/broker condition was not observed before its bounded deadline. "+pending);
    }    public async ValueTask DisposeAsync()
    {
        try{if(Core is not null){await Core.StopAsync();await Core.DisposeAsync();}await StopInventory();await StopPayments();}
        finally{_cert?.Dispose();_tls?.Dispose();try{await Rabbit.DisposeAsync();}finally{await Sql.DisposeAsync();}}
    }
}
