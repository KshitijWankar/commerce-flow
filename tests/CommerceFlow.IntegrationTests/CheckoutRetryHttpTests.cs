using System.Net;
using System.Net.Http.Json;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;
public sealed class CheckoutRetryHttpTests
{
    private sealed class Backend(string fault) : HttpMessageHandler
    {
        public List<string> Checkouts { get; }=[];
        public Guid OrderId { get; }=Guid.NewGuid();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var path=request.RequestUri!.AbsolutePath;
            if(path=="/api/v1/auth/register") return new(HttpStatusCode.Created);
            if(path=="/api/v1/auth/login") return new(HttpStatusCode.OK) { Content=JsonContent.Create(new AccessTokenDto("test-only-token",DateTimeOffset.UtcNow.AddMinutes(5))) };
            Assert.Equal("test-only-token",request.Headers.Authorization?.Parameter);
            if(path=="/api/v1/accounts/me") return new(HttpStatusCode.OK) { Content=JsonContent.Create(new AccountDto(Guid.Parse("b0000000-0000-0000-0000-000000000001"),"checkout@example.test",[CommerceRoles.Customer])) };
            if(path=="/api/v1/cart") return new(HttpStatusCode.OK) { Content=JsonContent.Create(new CartDto(Guid.NewGuid(),"AAAAAAAAAAA=",new string('A',64),DateTimeOffset.UtcNow.AddDays(30),
                [new(Guid.NewGuid(),"TEST-SKU","Fixture product",1,42.50m,5,true)],42.50m)) };
            Assert.Equal("/api/v1/cart/checkout",path);
            Checkouts.Add(await request.Content!.ReadAsStringAsync(ct));
            if(Checkouts.Count==1)
            {
                if(fault=="timeout") throw new TaskCanceledException("Injected ambiguous timeout");
                if(fault=="conflict") return new(HttpStatusCode.Conflict);
                return new(HttpStatusCode.OK) { Content=new StringContent("{invalid",System.Text.Encoding.UTF8,"application/json") };
            }
            return new(HttpStatusCode.OK) { Content=JsonContent.Create(new CheckoutDto(OrderId,"CF-TEST","PaymentPending",42.50m,DateTimeOffset.UtcNow.AddMinutes(10))) };
        }
    }
    [Theory]
    [InlineData("timeout")]
    [InlineData("malformed")]
    [InlineData("conflict")]
    public async Task Checkout_failure_keeps_original_command_for_retry_without_accepting_client_prices(string fault)
    {
        var backend=new Backend(fault);
        await using var web=CommerceFlow.Web.WebHost.Build(["--environment","Development","--Logging:EventLog:LogLevel:Default","None"],
            services=> { services.AddDataProtection().UseEphemeralDataProtectionProvider(); services.AddHttpClient<CatalogClient>().ConfigurePrimaryHttpMessageHandler(()=>backend); });
        web.Urls.Add("http://127.0.0.1:0"); await web.StartAsync();
        try
        {
            using var customer=new CommerceBrowser(new Uri(Assert.Single(web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses)));
            await customer.RegisterAndLogin(); var form=await customer.Page("/Store/Checkout");
            Dictionary<string,string> Fields(string html)=>new() {
                ["IdempotencyKey"]=CommerceBrowser.Field(html,"IdempotencyKey"),
                ["CartVersion"]=CommerceBrowser.Field(html,"CartVersion"),["Quote"]=CommerceBrowser.Field(html,"Quote"),
                ["Shipping.Recipient"]="Demo",["Shipping.Line1"]="12 Road",["Shipping.City"]="Pune",
                ["Shipping.Region"]="MH",["Shipping.PostalCode"]="411001",["Shipping.CountryCode"]="IN",["Total"]="0" };
            string retry;
            using(var failure=await customer.Submit(form,"/Store/Checkout",Fields(form)))
            { Assert.Equal(HttpStatusCode.OK,failure.StatusCode); retry=await failure.Content.ReadAsStringAsync(); }
            Assert.Equal(CommerceBrowser.Field(form,"IdempotencyKey"),CommerceBrowser.Field(retry,"IdempotencyKey"));
            Assert.Equal(CommerceBrowser.Field(form,"CartVersion"),CommerceBrowser.Field(retry,"CartVersion"));
            Assert.Equal(CommerceBrowser.Field(form,"Quote"),CommerceBrowser.Field(retry,"Quote"));
            using(var recovered=await customer.Submit(retry,"/Store/Checkout",Fields(retry)))
            {
                Assert.Equal(HttpStatusCode.Redirect,recovered.StatusCode);
                Assert.Contains(backend.OrderId.ToString(),recovered.Headers.Location!.ToString());
            }
            Assert.Equal(2,backend.Checkouts.Count); Assert.Equal(backend.Checkouts[0],backend.Checkouts[1]);
            Assert.DoesNotContain("\"Total\"",backend.Checkouts[0],StringComparison.OrdinalIgnoreCase);
        }
        finally { await web.StopAsync(); }
    }
}

