using System.Net;
using System.Net.Http.Json;
using CommerceFlow.API;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Identity;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;

public class PasswordRecoveryHttpTests
{
    private sealed class Recovery(bool available) : IPasswordRecovery
    {
        public bool Available => available;
        public Task RequestAsync(string email, CancellationToken ct)
        {
            if (!available) throw new InvalidOperationException("Disabled delivery must be checked before account lookup.");
            return Task.CompletedTask;
        }
        public Task<bool> ResetAsync(ResetPasswordRequest request, string correlation, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task Unconfigured_delivery_returns_same_status_for_all_addresses()
    {
        await using var app = ApiHost.Build(["--environment", "Development", "--Logging:EventLog:LogLevel:Default", "None"],
            services => services.AddSingleton<IPasswordRecovery>(new Recovery(false)));
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses)) };
            foreach (var email in new[] { "one@example.test", "two@example.test" })
                Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/v1/auth/password/forgot",
                    new ForgotPasswordRequest(email))).StatusCode);
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public async Task Anonymous_reset_requests_are_rate_limited()
    {
        await using var app = ApiHost.Build(["--environment", "Development", "--Logging:EventLog:LogLevel:Default", "None"],
            services => services.AddSingleton<IPasswordRecovery>(new Recovery(true)));
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses)) };
            for (var index = 0; index < 20; index++)
                Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/v1/auth/password/forgot",
                    new ForgotPasswordRequest("someone@example.test"))).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/v1/auth/password/forgot",
                new ForgotPasswordRequest("someone@example.test"))).StatusCode);
        }
        finally { await app.StopAsync(); }
    }
}

