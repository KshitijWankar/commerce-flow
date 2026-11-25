using System.Net;
using System.Net.Http.Json;
using CommerceFlow.Contracts.Catalog;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;

public sealed class StorefrontHttpTests
{
    private sealed class Backend(bool unavailable) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (unavailable) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            object result = request.RequestUri!.AbsolutePath.EndsWith("categories", StringComparison.Ordinal)
                ? Array.Empty<CatalogCategoryDto>()
                : new CatalogPageDto([new(Guid.NewGuid(), Guid.NewGuid(), "<script>alert(1)</script>", "safe", 42.50m, "INR", 1)], 1, 24, 49);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(result, result.GetType()) });
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Catalog_renders_escaped_backend_data_or_honest_unavailable_state(bool unavailable)
    {
        await using var app = CommerceFlow.Web.WebHost.Build(["--environment", "Development", "--Logging:EventLog:LogLevel:Default", "None"],
            services => services.AddHttpClient<CatalogClient>().ConfigurePrimaryHttpMessageHandler(() => new Backend(unavailable)));
        app.Urls.Add("http://127.0.0.1:0"); await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses)) };
            using var response = await client.GetAsync("/Catalog?search=desk&sort=price-desc");
            var html = await response.Content.ReadAsStringAsync();
            Assert.Equal(unavailable ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
            if (unavailable) Assert.Contains("temporarily unavailable", html);
            else
            {
                Assert.Contains("&lt;script&gt;", html);
                Assert.DoesNotContain("<script>alert(1)</script>", html);
                Assert.Contains("page=2", html);
                Assert.Contains("search=desk", html);
                Assert.Contains("sort=price-desc", html);
                Assert.Contains("42.50", html);
            }
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public async Task Invalid_catalog_query_is_rejected_without_contacting_backend()
    {
        await using var app = CommerceFlow.Web.WebHost.Build(["--environment", "Development", "--Logging:EventLog:LogLevel:Default", "None"],
            services => services.AddHttpClient<CatalogClient>().ConfigurePrimaryHttpMessageHandler(() => new Backend(true)));
        app.Urls.Add("http://127.0.0.1:0"); await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses)) };
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/Catalog?page=0")).StatusCode);
        }
        finally { await app.StopAsync(); }
    }
}


