using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;

public sealed class BrowserAccountFormsHttpTests
{
    private sealed class Backend : HttpMessageHandler
    {
        public List<string> Writes { get; } = [];
        public bool Unavailable { get; set; }
        public bool Malformed { get; set; }
        public string Role { get; set; }=CommerceRoles.Customer;
        public bool ReportUnavailable { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var path=request.RequestUri!.AbsolutePath;
            if(request.Method==HttpMethod.Post) Writes.Add(path);
            if(Unavailable) throw new HttpRequestException("Injected transport outage");
            if(Malformed) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent("{invalid",System.Text.Encoding.UTF8,"application/json") });
            if(path=="/api/v1/admin/reports/dashboard") return Task.FromResult(ReportUnavailable ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(new CommerceFlow.Contracts.Administration.DashboardDto(3,2,1,100,25,[],[],DateTimeOffset.UtcNow)) });
            if(path.EndsWith("/login",StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(new AccessTokenDto("test-server-token",DateTimeOffset.UtcNow.AddMinutes(5))) });
            if(path.EndsWith("/me",StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(new AccountDto(Guid.Parse("a0000000-0000-0000-0000-000000000001"),"account@example.test",[Role])) });
            return Task.FromResult(new HttpResponseMessage(path.EndsWith("/register",StringComparison.Ordinal)?HttpStatusCode.Created:
                path.EndsWith("/forgot",StringComparison.Ordinal)?HttpStatusCode.Accepted:HttpStatusCode.NoContent));
        }
    }
    private sealed class Host(WebApplication app,HttpClient client,Backend backend) : IAsyncDisposable
    {
        private readonly Dictionary<string,string> _cookies=[];
        public Backend Backend => backend;
        public HttpClient Client => client;
        private void Capture(HttpResponseMessage response)
        {
            if(response.Headers.TryGetValues("Set-Cookie",out var cookies))
                foreach(var cookie in cookies)
                {
                    var pair=cookie.Split(';')[0].Split('=',2);
                    _cookies[pair[0]]=pair[1];
                }
            client.DefaultRequestHeaders.Remove("Cookie");
            if(_cookies.Count>0) client.DefaultRequestHeaders.Add("Cookie",string.Join("; ",_cookies.Select(x=>x.Key+"="+x.Value)));
        }
        public async Task<HttpResponseMessage> Post(string get,string post,Dictionary<string,string> fields)
        {
            using var page=await client.GetAsync(get); Capture(page);
            Assert.Equal(HttpStatusCode.OK,page.StatusCode);
            var html=await page.Content.ReadAsStringAsync();
            fields["__RequestVerificationToken"]=WebUtility.HtmlDecode(Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            Assert.NotEmpty(fields["__RequestVerificationToken"]);
            var response=await client.PostAsync(post,new FormUrlEncodedContent(fields));
            Capture(response); return response;
        }
        public async Task Login()
        {
            using var response=await Post("/Account/Login","/Account/Login",new() { ["Email"]="account@example.test",["Password"]="ExampleOnly!12345" });
            Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
        }
        public async ValueTask DisposeAsync() { client.Dispose(); await app.StopAsync(); await app.DisposeAsync(); }
    }
    private static async Task<Host> Start()
    {
        var backend=new Backend();
        var app=CommerceFlow.Web.WebHost.Build(["--environment","Development","--Logging:EventLog:LogLevel:Default","None"],
            services=> { services.AddDataProtection().UseEphemeralDataProtectionProvider(); services.AddHttpClient<CatalogClient>().ConfigurePrimaryHttpMessageHandler(()=>backend); });
        app.Urls.Add("http://127.0.0.1:0"); await app.StartAsync();
        return new(app,new HttpClient(new HttpClientHandler { AllowAutoRedirect=false,UseCookies=false }) {
            BaseAddress=new Uri(Assert.Single(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses)) },backend);
    }
    [Fact]
    public async Task Registration_and_recovery_forms_validate_and_call_only_the_expected_backend_commands()
    {
        await using var host=await Start();
        using(var invalid=await host.Post("/Account/Register","/Account/Register",new() { ["Email"]="account@example.test",["Password"]="ExampleOnly!12345",["ConfirmPassword"]="Different!12345" }))
        {
            Assert.Equal(HttpStatusCode.OK,invalid.StatusCode); Assert.Empty(host.Backend.Writes);
        }
        using(var registration=await host.Post("/Account/Register","/Account/Register",new() { ["Email"]="account@example.test",["Password"]="ExampleOnly!12345",["ConfirmPassword"]="ExampleOnly!12345" }))
            Assert.Equal("/Account/Login",registration.Headers.Location!.ToString());
        using(var forgot=await host.Post("/Account/Forgot","/Account/Forgot",new() { ["Email"]="unknown@example.test" }))
            Assert.Contains("If the account is eligible",await forgot.Content.ReadAsStringAsync());
        using(var reset=await host.Post("/Account/Reset","/Account/Reset",new() { ["Email"]="account@example.test",["Token"]="test-recovery-token",["NewPassword"]="NewExample!12345" }))
            Assert.Contains("Password reset completed",await reset.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "/api/v1/auth/register","/api/v1/auth/password/forgot","/api/v1/auth/password/reset" },host.Backend.Writes);
    }
    [Fact]
    public async Task Recovery_rate_limit_stops_forwarding_and_a_new_web_fixture_has_an_independent_budget()
    {
        await using(var shared=await Start())
        {
            for(var attempt=0;attempt<20;attempt++)
            {
                using var accepted=await shared.Post("/Account/Forgot","/Account/Forgot",new(){["Email"]="rate-limit@example.test"});
                Assert.Equal(HttpStatusCode.OK,accepted.StatusCode);
                Assert.Contains("If the account is eligible",await accepted.Content.ReadAsStringAsync());
            }
            using var limited=await shared.Post("/Account/Forgot","/Account/Forgot",new(){["Email"]="rate-limit@example.test"});
            Assert.Equal(HttpStatusCode.TooManyRequests,limited.StatusCode);
            Assert.Equal(20,shared.Backend.Writes.Count);
            Assert.All(shared.Backend.Writes,path=>Assert.Equal("/api/v1/auth/password/forgot",path));
        }
        // Independent browser acceptance groups get independent real hosts, not
        // higher limits, fake client IPs, or a wait for the security window.
        await using var isolated=await Start();
        using var recovered=await isolated.Post("/Account/Forgot","/Account/Forgot",new(){["Email"]="isolated@example.test"});
        Assert.Equal(HttpStatusCode.OK,recovered.StatusCode);
        Assert.Contains("If the account is eligible",await recovered.Content.ReadAsStringAsync());
        Assert.Equal("/api/v1/auth/password/forgot",Assert.Single(isolated.Backend.Writes));
    }
    [Fact]
    public async Task Logout_is_post_only_requires_csrf_and_invalidates_replayed_session_reference()
    {
        await using var host=await Start(); await host.Login();
        var cookie=host.Client.DefaultRequestHeaders.GetValues("Cookie").Single();
        using(var get=await host.Client.GetAsync("/Account/Logout")) Assert.Equal(HttpStatusCode.NotFound,get.StatusCode);
        using(var noToken=await host.Client.PostAsync("/Account/Logout",new FormUrlEncodedContent(new Dictionary<string,string>())))
            Assert.Equal(HttpStatusCode.BadRequest,noToken.StatusCode);
        using(var logout=await host.Post("/Account","/Account/Logout",new())) Assert.Equal(HttpStatusCode.Redirect,logout.StatusCode);
        host.Client.DefaultRequestHeaders.Remove("Cookie"); host.Client.DefaultRequestHeaders.Add("Cookie",cookie);
        Assert.Equal(HttpStatusCode.Redirect,(await host.Client.GetAsync("/Account")).StatusCode);
    }
    [Fact]
    public async Task Password_change_uses_current_session_then_signs_out()
    {
        await using var host=await Start(); await host.Login();
        using var change=await host.Post("/Account","/Account/Password",new() { ["CurrentPassword"]="ExampleOnly!12345",["NewPassword"]="ChangedExample!12345" });
        Assert.Equal("/Account/Login",change.Headers.Location!.ToString());
        Assert.Contains("/api/v1/accounts/me/password",host.Backend.Writes);
        Assert.Equal(HttpStatusCode.Redirect,(await host.Client.GetAsync("/Account")).StatusCode);
    }
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Unavailable_or_malformed_login_response_returns_safe_form_error(bool malformed)
    {
        await using var host=await Start();
        host.Backend.Malformed=malformed; host.Backend.Unavailable=!malformed;
        using var response=await host.Post("/Account/Login","/Account/Login",new() { ["Email"]="account@example.test",["Password"]="ExampleOnly!12345" });
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.Contains("account service",await response.Content.ReadAsStringAsync());
        Assert.False(response.Headers.TryGetValues("Set-Cookie",out var cookies) && cookies.Any(x=>x.StartsWith("__Host-CommerceFlow=",StringComparison.Ordinal)));
    }

    [Theory] [InlineData(CommerceRoles.Customer)] [InlineData(CommerceRoles.Administrator)]
    public async Task Dashboard_respects_browser_roles_and_renders_backend_totals(string role)
    {
        await using var host=await Start(); host.Backend.Role=role; await host.Login();
        using var response=await host.Client.GetAsync("/Admin");
        if(role==CommerceRoles.Customer)
        {
            Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
            Assert.Equal("/Account/Denied",new Uri(host.Client.BaseAddress!,response.Headers.Location!).AbsolutePath);
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            var html=await response.Content.ReadAsStringAsync();
            Assert.Contains("75.00",html); Assert.Contains("Simulated payments",html);
            host.Backend.ReportUnavailable=true;
            using var failure=await host.Client.GetAsync("/Admin");
            Assert.Equal(HttpStatusCode.ServiceUnavailable,failure.StatusCode);
            Assert.Contains("Report unavailable",await failure.Content.ReadAsStringAsync());
        }
    }

}

