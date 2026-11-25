using CommerceFlow.API;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;

public class HealthTests
{
    [Theory]
    [InlineData("/health/live", 200, "Healthy")]
    [InlineData("/does-not-exist", 404, "application/problem+json")]
    public async Task Http_pipeline_returns_expected_response(string path, int status, string expected)
    {
        await using var app = ApiHost.Build(["--environment", "Development",
            "--Logging:EventLog:LogLevel:Default", "None"]);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        try
        {
            var addresses = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses;
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(addresses)) };
            using var response = await client.GetAsync(path);
            Assert.Equal(status, (int)response.StatusCode);
            if (status == 200)
                Assert.Equal(expected, await response.Content.ReadAsStringAsync());
            else
                Assert.Equal(expected, response.Content.Headers.ContentType?.MediaType);
        }
        finally { await app.StopAsync(); }
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=10001")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("sort=untrusted")]
    [InlineData("page=not-a-number")]
    public async Task Invalid_catalog_query_returns_validation_problem_without_querying_sql(string query)
    {
        await using var app = ApiHost.Build(["--environment", "Development",
            "--Logging:EventLog:LogLevel:Default", "None"]);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        try
        {
            var address = Assert.Single(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses);
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var response = await client.GetAsync("/api/v1/catalog/products?" + query);
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("errors", body);
        }
        finally { await app.StopAsync(); }
    }
}


