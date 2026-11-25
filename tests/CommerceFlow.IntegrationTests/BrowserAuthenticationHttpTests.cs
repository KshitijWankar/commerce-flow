using Microsoft.AspNetCore.DataProtection;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;
public sealed class BrowserAuthenticationHttpTests
{
    private sealed class Backend : HttpMessageHandler
    {
        public bool Revoked { get; set; }
        public bool StoreUnavailable { get; set; }
        private readonly Guid _id=Guid.NewGuid();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.RequestUri!.AbsolutePath.EndsWith("/login",StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(new AccessTokenDto("server-only-test-token",DateTimeOffset.UtcNow.AddMinutes(5))) });
            if(Revoked) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            Assert.Equal("server-only-test-token",request.Headers.Authorization?.Parameter);
            if(StoreUnavailable && request.RequestUri.AbsolutePath=="/api/v1/cart") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            if(request.RequestUri.AbsolutePath=="/api/v1/cart") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(new CommerceFlow.Contracts.Commerce.CartDto(Guid.NewGuid(),"AAAAAAAAAAA=",new string('0',64),DateTimeOffset.UtcNow.AddDays(30),[],0)) });
            if(request.RequestUri.AbsolutePath=="/api/v1/orders") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(new CommerceFlow.Contracts.Commerce.OrderPageDto([],1,12,0)) });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(new AccountDto(_id,"browser@example.test",[CommerceRoles.Customer])) });
        }
    }
    [Fact]
    public async Task Browser_login_requires_csrf_keeps_token_server_side_and_rejects_revoked_account()
    {
        var backend=new Backend();
        await using var app=CommerceFlow.Web.WebHost.Build(["--environment","Development","--Logging:EventLog:LogLevel:Default","None"],
            services=> { services.AddDataProtection().UseEphemeralDataProtectionProvider(); services.AddHttpClient<CatalogClient>().ConfigurePrimaryHttpMessageHandler(()=>backend); });
        app.Urls.Add("http://127.0.0.1:0"); await app.StartAsync();
        try
        {
            // HTTP is used only for this isolated test host. Secure cookies are
            // replayed manually to inspect server behavior; browsers use HTTPS.
            using var client=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false })
            { BaseAddress=new Uri(Assert.Single(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses)) };
            using var noCsrf=await client.PostAsync("/Account/Login",new FormUrlEncodedContent(new Dictionary<string,string> { ["Email"]="browser@example.test",["Password"]="TestOnly!12345" }));
            Assert.Equal(HttpStatusCode.BadRequest,noCsrf.StatusCode);
            using var form=await client.GetAsync("/Account/Login?returnUrl=https://evil.example");
            var html=await form.Content.ReadAsStringAsync();
            Assert.True(form.StatusCode==HttpStatusCode.OK,html);
            Assert.DoesNotContain("evil.example",html);
            var token=WebUtility.HtmlDecode(Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            Assert.True(token.Length > 0, html);
            var antiCookie=form.Headers.GetValues("Set-Cookie").Select(x=>x.Split(';')[0]);
            using var request=new HttpRequestMessage(HttpMethod.Post,"/Account/Login")
            { Content=new FormUrlEncodedContent(new Dictionary<string,string> { ["Email"]="browser@example.test",["Password"]="TestOnly!12345",["ReturnUrl"]="https://evil.example",["__RequestVerificationToken"]=token }) };
            request.Headers.Add("Cookie",string.Join("; ",antiCookie));
            using var login=await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Redirect,login.StatusCode);
            Assert.Equal("/Account",login.Headers.Location!.ToString());
            var session=login.Headers.GetValues("Set-Cookie").Single(x=>x.StartsWith("__Host-CommerceFlow=",StringComparison.Ordinal));
            Assert.Contains("secure",session,StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly",session,StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("server-only-test-token",session);
            client.DefaultRequestHeaders.Add("Cookie",session.Split(';')[0]);
            Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("/Account")).StatusCode);
            Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("/Store/Cart")).StatusCode);
            Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("/Store/Orders")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync("/Store/Remove",new FormUrlEncodedContent(new Dictionary<string,string>()))).StatusCode);
            backend.StoreUnavailable=true;
            using(var unavailable=await client.GetAsync("/Store/Cart")) { Assert.Equal(HttpStatusCode.ServiceUnavailable,unavailable.StatusCode); Assert.Contains("complete that request",await unavailable.Content.ReadAsStringAsync()); }
            backend.StoreUnavailable=false;
            backend.Revoked=true;
            Assert.Equal(HttpStatusCode.Redirect,(await client.GetAsync("/Account")).StatusCode);
        }
        finally { await app.StopAsync(); }
    }
}







