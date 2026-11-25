using CommerceFlow.API;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Infrastructure.Identity;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
namespace CommerceFlow.IntegrationTests;
[Trait("Category","SqlServer")]
public sealed class DevelopmentOrderDemoSqlTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Explicit_demo_seeding_runs_real_checkout_and_payment_once_without_replacing_data()
    {
        await using(var db=fixture.CreateDbContext()) await DevelopmentCatalogSeeder.SeedAsync(db,TimeProvider.System);
        await using var connection=fixture.CreateDbContext();
        await using var app=ApiHost.Build(["--environment","Development","--ConnectionStrings:CommerceFlow",connection.Database.GetConnectionString()!,
            "--Commerce:EnableExpiryWorker","false","--Logging:EventLog:LogLevel:Default","None"]);
        await using var scope=app.Services.CreateAsyncScope();
        await IdentitySetup.EnsureRolesAsync(scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>());
        var users=scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>();
        var email=Guid.NewGuid().ToString("N")+"@example.test";
        await IdentitySetup.ProvisionAdministratorAsync(users,email,"DemoOnly!"+Guid.NewGuid().ToString("N")+"a9");
        var owner=(await users.FindByEmailAsync(email))!;
        var commerce=scope.ServiceProvider.GetRequiredService<ICommerce>();
        var first=await DevelopmentOrderDemo.SeedAsync(fixture,commerce,owner.Id);
        var second=await DevelopmentOrderDemo.SeedAsync(fixture,commerce,owner.Id);
        Assert.Equal(first,second);Assert.Equal(2,first.Count);
        await using var read=fixture.CreateDbContext();
        Assert.Equal(2,await read.Orders.CountAsync());Assert.Equal(2,await read.Payments.CountAsync());
        Assert.Contains(await read.Orders.ToListAsync(),x=>x.Status==CommerceFlow.Domain.Ordering.OrderStatus.Confirmed);
        Assert.Contains(await read.Orders.ToListAsync(),x=>x.Status==CommerceFlow.Domain.Ordering.OrderStatus.Failed);
        var cart=await commerce.CartAsync(owner.Id);Assert.Empty(cart.Items);
        Assert.Equal(19,(await read.InventoryItems.SingleAsync(x=>x.VariantId==Guid.Parse("30000000-0000-0000-0000-000000000001"))).Available);
    }
}

