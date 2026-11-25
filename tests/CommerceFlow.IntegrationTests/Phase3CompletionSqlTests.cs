using Microsoft.EntityFrameworkCore.Infrastructure;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CommerceFlow.API;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Catalog;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;

[Trait("Category", "SqlServer")]
public sealed class Phase3CompletionSqlTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static string Email() => Guid.NewGuid().ToString("N") + "@example.test";
    private static string Password() => "Aa!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + "z9";
    private sealed class Mailbox : IPasswordResetDelivery
    {
        public bool Available => true;
        public bool Fail { get; set; }
        public ConcurrentQueue<(string Email, string Token)> Messages { get; } = new();
        public Task DeliverAsync(string email, string token, DateTimeOffset expiry, CancellationToken ct)
        {
            if (Fail) throw new IOException("Injected delivery failure");
            Messages.Enqueue((email, token));
            return Task.CompletedTask;
        }
    }
    private sealed class Host(Microsoft.AspNetCore.Builder.WebApplication app, HttpClient client, Mailbox mail) : IAsyncDisposable
    {
        public Microsoft.AspNetCore.Builder.WebApplication App => app;
        public HttpClient Client => client;
        public Mailbox Mail => mail;
        public async ValueTask DisposeAsync() { client.Dispose(); await app.StopAsync(); await app.DisposeAsync(); }
    }
    private async Task<Host> Start(bool expired = false)
    {
        await using var db = fixture.CreateDbContext();
        var mail = new Mailbox();
        var app = ApiHost.Build(["--environment", "Development", "--ConnectionStrings:CommerceFlow", db.Database.GetConnectionString()!,
            "--Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Logging:EventLog:LogLevel:Default", "None"], services =>
            {
                services.AddSingleton<IPasswordResetDelivery>(mail);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                if (expired) services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromMilliseconds(1));
            });
        await using (var scope = app.Services.CreateAsyncScope())
            await IdentitySetup.EnsureRolesAsync(scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>());
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        return new(app, new HttpClient { BaseAddress = new Uri(Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses)) }, mail);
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
        var token = (await response.Content.ReadFromJsonAsync<AccessTokenDto>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
    }

    [Fact]
    public async Task Reset_is_private_bound_to_account_single_use_and_revokes_existing_session()
    {
        await using var host = await Start();
        var email = Email(); var password = Password(); var replacement = Password();
        var account = await Register(host.Client, email, password);
        var otherEmail = Email();
        await Register(host.Client, otherEmail, Password());
        await Login(host.Client, email, password);
        var known = await host.Client.PostAsJsonAsync("/api/v1/auth/password/forgot", new ForgotPasswordRequest(email));
        var unknown = await host.Client.PostAsJsonAsync("/api/v1/auth/password/forgot", new ForgotPasswordRequest(Email()));
        Assert.Equal(HttpStatusCode.Accepted, known.StatusCode);
        Assert.Equal(known.StatusCode, unknown.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
        var token = Assert.Single(host.Mail.Messages).Token;
        Assert.DoesNotContain(token, await known.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync("/api/v1/auth/password/reset",
            new ResetPasswordRequest(otherEmail, token, replacement))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync("/api/v1/auth/password/reset",
            new ResetPasswordRequest(email, "invalid-token", replacement))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PostAsJsonAsync("/api/v1/auth/password/reset",
            new ResetPasswordRequest(email, token, replacement))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/v1/accounts/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync("/api/v1/auth/password/reset",
            new ResetPasswordRequest(email, token, Password()))).StatusCode);
        host.Client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(email, password))).StatusCode);
        await Login(host.Client, email, replacement);
        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.ResourceId == account.Id && x.Action == "PasswordReset"));
        var audit = await db.AuditLogs.SingleAsync(x => x.ResourceId == account.Id && x.Action == "PasswordReset");
        Assert.Equal("{}", audit.Details);
    }

    [Fact]
    public async Task Expired_reset_token_cannot_change_password()
    {
        await using var host = await Start(expired: true);
        var email = Email(); var password = Password();
        await Register(host.Client, email, password);
        await host.Client.PostAsJsonAsync("/api/v1/auth/password/forgot", new ForgotPasswordRequest(email));
        var token = Assert.Single(host.Mail.Messages).Token;
        await Task.Delay(25); // Identity's built-in token provider uses the system clock.
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync("/api/v1/auth/password/reset",
            new ResetPasswordRequest(email, token, Password()))).StatusCode);
        await Login(host.Client, email, password);
    }

    [Fact]
    public async Task Reset_can_recover_a_locked_account_but_cannot_reactivate_a_disabled_account()
    {
        await using var host = await Start();
        var email = Email(); var password = Password(); var replacement = Password();
        var account = await Register(host.Client, email, password);
        await using (var scope = host.App.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>();
            var user = (await users.FindByIdAsync(account.Id.ToString()))!;
            Assert.True((await users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(15))).Succeeded);
        }
        await host.Client.PostAsJsonAsync("/api/v1/auth/password/forgot", new ForgotPasswordRequest(email));
        var token = Assert.Single(host.Mail.Messages).Token;
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PostAsJsonAsync("/api/v1/auth/password/reset",
            new ResetPasswordRequest(email, token, replacement))).StatusCode);
        await Login(host.Client, email, replacement);
        await using (var scope = host.App.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>();
            var user = (await users.FindByIdAsync(account.Id.ToString()))!;
            user.IsActive = false;
            Assert.True((await users.UpdateAsync(user)).Succeeded);
        }
        Assert.Equal(HttpStatusCode.Accepted, (await host.Client.PostAsJsonAsync("/api/v1/auth/password/forgot",
            new ForgotPasswordRequest(email))).StatusCode);
        Assert.Single(host.Mail.Messages);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync("/api/v1/auth/password/reset",
            new ResetPasswordRequest(email, token, Password()))).StatusCode);
    }

    [Fact]
    public async Task Development_delivery_failure_does_not_disclose_whether_an_account_exists()
    {
        await using var host = await Start();
        var email = Email();
        await Register(host.Client, email, Password());
        host.Mail.Fail = true;
        Assert.Equal(HttpStatusCode.Accepted, (await host.Client.PostAsJsonAsync("/api/v1/auth/password/forgot",
            new ForgotPasswordRequest(email))).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await host.Client.PostAsJsonAsync("/api/v1/auth/password/forgot",
            new ForgotPasswordRequest(Email()))).StatusCode);
        Assert.Empty(host.Mail.Messages);
    }

    [Fact]
    public async Task Category_and_variant_management_are_authorized_versioned_and_preserve_references()
    {
        await using var host = await Start();
        var email = Email(); var password = Password();
        await Register(host.Client, email, password);
        await Login(host.Client, email, password);
        var id = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.PutAsJsonAsync($"/api/v1/admin/categories/{id}",
            new EditCategoryRequest("Forbidden", Convert.ToBase64String(new byte[8])))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.PostAsJsonAsync($"/api/v1/admin/products/{id}/variants",
            new CreateVariantRequest("Forbidden", "F", 1m, 0, Convert.ToBase64String(new byte[8])))).StatusCode);
        var adminEmail = Email(); var adminPassword = Password();
        await using (var scope = host.App.Services.CreateAsyncScope())
            await IdentitySetup.ProvisionAdministratorAsync(scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>(), adminEmail, adminPassword);
        await Login(host.Client, adminEmail, adminPassword);
        var key = Guid.NewGuid().ToString("N");
        var created = await host.Client.PostAsJsonAsync("/api/v1/admin/categories", new CreateCategoryRequest("Category", "category-" + key));
        var category = (await created.Content.ReadFromJsonAsync<CatalogCategoryDto>())!;
        var managed = (await host.Client.GetFromJsonAsync<ManagedCategoryDto>($"/api/v1/admin/categories/{category.Id}"))!;
        var rename = new EditCategoryRequest("Renamed", managed.Version);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PutAsJsonAsync($"/api/v1/admin/categories/{category.Id}", rename)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PutAsJsonAsync($"/api/v1/admin/categories/{category.Id}", rename)).StatusCode);

        var unusedCreated = await host.Client.PostAsJsonAsync("/api/v1/admin/categories", new CreateCategoryRequest("Unused", "unused-" + key));
        var unused = (await unusedCreated.Content.ReadFromJsonAsync<CatalogCategoryDto>())!;
        var unusedManaged = (await host.Client.GetFromJsonAsync<ManagedCategoryDto>($"/api/v1/admin/categories/{unused.Id}"))!;
        using (var removeUnused = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/admin/categories/{unused.Id}")
            { Content = JsonContent.Create(new VersionRequest(unusedManaged.Version)) })
            Assert.Equal(HttpStatusCode.NoContent, (await host.Client.SendAsync(removeUnused)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync($"/api/v1/admin/categories/{unused.Id}")).StatusCode);

        var productCreated = await host.Client.PostAsJsonAsync("/api/v1/admin/products", new CreateProductRequest(category.Id,
            "Product", "product-" + key, "Description", "SKU-" + key, 10m, 2));
        var product = (await productCreated.Content.ReadFromJsonAsync<ManagedProductDto>())!;
        managed = (await host.Client.GetFromJsonAsync<ManagedCategoryDto>($"/api/v1/admin/categories/{category.Id}"))!;
        using (var deleteUsed = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/admin/categories/{category.Id}")
            { Content = JsonContent.Create(new VersionRequest(managed.Version)) })
            Assert.Equal(HttpStatusCode.Conflict, (await host.Client.SendAsync(deleteUsed)).StatusCode);
        var variantInput = new CreateVariantRequest("Second variant", "SECOND-" + key, 20m, 4, product.Version);
        var variantCreated = await host.Client.PostAsJsonAsync($"/api/v1/admin/products/{product.Id}/variants", variantInput);
        Assert.Equal(HttpStatusCode.Created, variantCreated.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PostAsJsonAsync($"/api/v1/admin/products/{product.Id}/variants", variantInput)).StatusCode);
        product = (await variantCreated.Content.ReadFromJsonAsync<ManagedProductDto>())!;
        var second = product.Variants.Single(x => x.Sku == variantInput.Sku);
        using (var wrongParent = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/admin/products/{Guid.NewGuid()}/variants/{second.Id}")
            { Content = JsonContent.Create(new VersionRequest(second.Version)) })
            Assert.Equal(HttpStatusCode.NotFound, (await host.Client.SendAsync(wrongParent)).StatusCode);
        using (var retire = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/admin/products/{product.Id}/variants/{second.Id}")
            { Content = JsonContent.Create(new VersionRequest(second.Version)) })
            Assert.Equal(HttpStatusCode.NoContent, (await host.Client.SendAsync(retire)).StatusCode);
        var detail = (await host.Client.GetFromJsonAsync<CatalogProductDetailsDto>($"/api/v1/catalog/products/{product.Id}"))!;
        Assert.Single(detail.Variants);
        await using var db = fixture.CreateDbContext();
        var stock = await db.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.VariantId == second.Id);
        Assert.Equal(4, stock.Available);
        Assert.Single(stock.Movements); // Retiring an offer does not erase or alter stock history.
        Assert.True((await db.Variants.SingleAsync(x => x.Id == second.Id)).IsDeleted);
        Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.ResourceId == second.Id && x.Action == "VariantCreated"));
        Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.ResourceId == category.Id && x.Action == "CategoryRenamed"));
    }

    [Fact]
    public async Task Category_version_migration_preserves_existing_rows_and_assigns_non_null_versions()
    {
        var database = "CommerceFlowUpgradeTests_" + Guid.NewGuid().ToString("N");
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\MSSQLLocalDB", InitialCatalog = database,
            IntegratedSecurity = true, Encrypt = true, TrustServerCertificate = true
        };
        var options = new DbContextOptionsBuilder<CommerceFlow.Infrastructure.Persistence.CommerceFlowDbContext>()
            .UseSqlServer(connection.ConnectionString).Options;
        await using var db = new CommerceFlow.Infrastructure.Persistence.CommerceFlowDbContext(options);
        try
        {
            var migrator = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
            await migrator.MigrateAsync("20261125112119_IdentityAndAdministration");
            var id = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO [catalog].[Categories] ([Id], [Name], [Slug]) VALUES ({id}, {"Existing category"}, {"existing-upgrade-category"})");
            await migrator.MigrateAsync();
            var category = await db.Categories.SingleAsync(x => x.Id == id);
            Assert.Equal("Existing category", category.Name);
            Assert.Equal(8, db.Entry(category).Property<byte[]>("RowVersion").CurrentValue!.Length);
        }
        finally
        {
            if (new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(db.Database.GetConnectionString()).InitialCatalog != database ||
                !database.StartsWith("CommerceFlowUpgradeTests_", StringComparison.Ordinal))
                throw new InvalidOperationException("Refusing cleanup outside generated upgrade database.");
            await db.Database.EnsureDeletedAsync();
        }
    }
}



