using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Worker;
using Microsoft.AspNetCore.Builder;
namespace CommerceFlow.IntegrationTests;

public sealed class Phase9NotificationHttpTests
{
    private static WebApplication Host(string key)=>NotificationHost.Build(["--environment","Development","--Notifications:SigningKey",key,
        "--ConnectionStrings:Notifications","Server=(localdb)\\MSSQLLocalDB;Database=CommerceFlowNotificationsSecurityOnly;Integrated Security=true;Encrypt=true;TrustServerCertificate=true",
        "--Notifications:EnableWorker","false","--Logging:EventLog:LogLevel:Default","None"]);
    [Fact]
    public async Task Reset_scope_cannot_submit_or_read_commerce_notices_and_user_tokens_are_rejected()
    {
        var key=NotificationTestSupport.Key();await using var app=Host(key);app.Urls.Add("http://127.0.0.1:0");await app.StartAsync();
        using var client=new HttpClient(){BaseAddress=NotificationTestSupport.Address(app)};
        var fact=new CommerceNotice(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"OrderStatus","Confirmed",DateTimeOffset.UtcNow);
        using(var anonymous=await client.PostAsJsonAsync("/internal/v1/commerce-notices",fact))Assert.Equal(HttpStatusCode.Unauthorized,anonymous.StatusCode);
        client.DefaultRequestHeaders.Authorization=new("Bearer",NotificationTestSupport.Token(key));
        using(var wrong=await client.PostAsJsonAsync("/internal/v1/commerce-notices",fact))Assert.Equal(HttpStatusCode.Forbidden,wrong.StatusCode);
        using(var wrong=await client.GetAsync("/internal/v1/commerce-notices/"+fact.RecipientId))Assert.Equal(HttpStatusCode.Forbidden,wrong.StatusCode);
        using(var wrong=await client.GetAsync("/internal/v1/commerce-notices/admin/failed"))Assert.Equal(HttpStatusCode.Forbidden,wrong.StatusCode);
        client.DefaultRequestHeaders.Authorization=new("Bearer",NotificationTestSupport.Token(key,audience:"CommerceFlow.ApiClients",scope:CommerceNoticeProtocol.SubmitScope));
        using var invalid=await client.PostAsJsonAsync("/internal/v1/commerce-notices",fact);Assert.Equal(HttpStatusCode.Unauthorized,invalid.StatusCode);
    }
    [Fact]
    public async Task Valid_machine_scope_still_rejects_fake_confirmation_before_database_access()
    {
        var key=NotificationTestSupport.Key();await using var app=Host(key);app.Urls.Add("http://127.0.0.1:0");await app.StartAsync();
        using var client=new HttpClient(){BaseAddress=NotificationTestSupport.Address(app)};
        client.DefaultRequestHeaders.Authorization=new("Bearer",NotificationTestSupport.Token(key,scope:CommerceNoticeProtocol.SubmitScope));
        using var rejected=await client.PostAsJsonAsync("/internal/v1/commerce-notices",new CommerceNotice(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"OrderStatus","Authorizing",DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.BadRequest,rejected.StatusCode);
    }
    [Fact]
    public async Task Web_hub_rejects_foreign_origin_and_internal_hints_require_the_separate_machine_credential()
    {
        var key=NotificationTestSupport.Key();await using var app=CommerceFlow.Web.WebHost.Build(["--environment","Development","--Notifications:CommerceEnabled","true","--Notifications:HintSigningKey",key,"--Logging:EventLog:LogLevel:Default","None"]);
        app.Urls.Add("http://127.0.0.1:0");await app.StartAsync();using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=NotificationTestSupport.Address(app)};
        using(var anonymous=await client.PostAsJsonAsync("/internal/v1/notification-hints",new NotificationHint(Guid.NewGuid(),"customer")))Assert.Equal(HttpStatusCode.Unauthorized,anonymous.StatusCode);
        client.DefaultRequestHeaders.Authorization=new("Bearer",NotificationTestSupport.Token(key));
        using(var wrong=await client.PostAsJsonAsync("/internal/v1/notification-hints",new NotificationHint(Guid.NewGuid(),"customer")))Assert.Equal(HttpStatusCode.Unauthorized,wrong.StatusCode);
        client.DefaultRequestHeaders.Authorization=null;
        using var request=new HttpRequestMessage(HttpMethod.Post,"/hubs/notifications/negotiate?negotiateVersion=1");request.Headers.Add("Origin","https://attacker.example.test");
        using var forbidden=await client.SendAsync(request);Assert.Equal(HttpStatusCode.Forbidden,forbidden.StatusCode);
    }
    [Fact]
    public async Task Correct_hint_scope_can_only_emit_an_empty_refresh_hint_to_a_server_selected_audience()
    {
        var key=NotificationTestSupport.Key();await using var app=CommerceFlow.Web.WebHost.Build(["--environment","Development","--Notifications:CommerceEnabled","true","--Notifications:HintSigningKey",key,"--Logging:EventLog:LogLevel:Default","None"]);
        app.Urls.Add("http://127.0.0.1:0");await app.StartAsync();using var client=new HttpClient(){BaseAddress=NotificationTestSupport.Address(app)};
        client.DefaultRequestHeaders.Authorization=new("Bearer",NotificationTestSupport.Token(key,audience:CommerceNoticeProtocol.HintAudience,scope:CommerceNoticeProtocol.HintScope,subject:"notifications-worker",issuer:"CommerceFlow.NotificationHints"));
        using(var accepted=await client.PostAsJsonAsync("/internal/v1/notification-hints",new NotificationHint(Guid.NewGuid(),"customer")))Assert.Equal(HttpStatusCode.NoContent,accepted.StatusCode);
        using var invalid=await client.PostAsJsonAsync("/internal/v1/notification-hints",new NotificationHint(Guid.NewGuid(),"administrator"));Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
    }
    private sealed class RevokedBackend:HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {Assert.Equal("/api/v1/accounts/me",request.RequestUri!.AbsolutePath);return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));}
    }
    [Fact]
    public async Task Hub_registry_disconnects_an_existing_connection_when_current_account_validation_rejects_it()
    {
        var registry=new CommerceFlow.Web.Notifications.NotificationConnections();var closed=0;var owner=Guid.NewGuid();
        Assert.True(registry.Add("connection",owner,"private-fixture-token",DateTimeOffset.UtcNow.AddMinutes(1),()=>Interlocked.Increment(ref closed)));
        using var client=new HttpClient(new RevokedBackend()){BaseAddress=new Uri("https://isolated.example.test/")};
        var api=new CommerceFlow.Web.Services.AccountApi(new CommerceFlow.Web.Services.CatalogClient(client));
        await registry.RevalidateAsync(api,default);Assert.Equal(1,closed);
        await registry.RevalidateAsync(api,default);Assert.Equal(1,closed);
    }

}
