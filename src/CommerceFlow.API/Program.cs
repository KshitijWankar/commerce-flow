using CommerceFlow.Application.Commerce;
using CommerceFlow.Infrastructure.Identity;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

await using var app = CommerceFlow.API.ApiHost.Build(args);
var seed = app.Configuration.GetValue<bool>("seed");
var provision = app.Configuration.GetValue<bool>("provision-admin");
var demo=app.Configuration.GetValue<bool>("seed-demo");
if(demo&&app.Services.GetRequiredService<ProcessingProfile>().Distributed)throw new InvalidOperationException("Use the asynchronous distributed acceptance scenarios for this profile.");
if(demo && !provision) throw new InvalidOperationException("Demo transactions require explicit --provision-admin=true and operator credentials.");
if (seed || provision || demo)
{
    if (!app.Environment.IsDevelopment())
        throw new InvalidOperationException("Setup commands are Development-only.");
    await using var scope = app.Services.CreateAsyncScope();
    await IdentitySetup.EnsureRolesAsync(scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>());
    if (seed || demo)
    {
        await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<CommerceFlowDbContext>>().CreateDbContextAsync();
        await DevelopmentCatalogSeeder.SeedAsync(db,TimeProvider.System,distributed:app.Services.GetRequiredService<ProcessingProfile>().Distributed);
    }
    if (provision)
    {
        var email = app.Configuration["CommerceFlowAdmin:Email"] ?? throw new InvalidOperationException("Supply CommerceFlowAdmin:Email via secrets.");
        var password = app.Configuration["CommerceFlowAdmin:Password"] ?? throw new InvalidOperationException("Supply CommerceFlowAdmin:Password via secrets.");
        var users=scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>();
        await IdentitySetup.ProvisionAdministratorAsync(users, email, password);
        if(demo)
        {
            var owner=(await users.FindByEmailAsync(email))!;
            var orders=await DevelopmentOrderDemo.SeedAsync(scope.ServiceProvider.GetRequiredService<IDbContextFactory<CommerceFlowDbContext>>(),scope.ServiceProvider.GetRequiredService<ICommerce>(),owner.Id);
            Console.WriteLine($"Development demo orders ready: {orders.Count}. No real funds processed.");
        }
    }
    return;
}
await app.RunAsync();


