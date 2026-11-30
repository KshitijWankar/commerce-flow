using System.Net;
using System.Net.Http.Json;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Worker;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
namespace CommerceFlow.IntegrationTests;
[Trait("Category","SqlServer")]
public sealed class NotificationContractSqlTests:IAsyncLifetime
{
    private readonly NotificationSqlFixture _db=new();
    public Task InitializeAsync()=>_db.InitializeAsync();
    public Task DisposeAsync()=>_db.DisposeAsync();
    [Fact]
    public async Task Protected_http_contract_replays_acceptance_validates_payload_and_returns_only_safe_status()
    {
        var key=NotificationTestSupport.Key();
        await using var app=NotificationHost.Build(["--environment","Development","--Notifications:SigningKey",key,"--Notifications:EnableWorker","false",
            "--ConnectionStrings:Notifications",_db.Connection,"--Logging:EventLog:LogLevel:Default","None"],s=>s.AddDataProtection().UseEphemeralDataProtectionProvider());
        app.Urls.Add("http://127.0.0.1:0");await app.StartAsync();
        try
        {
            using var client=new HttpClient {BaseAddress=NotificationTestSupport.Address(app)};
            client.DefaultRequestHeaders.Authorization=new("Bearer",NotificationTestSupport.Token(key));
            var request=new SubmitDeliveryRequest(Guid.NewGuid(),"password-reset","private@example.test","opaque-private-token",DateTimeOffset.UtcNow.AddMinutes(10),"contract-test");
            using var one=await client.PostAsJsonAsync("internal/v1/deliveries",request);
            using var two=await client.PostAsJsonAsync("internal/v1/deliveries",request);
            Assert.Equal(HttpStatusCode.Accepted,one.StatusCode);Assert.Equal(one.StatusCode,two.StatusCode);
            Assert.Equal(await one.Content.ReadAsStringAsync(),await two.Content.ReadAsStringAsync());
            using var changed=await client.PostAsJsonAsync("internal/v1/deliveries",request with{Token="changed"});
            Assert.Equal(HttpStatusCode.Conflict,changed.StatusCode);
            using var invalid=await client.PostAsJsonAsync("internal/v1/deliveries",request with{DeliveryId=Guid.NewGuid(),Purpose="unknown"});
            Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
            using var expiry=await client.PostAsJsonAsync("internal/v1/deliveries",request with{DeliveryId=Guid.NewGuid(),ExpiresAtUtc=DateTimeOffset.UtcNow.AddHours(1)});
            Assert.Equal(HttpStatusCode.BadRequest,expiry.StatusCode);
            client.DefaultRequestHeaders.Authorization=new("Bearer",NotificationTestSupport.Token(key,scope:DeliveryProtocol.ReadScope));
            using var status=await client.GetAsync("internal/v1/deliveries/"+request.DeliveryId);
            Assert.Equal(HttpStatusCode.OK,status.StatusCode);
            var text=await status.Content.ReadAsStringAsync();Assert.DoesNotContain(request.Token,text);Assert.DoesNotContain(request.Recipient,text);
            Assert.DoesNotContain("protectedPayload",text);Assert.DoesNotContain("fingerprint",text);
            Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync("internal/v1/deliveries/"+Guid.NewGuid())).StatusCode);
            Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("health/ready")).StatusCode);
            await using var db=_db.CreateDbContext();Assert.Single(await db.Jobs.ToListAsync());Assert.Single(await db.Audits.ToListAsync());
        }
        finally{await app.StopAsync();}
    }
}

