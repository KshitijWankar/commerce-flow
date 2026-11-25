using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CommerceFlow.API;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;

[Trait("Category", "SqlServer")]
public sealed class Phase4CommerceHttpSqlTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Real_identity_checkout_payment_refund_and_http_ownership_rules()
    {
        await using var db = fixture.CreateDbContext();
        var app = ApiHost.Build(["--environment", "Development",
            "--ConnectionStrings:CommerceFlow", db.Database.GetConnectionString()!,
            "--Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Commerce:EnableExpiryWorker", "false", "--Logging:EventLog:LogLevel:Default", "None"]);
        await using var ownedApp = app;
        app.Urls.Add("http://127.0.0.1:0");
        await using (var scope = app.Services.CreateAsyncScope())
            await IdentitySetup.EnsureRolesAsync(scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>());
        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses)) };
            var id = Guid.NewGuid();
            var routes = new (HttpMethod Method, string Path)[]
            {
                (HttpMethod.Get, "/api/v1/cart"), (HttpMethod.Put, $"/api/v1/cart/items/{id}"),
                (HttpMethod.Delete, $"/api/v1/cart/items/{id}"), (HttpMethod.Delete, "/api/v1/cart"),
                (HttpMethod.Post, "/api/v1/cart/checkout"), (HttpMethod.Get, "/api/v1/orders"),
                (HttpMethod.Get, $"/api/v1/orders/{id}"), (HttpMethod.Post, $"/api/v1/orders/{id}/payment"),
                (HttpMethod.Post, $"/api/v1/orders/{id}/payment/settle"), (HttpMethod.Post, $"/api/v1/orders/{id}/cancel"),
                (HttpMethod.Post, $"/api/v1/orders/{id}/refund"), (HttpMethod.Post, $"/api/v1/admin/orders/{id}/fulfillment")
            };
            foreach (var route in routes)
            {
                using var request = new HttpRequestMessage(route.Method, route.Path)
                { Content = JsonContent.Create(new { }) };
                using var response = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
            var first = await RegisterAndLogin(client);
            var firstToken = client.DefaultRequestHeaders.Authorization!;
            var suffix = Guid.NewGuid().ToString("N");
            var category = new Category(Guid.NewGuid(), "HTTP commerce", "http-" + suffix);
            var product = new Product(Guid.NewGuid(), category.Id, "Demo", "demo-" + suffix, "HTTP scenario");
            var variant = new ProductVariant(Guid.NewGuid(), product.Id, "HTTP-" + suffix, "Demo", 42.50m);
            var stock = new InventoryItem(Guid.NewGuid(), variant.Id, 1, DateTimeOffset.UtcNow);
            db.AddRange(category, product, variant, stock); await db.SaveChangesAsync();
            var cart = (await client.GetFromJsonAsync<CartDto>("/api/v1/cart"))!;
            using var invalid = await client.PutAsJsonAsync($"/api/v1/cart/items/{variant.Id}", new { quantity = 0, version = cart.Version });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            using var update = await client.PutAsJsonAsync($"/api/v1/cart/items/{variant.Id}", new CartItemRequest(1, cart.Version));
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            cart = (await update.Content.ReadFromJsonAsync<CartDto>())!;
            var key = Guid.NewGuid().ToString("N");
            // Forged customer, amount and status fields cannot bind to the command DTO.
            using var checkout = await client.PostAsJsonAsync("/api/v1/cart/checkout", new
            {
                idempotencyKey = key, cartVersion = cart.Version, quote = cart.Quote,
                shipping = new ShippingDto("Demo", "12 Road", null, "Pune", "MH", "411001", "IN"),
                customerId = Guid.NewGuid(), total = 0, status = "Confirmed"
            });
            Assert.Equal(HttpStatusCode.OK, checkout.StatusCode);
            Assert.Contains("no-store", checkout.Headers.CacheControl!.ToString());
            var order = (await checkout.Content.ReadFromJsonAsync<CheckoutDto>())!;
            Assert.Equal(42.50m, order.Total); Assert.Equal("PaymentPending", order.Status);
            Assert.Equal($"/api/v1/orders/{order.OrderId}", checkout.Headers.Location!.ToString());
            using var customerAdmin = await client.PostAsJsonAsync($"/api/v1/admin/orders/{order.OrderId}/fulfillment", new FulfillmentRequest(FulfillmentAction.Process));
            Assert.Equal(HttpStatusCode.Forbidden, customerAdmin.StatusCode);
            await RegisterAndLogin(client);
            Assert.Empty((await client.GetFromJsonAsync<CartDto>("/api/v1/cart"))!.Items);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/orders/{order.OrderId}")).StatusCode);
            foreach (var path in new[] { "payment", "payment/settle", "cancel", "refund" })
            {
                using var response = await client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/{path}",
                    new { idempotencyKey = Guid.NewGuid().ToString("N"), outcome = "Success", reason = "Another owner" });
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
            Assert.Empty((await client.GetFromJsonAsync<OrderPageDto>("/api/v1/orders"))!.Items);
            client.DefaultRequestHeaders.Authorization = firstToken;
            using var pay = await client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/payment",
                new PaymentRequest(Guid.NewGuid().ToString("N"), SimulatedPaymentOutcome.Success));
            Assert.Equal(HttpStatusCode.OK, pay.StatusCode);
            Assert.Equal("Succeeded", (await pay.Content.ReadFromJsonAsync<PaymentDto>())!.State);
            using var refund = await client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/refund",
                new OrderActionRequest(Guid.NewGuid().ToString("N"), "Cancel demo"));
            Assert.Equal(HttpStatusCode.OK, refund.StatusCode);
            Assert.Equal(42.50m, (await refund.Content.ReadFromJsonAsync<OrderActionDto>())!.RefundedAmount);
            var details = (await client.GetFromJsonAsync<OrderDto>($"/api/v1/orders/{order.OrderId}"))!;
            Assert.Equal("Refunded", details.Status); Assert.NotNull(details.Refund);
            Assert.Equal(order.OrderId, Assert.Single((await client.GetFromJsonAsync<OrderPageDto>("/api/v1/orders"))!.Items).Id);
            db.ChangeTracker.Clear();
            Assert.Equal(first.Id, (await db.Orders.SingleAsync(x => x.Id == order.OrderId)).CustomerId);

            // A real administrator receives the fulfillment policy, but financial
            // state validation still rejects trying to process a refunded order.
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<CommerceUser>>();
                Assert.True((await users.AddToRoleAsync((await users.FindByIdAsync(first.Id.ToString()))!, CommerceRoles.Administrator)).Succeeded);
            }
            client.DefaultRequestHeaders.Authorization = null;
            await Login(client, first.Email, first.Password);
            using var admin = await client.PostAsJsonAsync($"/api/v1/admin/orders/{order.OrderId}/fulfillment", new FulfillmentRequest(FulfillmentAction.Process));
            Assert.Equal(HttpStatusCode.Conflict, admin.StatusCode);
        }
        finally { await app.StopAsync(); }
    }

    private sealed record Credentials(Guid Id, string Email, string Password);
    private static async Task<Credentials> RegisterAndLogin(HttpClient client)
    {
        client.DefaultRequestHeaders.Authorization = null;
        var email = Guid.NewGuid().ToString("N") + "@example.test";
        var password = "Aa!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + "z9";
        using var response = await client.PostAsJsonAsync("/api/v1/auth/register", new RegistrationRequest(email, password));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var account = (await response.Content.ReadFromJsonAsync<AccountDto>())!;
        await Login(client, email, password);
        return new(account.Id, email, password);
    }
    private static async Task Login(HttpClient client, string email, string password)
    {
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<AccessTokenDto>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(token.TokenType, token.AccessToken);
    }
}

