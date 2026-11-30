using System.Net;
using System.Net.Http.Json;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
namespace CommerceFlow.IntegrationTests;

public sealed class DistributedBrowserHttpTests
{
    private sealed class Backend : HttpMessageHandler
    {
        public Guid Owner { get; } = Guid.NewGuid(); public Guid Order { get; } = Guid.NewGuid(); public Guid Variant { get; } = Guid.NewGuid();
        public List<string> Bodies { get; } = []; public bool LoseFirst { get; set; }
        public string Role { get; set; } = "Customer";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/auth/login", StringComparison.Ordinal)) return new(HttpStatusCode.OK) { Content = JsonContent.Create(new AccessTokenDto("private-fixture-bearer", DateTimeOffset.UtcNow.AddMinutes(5))) };
            if (path.EndsWith("/accounts/me", StringComparison.Ordinal)) return new(HttpStatusCode.OK) { Content = JsonContent.Create(new AccountDto(Owner, "customer@example.test", [Role])) };
            if (request.Method == HttpMethod.Get)
            {
                if (path.EndsWith("/cart", StringComparison.Ordinal)) return new(HttpStatusCode.OK) { Content = JsonContent.Create(new CartDto(Guid.NewGuid(), Convert.ToBase64String(new byte[8]), new string('A', 64), DateTimeOffset.UtcNow.AddDays(1), [new(Variant, "SKU-1", "Real form fixture", 1, 25, 1, true)], 25)) };
                if (path.EndsWith("/orders", StringComparison.Ordinal)) return new(HttpStatusCode.OK) { Content = JsonContent.Create(Array.Empty<DistributedOrderDto>()) };
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new DistributedOrderDto(Order, "CF-FORM", "Pending", "Reserving", 25, DateTimeOffset.UtcNow.AddMinutes(10), false, false, true, false, [], null)) };
            }
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            if (LoseFirst && Bodies.Count == 1) throw new HttpRequestException("Discarded committed response fixture");
            return new(HttpStatusCode.Accepted) { Content = JsonContent.Create(new OperationAcceptedDto(Order, Order, "Accepted", $"/api/v2/commerce/orders/{Order}")) };
        }
    }
    private static async Task<WebApplication> Host(Backend backend)
    {
        var app = CommerceFlow.Web.WebHost.Build(["--environment", "Development", "--Commerce:ProcessingProfile", "Distributed", "--Logging:EventLog:LogLevel:Default", "None"],
            s => { s.AddDataProtection().UseEphemeralDataProtectionProvider(); s.AddHttpClient<CatalogClient>().ConfigurePrimaryHttpMessageHandler(() => backend); });
        app.Urls.Add("http://127.0.0.1:0"); await app.StartAsync(); return app;
    }
    private static async Task Login(CommerceBrowser browser)
    {
        using var login = await browser.Submit(await browser.Page("/Account/Login"), "/Account/Login", new() { ["Email"] = "customer@example.test", ["Password"] = "FormFixture!12345" });
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
    }
    [Fact]
    public async Task Lost_checkout_response_retains_exact_protected_body_and_tampered_recovery_cannot_mutate_the_backend()
    {
        var backend = new Backend { LoseFirst = true }; await using var app = await Host(backend); using var browser = new CommerceBrowser(NotificationTestSupport.Address(app));
        try
        {
            await Login(browser); var page = await browser.Page("/DistributedStore/Checkout");
            using var submitted = await browser.Submit(page, "/DistributedStore/Checkout", new()
            {
                ["IdempotencyKey"] = "fixed-checkout-recovery-key",
                ["CartVersion"] = CommerceBrowser.Field(page, "CartVersion"),
                ["Quote"] = CommerceBrowser.Field(page, "Quote"),
                ["Recipient"] = "Private shipping recipient",
                ["Line1"] = "42 Private address",
                ["City"] = "Pune",
                ["Region"] = "MH",
                ["PostalCode"] = "411001",
                ["CountryCode"] = "IN"
            });
            Assert.Equal(HttpStatusCode.OK, submitted.StatusCode); var recovery = await submitted.Content.ReadAsStringAsync();
            Assert.DoesNotContain("private-fixture-bearer", recovery); Assert.DoesNotContain("42 Private address", recovery);
            var command = CommerceBrowser.Field(recovery, "Command");
            using (var noCsrf = await browser.PostWithoutToken("/DistributedStore/Replay", new() { ["command"] = command })) Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
            using (var rejected = await browser.Submit(recovery, "/DistributedStore/Replay", new() { ["command"] = command + "invalid" })) Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Single(backend.Bodies);
            using (var replayed = await browser.Submit(recovery, "/DistributedStore/Replay", new() { ["command"] = command }))
            { Assert.Equal(HttpStatusCode.Redirect, replayed.StatusCode); Assert.Contains(backend.Order.ToString(), replayed.Headers.Location!.ToString()); }
            Assert.Equal(2, backend.Bodies.Count); Assert.Equal(backend.Bodies[0], backend.Bodies[1]);
        }
        finally { await app.StopAsync(); }
    }
    [Fact]
    public async Task Pending_order_renders_pending_state_not_success_and_ordinary_customer_cannot_open_administration()
    {
        var backend = new Backend(); await using var app = await Host(backend); using var browser = new CommerceBrowser(NotificationTestSupport.Address(app));
        try
        {
            await Login(browser); var html = await browser.Page("/DistributedStore/Order/" + backend.Order);
            Assert.Contains("Reserving", html); Assert.Contains("data-distributed-status", html); Assert.DoesNotContain("Run simulation", html);
            using var denied = await browser.Get("/DistributedAdmin"); Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode); Assert.Contains("Denied", denied.Headers.Location!.ToString());
            Assert.Empty(backend.Bodies);
        }
        finally { await app.StopAsync(); }
    }
    [Fact]
    public async Task Unauthenticated_distributed_browser_actions_require_login()
    {
        var backend = new Backend(); await using var app = await Host(backend);
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = NotificationTestSupport.Address(app) };
            using var denied = await client.GetAsync("/DistributedStore/Cart"); Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
            using var post = await client.PostAsync("/DistributedStore/Replay", new FormUrlEncodedContent(new Dictionary<string, string> { { "command", "untrusted" } }));
            Assert.Equal(HttpStatusCode.Redirect, post.StatusCode); Assert.Empty(backend.Bodies);
        }
        finally { await app.StopAsync(); }
    }
}
