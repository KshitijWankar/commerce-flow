using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CommerceFlow.API;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Catalog;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Infrastructure.Identity;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;

[Trait("Category", "SqlServer")]
public sealed class IdentityManagementSqlTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static string Email() => Guid.NewGuid().ToString("N") + "@example.test";
    private static string Password() => "Aa!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + "z9";

    private sealed class Host(Microsoft.AspNetCore.Builder.WebApplication app, HttpClient client) : IAsyncDisposable
    {
        public Microsoft.AspNetCore.Builder.WebApplication App => app;
        public HttpClient Client => client;
        public async ValueTask DisposeAsync() { client.Dispose(); await app.StopAsync(); await app.DisposeAsync(); }
    }

    private async Task<Host> StartAsync()
    {
        await using var db = fixture.CreateDbContext();
        var connection = db.Database.GetConnectionString()!;
        var app = ApiHost.Build(["--environment", "Development", "--ConnectionStrings:CommerceFlow", connection,
            "--Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Logging:EventLog:LogLevel:Default", "None"]);
        app.Urls.Add("http://127.0.0.1:0");
        await using (var scope = app.Services.CreateAsyncScope())
            await IdentitySetup.EnsureRolesAsync(scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>());
        await app.StartAsync();
        var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses)) };
        return new Host(app, client);
    }

    private static async Task<AccountDto> Register(HttpClient client, string email, string password)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/register", new RegistrationRequest(email, password));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AccountDto>())!;
    }

    private static async Task Login(HttpClient client, string email, string password)
    {
        client.DefaultRequestHeaders.Authorization = null;
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var token = (await response.Content.ReadFromJsonAsync<AccessTokenDto>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(token.TokenType, token.AccessToken);
    }

    [Fact]
    public async Task Registration_ignores_role_overposting_and_hashes_password()
    {
        await using var host = await StartAsync();
        var email = Email();
        var password = Password();
        var response = await host.Client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password, roles = new[] { "Administrator" }, isActive = true });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var profile = (await response.Content.ReadFromJsonAsync<AccountDto>())!;
        Assert.Equal(CommerceRoles.Customer, Assert.Single(profile.Roles));
        await using (var db = fixture.CreateDbContext())
        {
            var user = await db.Users.SingleAsync(x => x.Id == profile.Id);
            Assert.NotEqual(password, user.PasswordHash);
            Assert.False(string.IsNullOrWhiteSpace(user.PasswordHash));
        }
        await Login(host.Client, email, password);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/v1/accounts/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync($"/api/v1/admin/products/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Customers_cannot_read_another_existing_account()
    {
        await using var host = await StartAsync();
        var email = Email(); var password = Password();
        var own = await Register(host.Client, email, password);
        var other = await Register(host.Client, Email(), Password());
        await Login(host.Client, email, password);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync($"/api/v1/accounts/{own.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync($"/api/v1/accounts/{other.Id}")).StatusCode);
    }

    [Fact]
    public async Task Repeated_invalid_login_locks_account_and_does_not_issue_a_token()
    {
        await using var host = await StartAsync();
        var email = Email(); var password = Password();
        var account = await Register(host.Client, email, password);
        for (var index = 0; index < 5; index++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.PostAsJsonAsync("/api/v1/auth/login",
                new LoginRequest(email, Password()))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(email, password))).StatusCode);
        await using var scope = host.App.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>();
        Assert.True(await users.IsLockedOutAsync((await users.FindByIdAsync(account.Id.ToString()))!));
    }

    [Fact]
    public async Task Password_change_revokes_old_token_and_old_password()
    {
        await using var host = await StartAsync();
        var email = Email(); var password = Password(); var replacement = Password();
        await Register(host.Client, email, password);
        await Login(host.Client, email, password);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync("/api/v1/accounts/me/password",
            new ChangePasswordRequest(Password(), replacement))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PostAsJsonAsync("/api/v1/accounts/me/password",
            new ChangePasswordRequest(password, replacement))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/v1/accounts/me")).StatusCode);
        host.Client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(email, password))).StatusCode);
        await Login(host.Client, email, replacement);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/v1/accounts/me")).StatusCode);
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("role")]
    [InlineData("stamp")]
    public async Task Current_database_account_state_can_revoke_a_signed_token(string change)
    {
        await using var host = await StartAsync();
        var email = Email(); var password = Password();
        var account = await Register(host.Client, email, password);
        await Login(host.Client, email, password);
        await using (var scope = host.App.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>();
            var user = (await users.FindByIdAsync(account.Id.ToString()))!;
            var result = change switch
            {
                "role" => await users.RemoveFromRoleAsync(user, CommerceRoles.Customer),
                "stamp" => await users.UpdateSecurityStampAsync(user),
                _ => await Disable()
            };
            async Task<IdentityResult> Disable() { user.IsActive = false; return await users.UpdateAsync(user); }
            Assert.True(result.Succeeded);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/v1/accounts/me")).StatusCode);
    }

    [Fact]
    public async Task Administrator_writes_are_protected_versioned_and_audited_atomically()
    {
        await using var host = await StartAsync();
        var email = Email(); var password = Password();
        var customer = await Register(host.Client, email, password);
        var adminEmail = Email(); var adminPassword = Password();
        Guid adminId;
        await using (var scope = host.App.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>();
            await IdentitySetup.ProvisionAdministratorAsync(users, adminEmail, adminPassword);
            adminId = (await users.FindByEmailAsync(adminEmail))!.Id;
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync($"/api/v1/admin/products/{Guid.NewGuid()}")).StatusCode);
        await Login(host.Client, email, password);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.PostAsJsonAsync("/api/v1/admin/categories",
            new CreateCategoryRequest("Forbidden", "forbidden"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.PostAsJsonAsync($"/api/v1/admin/inventory/{Guid.NewGuid()}/receipts",
            new ReceiveStockRequest(1, "Forbidden", Convert.ToBase64String(new byte[8])))).StatusCode);
        await Login(host.Client, adminEmail, adminPassword);
        var key = Guid.NewGuid().ToString("N");
        var categoryResponse = await host.Client.PostAsJsonAsync("/api/v1/admin/categories", new CreateCategoryRequest("Management", "management-" + key));
        Assert.Equal(HttpStatusCode.Created, categoryResponse.StatusCode);
        var category = (await categoryResponse.Content.ReadFromJsonAsync<CatalogCategoryDto>())!;
        var productResponse = await host.Client.PostAsJsonAsync("/api/v1/admin/products",
            new CreateProductRequest(category.Id, "Managed keyboard", "managed-" + key, "Description", "SKU-" + key, 99m, 3));
        Assert.Equal(HttpStatusCode.Created, productResponse.StatusCode);
        var product = (await productResponse.Content.ReadFromJsonAsync<ManagedProductDto>())!;
        var edit = new EditProductRequest(category.Id, "Renamed keyboard", "Edited description", product.Version);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PutAsJsonAsync($"/api/v1/admin/products/{product.Id}", edit)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PutAsJsonAsync($"/api/v1/admin/products/{product.Id}", edit)).StatusCode);
        var variant = Assert.Single(product.Variants);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.PutAsJsonAsync(
            $"/api/v1/admin/products/{Guid.NewGuid()}/variants/{variant.Id}/price", new PriceRequest(123m, variant.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PutAsJsonAsync(
            $"/api/v1/admin/products/{product.Id}/variants/{variant.Id}/price", new PriceRequest(123m, variant.Version))).StatusCode);
        Guid stockId;
        await using (var db = fixture.CreateDbContext())
            stockId = await db.InventoryItems.Where(x => x.VariantId == variant.Id).Select(x => x.Id).SingleAsync();
        var stock = (await host.Client.GetFromJsonAsync<ManagedInventoryDto>($"/api/v1/admin/inventory/{stockId}"))!;
        var receipt = new ReceiveStockRequest(7, "Test supplier receipt", stock.Version);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PostAsJsonAsync($"/api/v1/admin/inventory/{stockId}/receipts", receipt)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PostAsJsonAsync($"/api/v1/admin/inventory/{stockId}/receipts", receipt)).StatusCode);
        stock = (await host.Client.GetFromJsonAsync<ManagedInventoryDto>($"/api/v1/admin/inventory/{stockId}"))!;
        Assert.Equal(10, stock.Available);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PutAsJsonAsync($"/api/v1/admin/inventory/{stockId}/threshold",
            new ThresholdRequest(0, stock.Version))).StatusCode);
        await using (var db = fixture.CreateDbContext())
        {
            var persisted = await db.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == stockId);
            Assert.Equal(0, persisted.LowStockThreshold);
            Assert.Equal(2, persisted.Movements.Count);
            Assert.Equal(10L, persisted.Movements.Sum(x => (long)x.AvailableDelta));
            Assert.Equal(adminId, persisted.Movements.Single(x => x.Kind == InventoryMovementKind.Received).ActorId);
            Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.ResourceId == product.Id && x.Action == "ProductUpdated"));
            Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.ResourceId == stockId && x.Action == "InventoryReceived"));
            Assert.False(await db.AuditLogs.AnyAsync(x => x.ActorId == customer.Id &&
                (x.Action == "ProductCreated" || x.Action == "InventoryReceived" || x.Action == "CategoryCreated")));
        }
        product = (await host.Client.GetFromJsonAsync<ManagedProductDto>($"/api/v1/admin/products/{product.Id}"))!;
        using var delete = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/admin/products/{product.Id}")
        { Content = JsonContent.Create(new VersionRequest(product.Version)) };
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.SendAsync(delete)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync($"/api/v1/catalog/products/{product.Id}")).StatusCode);
    }
}


