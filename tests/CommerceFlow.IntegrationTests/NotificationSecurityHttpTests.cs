using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Worker;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
namespace CommerceFlow.IntegrationTests;
public sealed class NotificationSecurityHttpTests
{
    [Theory]
    [InlineData("anonymous",401)]
    [InlineData("audience",401)]
    [InlineData("issuer",401)]
    [InlineData("signature",401)]
    [InlineData("expired",401)]
    [InlineData("scope",403)]
    [InlineData("subject",403)]
    public async Task Service_authorization_rejects_invalid_callers_before_database_access(string variant,int status)
    {
        var key=NotificationTestSupport.Key();
        await using var host=NotificationHost.Build(["--environment","Development","--Notifications:SigningKey",key,
            "--Notifications:EnableWorker","false","--ConnectionStrings:Notifications",@"Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowNotificationsUnavailable;Integrated Security=true;Connect Timeout=1",
            "--Logging:EventLog:LogLevel:Default","None"],s=>s.AddDataProtection().UseEphemeralDataProtectionProvider());
        host.Urls.Add("http://127.0.0.1:0");await host.StartAsync();
        try
        {
            using var client=new HttpClient {BaseAddress=NotificationTestSupport.Address(host)};
            if(variant!="anonymous")client.DefaultRequestHeaders.Authorization=new("Bearer",NotificationTestSupport.Token(
                variant=="signature"?NotificationTestSupport.Key():key,
                audience:variant=="audience"?"CommerceFlow.ApiClients":DeliveryProtocol.Audience,
                scope:variant=="scope"?"other":DeliveryProtocol.SubmitScope,
                subject:variant=="subject"?"customer":DeliveryProtocol.Client,
                issuer:variant=="issuer"?"other":DeliveryProtocol.Issuer,expired:variant=="expired"));
            using var response=await client.PostAsJsonAsync("internal/v1/deliveries",new SubmitDeliveryRequest(Guid.NewGuid(),"password-reset","private@example.test","secret-token",DateTimeOffset.UtcNow.AddMinutes(10),"test"));
            Assert.Equal(status,(int)response.StatusCode);
            Assert.DoesNotContain("secret-token",await response.Content.ReadAsStringAsync());
            using var readiness=await client.GetAsync("health/ready");
            Assert.Equal(variant is "anonymous" or "audience" or "issuer" or "signature" or "expired"?401:403,(int)readiness.StatusCode);
            Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("health/live")).StatusCode);
        }
        finally{await host.StopAsync();}
    }
    [Fact] public void Notification_database_configuration_rejects_commerce_ownership()
    {Assert.Throws<InvalidOperationException>(()=>CommerceFlow.Notifications.Infrastructure.NotificationDatabase.Validate("Server=.;Database=CommerceFlow;Integrated Security=true"));}
}

