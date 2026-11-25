using Microsoft.AspNetCore.Builder;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using CommerceFlow.API;
using CommerceFlow.API.Security;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Identity;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CommerceFlow.IntegrationTests;

// These tests exercise the real JwtBearer middleware on Kestrel, with only the
// account/session persistence port replaced. SQL Identity tests cover that port.
public class AuthenticationHttpTests
{
    private sealed class Accounts(AccountDto account) : IAccounts
    {
        public Task<bool> ValidateSessionAsync(Guid id, string stamp, IReadOnlyList<string> roles) =>
            Task.FromResult(id == account.Id && stamp == "stamp" && roles.Order().SequenceEqual(account.Roles.Order()));
        public Task<AccountDto?> FindAsync(Guid id) => Task.FromResult<AccountDto?>(id == account.Id ? account : null);
        public Task<RegistrationResult> RegisterAsync(RegistrationRequest request, string correlation) => throw new NotSupportedException();
        public Task<AuthenticatedAccount?> AuthenticateAsync(LoginRequest request) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> ChangePasswordAsync(Guid id, ChangePasswordRequest request, string correlation) => throw new NotSupportedException();
    }

    private static string Token(JwtAccessTokens issuer, AccountDto account, string variant)
    {
        var now = DateTime.UtcNow;
        var claims = new List<Claim> { new("sub", account.Id.ToString()), new("stamp", "stamp") };
        claims.AddRange(account.Roles.Select(role => new Claim("role", role)));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = variant == "issuer" ? "wrong" : issuer.Issuer,
            Audience = variant == "audience" ? "wrong" : issuer.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now.AddHours(-2), NotBefore = now.AddHours(-2),
            Expires = variant == "expired" ? now.AddHours(-1) : now.AddMinutes(15),
            SigningCredentials = variant == "unsigned" ? null : new SigningCredentials(
                variant == "signature" ? new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)) : issuer.Key!,
                SecurityAlgorithms.HmacSha256)
        });
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("expired")]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("signature")]
    [InlineData("unsigned")]
    public async Task Invalid_credentials_cannot_access_protected_endpoint(string variant)
    {
        var account = new AccountDto(Guid.NewGuid(), "test@example.test", [CommerceRoles.Customer]);
        await using var app = ApiHost.Build(["--environment", "Development", "--Jwt:SigningKey",
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), "--Logging:EventLog:LogLevel:Default", "None"],
            services => services.AddSingleton<IAccounts>(new Accounts(account)));
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(
                app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses)) };
            if (variant != "missing")
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                    Token(app.Services.GetRequiredService<JwtAccessTokens>(), account, variant));
            using var response = await client.GetAsync("/api/v1/accounts/me");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        finally { await app.StopAsync(); }
    }

    [Theory]
    [InlineData(CommerceRoles.Customer, 403)]
    [InlineData(CommerceRoles.Administrator, 204)]
    public async Task Valid_signed_roles_drive_policy_and_ownership(string role, int expectedStatus)
    {
        var account = new AccountDto(Guid.NewGuid(), "test@example.test", [role]);
        await using var app = ApiHost.Build(["--environment", "Development", "--Jwt:SigningKey",
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), "--Logging:EventLog:LogLevel:Default", "None"],
            services => services.AddSingleton<IAccounts>(new Accounts(account)));
        app.MapGet("/test-policy", () => Microsoft.AspNetCore.Http.Results.NoContent())
            .RequireAuthorization(ManagementPolicies.Inventory);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(
                app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses)) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                Token(app.Services.GetRequiredService<JwtAccessTokens>(), account, "valid"));
            Assert.Equal(expectedStatus, (int)(await client.GetAsync("/test-policy")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/accounts/{account.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/accounts/{Guid.NewGuid()}")).StatusCode);
            if (role == CommerceRoles.Customer)
                Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/admin/inventory/{Guid.NewGuid()}")).StatusCode);
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public async Task Every_management_route_rejects_unauthenticated_requests_before_validation()
    {
        await using var app = ApiHost.Build(["--environment", "Development",
            "--Logging:EventLog:LogLevel:Default", "None"]);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(
                app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses)) };
            var id = Guid.NewGuid();
            var routes = new (HttpMethod Method, string Path)[]
            {
                (HttpMethod.Post, "/api/v1/admin/categories"),
                (HttpMethod.Get, $"/api/v1/admin/categories/{id}"),
                (HttpMethod.Put, $"/api/v1/admin/categories/{id}"),
                (HttpMethod.Delete, $"/api/v1/admin/categories/{id}"),
                (HttpMethod.Post, $"/api/v1/admin/products/{id}/variants"),
                (HttpMethod.Delete, $"/api/v1/admin/products/{id}/variants/{id}"),
                (HttpMethod.Post, "/api/v1/admin/products"),
                (HttpMethod.Get, $"/api/v1/admin/products/{id}"),
                (HttpMethod.Put, $"/api/v1/admin/products/{id}"),
                (HttpMethod.Delete, $"/api/v1/admin/products/{id}"),
                (HttpMethod.Put, $"/api/v1/admin/products/{id}/variants/{id}/price"),
                (HttpMethod.Get, $"/api/v1/admin/inventory/{id}"),
                (HttpMethod.Post, $"/api/v1/admin/inventory/{id}/receipts"),
                (HttpMethod.Put, $"/api/v1/admin/inventory/{id}/threshold")
            };
            foreach (var route in routes)
            {
                using var request = new HttpRequestMessage(route.Method, route.Path)
                {
                    Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
                };
                using var response = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
        }
        finally { await app.StopAsync(); }
    }
}





