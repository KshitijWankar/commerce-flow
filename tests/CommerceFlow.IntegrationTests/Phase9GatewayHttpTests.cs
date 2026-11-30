using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using CommerceFlow.Gateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
namespace CommerceFlow.IntegrationTests;

// Actual YARP/Kestrel/TLS transport tests. The browser suite separately covers
// genuine Identity, SQL commerce and owned services through this gateway.
public sealed class Phase9GatewayHttpTests
{
    private sealed class Fixture:IAsyncDisposable
    {
        public required WebApplication Api {get;init;} public required WebApplication Web {get;init;} public required WebApplication Gateway {get;init;}
        public required string Key {get;init;} public int ApiCalls;public int WebCalls;
        public Uri Address=>new UriBuilder(NotificationTestSupport.Address(Gateway)){Host="localhost"}.Uri;
        public string Token()
        {
            var now=DateTime.UtcNow;
            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor{Issuer="CommerceFlow",Audience="CommerceFlow.ApiClients",
                IssuedAt=now,NotBefore=now,Expires=now.AddMinutes(1),Subject=new ClaimsIdentity([new("sub",Guid.NewGuid().ToString()),new("role","Customer")]),
                SigningCredentials=new(new SymmetricSecurityKey(Convert.FromBase64String(Key)),SecurityAlgorithms.HmacSha256)});
        }
        public async ValueTask DisposeAsync(){await Gateway.DisposeAsync();await Web.DisposeAsync();await Api.DisposeAsync();}
    }
    private static async Task<Fixture> Start()
    {
        WebApplication Host()=>WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName="Development"}).Build();
        var api=Host();api.Urls.Add("https://127.0.0.1:0");var web=Host();web.Urls.Add("https://127.0.0.1:0");
        var key=NotificationTestSupport.Key();Fixture? fixture=null;
        api.MapGet("/api/v1/catalog/probe",(Microsoft.AspNetCore.Http.HttpContext c)=>{fixture!.ApiCalls++;return new{Cookie=c.Request.Headers.ContainsKey("Cookie")};});
        api.MapGet("/api/v1/private",()=>{fixture!.ApiCalls++;return Microsoft.AspNetCore.Http.Results.StatusCode(403);});
        web.MapGet("/",(Microsoft.AspNetCore.Http.HttpContext c)=>{fixture!.WebCalls++;return new{Authorization=c.Request.Headers.ContainsKey("Authorization"),Cookie=c.Request.Headers.ContainsKey("Cookie")};});
        await api.StartAsync();await web.StartAsync();
        var apiAddress=new UriBuilder(NotificationTestSupport.Address(api)){Host="localhost"}.Uri;var webAddress=new UriBuilder(NotificationTestSupport.Address(web)){Host="localhost"}.Uri;
        var gateway=GatewayHost.Build(["--environment","Development","--Gateway:WebBaseUrl",webAddress.ToString(),"--Gateway:ApiBaseUrl",apiAddress.ToString(),"--Jwt:SigningKey",key]);
        gateway.Urls.Add("https://127.0.0.1:0");fixture=new(){Api=api,Web=web,Gateway=gateway,Key=key};await gateway.StartAsync();return fixture;
    }
    [Fact]
    public async Task Proxy_keeps_credentials_with_the_correct_destination_and_preserves_backend_forbidden()
    {
        await using var fixture=await Start();using var client=new HttpClient(){BaseAddress=fixture.Address};
        client.DefaultRequestHeaders.Add("Cookie","fixture-private-cookie");
        using(var catalog=await client.GetAsync("/api/v1/catalog/probe")){Assert.Equal(HttpStatusCode.OK,catalog.StatusCode);Assert.False((await catalog.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("cookie").GetBoolean());}
        client.DefaultRequestHeaders.Authorization=new("Bearer",fixture.Token());
        using(var web=await client.GetAsync("/")){var data=await web.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();Assert.False(data.GetProperty("authorization").GetBoolean());Assert.True(data.GetProperty("cookie").GetBoolean());}
        using var forbidden=await client.GetAsync("/api/v1/private");Assert.Equal(HttpStatusCode.Forbidden,forbidden.StatusCode);
    }
    [Fact]
    public async Task Unauthenticated_private_API_never_reaches_backend_and_internal_routes_are_hidden()
    {
        await using var fixture=await Start();using var client=new HttpClient(){BaseAddress=fixture.Address};
        using(var denied=await client.GetAsync("/api/v1/private"))Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
        foreach(var path in new[]{"/internal/v1/notification-hints","/metrics","/health/ready","/api/v1/admin/system/health"})
        {using var hidden=await client.GetAsync(path);Assert.Equal(HttpStatusCode.NotFound,hidden.StatusCode);}
        Assert.Equal(0,fixture.ApiCalls);Assert.Equal(0,fixture.WebCalls);
    }
    [Fact]
    public async Task Untrusted_forwarding_and_host_headers_are_rejected_before_proxying()
    {
        await using var fixture=await Start();using var client=new HttpClient(){BaseAddress=fixture.Address};
        foreach(var header in new[]{"Forwarded","X-Forwarded-For","X-Forwarded-Host","X-User","X-Roles"})
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,"/");request.Headers.TryAddWithoutValidation(header,"attacker");
            using var denied=await client.SendAsync(request);Assert.Equal(HttpStatusCode.BadRequest,denied.StatusCode);
        }
        // HttpClient uses a custom Host header for TLS SNI/name validation, which
        // would test the localhost certificate rather than the gateway HTTP guard.
        // Complete normal localhost TLS first, then send the hostile HTTP Host.
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var socket=new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync(fixture.Address.Host,fixture.Address.Port,budget.Token);
        using var tls=new System.Net.Security.SslStream(socket.GetStream());
        await tls.AuthenticateAsClientAsync(new System.Net.Security.SslClientAuthenticationOptions{TargetHost=fixture.Address.DnsSafeHost},budget.Token);
        await tls.WriteAsync(System.Text.Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: attacker.example.test\r\nConnection: close\r\n\r\n"),budget.Token);
        using var reader=new StreamReader(tls);
        var status=await reader.ReadLineAsync(budget.Token);Assert.NotNull(status);
        Assert.Equal("HTTP/1.1",status.Split(' ')[0]);Assert.Equal("400",status.Split(' ')[1]);Assert.Equal(0,fixture.WebCalls);
    }
}
