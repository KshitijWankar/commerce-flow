using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CommerceFlow.API;
using CommerceFlow.API.Security;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Identity;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;

// Real JWT middleware/controller binding; persistence is deliberately not exercised.
// The SQL suite covers authenticated use cases with framework Identity stores.
public sealed class Phase4AuthorizationHttpTests
{
    private sealed class Accounts(AccountDto account) : IAccounts
    {
        public Task<bool> ValidateSessionAsync(Guid id, string stamp, IReadOnlyList<string> roles) =>
            Task.FromResult(id == account.Id && stamp == "stamp" && roles.SequenceEqual(account.Roles));
        public Task<AccountDto?> FindAsync(Guid id) => throw new NotSupportedException();
        public Task<RegistrationResult> RegisterAsync(RegistrationRequest request, string correlation) => throw new NotSupportedException();
        public Task<AuthenticatedAccount?> AuthenticateAsync(LoginRequest request) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> ChangePasswordAsync(Guid id, ChangePasswordRequest request, string correlation) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("anonymous")]
    [InlineData(CommerceRoles.Administrator)]
    [InlineData(CommerceRoles.Customer)]
    public async Task Commerce_routes_enforce_policies_before_database_access(string role)
    {
        var account = new AccountDto(Guid.NewGuid(), "policy@example.test", [role]);
        await using var app = ApiHost.Build(["--environment", "Development", "--Commerce:EnableExpiryWorker", "false",
            "--Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Logging:EventLog:LogLevel:Default", "None"], services => services.AddSingleton<IAccounts>(new Accounts(account)));
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses)) };
            if (role != "anonymous")
            {
                var token = app.Services.GetRequiredService<JwtAccessTokens>().Issue(new(account, "stamp"), DateTimeOffset.UtcNow);
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            }
            var id = Guid.NewGuid();
            if (role != CommerceRoles.Customer)
            {
                foreach (var path in new[] { "/api/v1/cart", "/api/v1/orders", $"/api/v1/orders/{id}" })
                    Assert.Equal(role == "anonymous" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden,
                        (await client.GetAsync(path)).StatusCode);
                foreach (var path in new[] { "/api/v1/cart/checkout", $"/api/v1/orders/{id}/payment",
                    $"/api/v1/orders/{id}/payment/settle", $"/api/v1/orders/{id}/cancel", $"/api/v1/orders/{id}/refund" })
                    Assert.Equal(role == "anonymous" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden,
                        (await client.PostAsJsonAsync(path, new { })).StatusCode);
            }
            if (role != CommerceRoles.Administrator)
                Assert.Equal(role == "anonymous" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden,
                    (await client.PostAsJsonAsync($"/api/v1/admin/orders/{id}/fulfillment", new { })).StatusCode);
            if (role == CommerceRoles.Customer)
            {
                Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/cart/checkout", new { })).StatusCode);
                Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/cart/items/{id}", new { quantity = 0, version = "bad" })).StatusCode);
                Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/orders/{id}/payment",
                    new { idempotencyKey = Guid.NewGuid().ToString("N"), outcome = 999 })).StatusCode);
            }
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public async Task Simulator_can_be_disabled_and_does_not_touch_database()
    {
        var account = new AccountDto(Guid.NewGuid(), "simulation@example.test", [CommerceRoles.Customer]);
        await using var app = ApiHost.Build(["--environment", "Development", "--Commerce:EnableExpiryWorker", "false",
            "--Commerce:EnableSimulatedPayments", "false", "--Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Logging:EventLog:LogLevel:Default", "None"], services => services.AddSingleton<IAccounts>(new Accounts(account)));
        app.Urls.Add("http://127.0.0.1:0"); await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses)) };
            var token = app.Services.GetRequiredService<JwtAccessTokens>().Issue(new(account, "stamp"), DateTimeOffset.UtcNow);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            foreach (var route in new[] { "payment", "payment/settle" })
            {
                using var response = await client.PostAsJsonAsync($"/api/v1/orders/{Guid.NewGuid()}/{route}",
                    new PaymentRequest(Guid.NewGuid().ToString("N"), SimulatedPaymentOutcome.Success));
                Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            }
        }
        finally { await app.StopAsync(); }
    }
}

