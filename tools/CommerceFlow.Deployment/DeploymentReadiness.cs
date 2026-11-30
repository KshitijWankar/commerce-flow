using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Messaging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CommerceFlow.Deployment;

internal static class DeploymentReadiness
{
    internal static async Task Verify(string profile, Func<string, string> secret)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var endpoints = new List<(string Url, Func<string?> Token)>
        {
            ("https://api:8443/health/live", () => null), ("https://web:8443/health/live", () => null),
            ("https://notifications:8443/health/ready", () => DeliveryToken(secret("notification-key")))
        };
        if (profile == "Distributed")
            foreach (var owner in new[] { "inventory", "payments" })
                endpoints.Add(($"https://{owner}:8443/health/ready", () => ServiceSecurity.Token(secret(owner + "-key"), owner, "read")));
        foreach (var (url, token) in endpoints)
        {
            while (true)
            {
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    if (token() is { } value) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", value);
                    using var response = await http.SendAsync(request, deadline.Token);
                    if (response.IsSuccessStatusCode) break;
                    if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                        throw new InvalidOperationException("Scoped owner readiness rejected its credential.");
                }
                catch (HttpRequestException) { }
                catch (OperationCanceledException) when (!deadline.IsCancellationRequested) { }
                await Task.Delay(500, deadline.Token);
            }
        }
        using var catalog = await http.GetAsync("https://api:8443/api/v1/catalog/products/20000000-0000-0000-0000-000000000001", deadline.Token);
        catalog.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await catalog.Content.ReadAsStringAsync(deadline.Token));
        if (!document.RootElement.GetProperty("variants").EnumerateArray().Any(x => x.GetProperty("id").GetGuid() == Guid.Parse("30000000-0000-0000-0000-000000000001")))
            throw new InvalidOperationException("Seeded semantic catalog readiness has not been established.");
    }
    private static string DeliveryToken(string key)
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = DeliveryProtocol.Issuer, Audience = DeliveryProtocol.Audience,
            IssuedAt = now, NotBefore = now, Expires = now.AddMinutes(1),
            Subject = new ClaimsIdentity([new("sub", DeliveryProtocol.Client), new("scope", DeliveryProtocol.ReadScope)]),
            SigningCredentials = new(new SymmetricSecurityKey(Convert.FromBase64String(key)), SecurityAlgorithms.HmacSha256)
        });
    }
}
