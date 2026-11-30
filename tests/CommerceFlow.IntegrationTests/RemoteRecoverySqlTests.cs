using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using CommerceFlow.API;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Infrastructure.Identity;
using CommerceFlow.Notifications.Application;
using CommerceFlow.Notifications.Infrastructure;
using CommerceFlow.Notifications.Worker;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;
[Trait("Category","SqlServer")]
public sealed class RemoteRecoverySqlTests:IAsyncLifetime
{
    private readonly SqlServerFixture _commerce=new();
    private readonly NotificationSqlFixture _notifications=new();
    private readonly string _root=Path.Combine(Path.GetTempPath(),"CommerceFlowRemoteTests_"+Guid.NewGuid().ToString("N"));
    public async Task InitializeAsync(){Directory.CreateDirectory(_root);await _commerce.InitializeAsync();await _notifications.InitializeAsync();}
    public async Task DisposeAsync()
    {
        try{await _commerce.DisposeAsync();}
        finally
        {
            try{await _notifications.DisposeAsync();}
            finally
            {
                var target=Path.GetFullPath(_root);
                if(!target.StartsWith(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||
                    !Path.GetFileName(target).StartsWith("CommerceFlowRemoteTests_",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe fixture path.");
                if(Directory.Exists(target))Directory.Delete(target,true);
            }
        }
    }
    private WebApplication Worker(string key,X509Certificate2 cert)
    {
        return NotificationHost.Build(["--environment","Development","--Notifications:SigningKey",key,"--Notifications:EnableWorker","false",
            "--ConnectionStrings:Notifications",_notifications.Connection,"--Notifications:OutboxDirectory",Path.Combine(_root,"mail"),"--Logging:EventLog:LogLevel:Default","None"],
            services=>{
                services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(_root,"keys"))).SetApplicationName("RemoteSqlTest");
                services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(o=>o.ConfigureHttpsDefaults(h=>h.ServerCertificate=cert));
            });
    }
    private sealed class LoseAcknowledgement(X509Certificate2 cert):DelegatingHandler(new HttpClientHandler {
        // Pin only this generated fixture certificate, never a product TLS bypass.
        ServerCertificateCustomValidationCallback=(_,actual,_,_)=>actual is not null&&actual.RawData.SequenceEqual(cert.RawData)
    })
    {
        public bool Lost {get;private set;}
        public int Attempts {get;private set;}
        public SubmitDeliveryRequest? Envelope {get;private set;}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.Method==HttpMethod.Post)
            {
                Attempts++;
                Envelope??=await request.Content!.ReadFromJsonAsync<SubmitDeliveryRequest>(ct);
            }
            var response=await base.SendAsync(request,ct);
            if(!Lost&&request.Method==HttpMethod.Post&&response.IsSuccessStatusCode)
            {Lost=true;response.Dispose();throw new HttpRequestException("Fixture discarded committed acknowledgement.");}
            return response;
        }
    }
    [Fact]
    public async Task Remote_recovery_survives_lost_ack_and_worker_host_restart_without_changing_identity_or_commerce_ownership()
    {
        var key=NotificationTestSupport.Key();using var cert=NotificationTestSupport.Certificate();
        await using var worker=Worker(key,cert);worker.Urls.Add("https://127.0.0.1:0");await worker.StartAsync();
        var transport=new LoseAcknowledgement(cert);
        await using var connection=_commerce.CreateDbContext();
        await using var api=ApiHost.Build(["--environment","Development","--ConnectionStrings:CommerceFlow",connection.Database.GetConnectionString()!,
            "--Jwt:SigningKey",NotificationTestSupport.Key(),"--Commerce:EnableExpiryWorker","false","--Notifications:DeliveryProfile","Remote",
            "--Notifications:SigningKey",key,"--Notifications:BaseUrl",NotificationTestSupport.Address(worker).ToString(),"--Logging:EventLog:LogLevel:Default","None"],
            services=>services.AddHttpClient<RemotePasswordResetDelivery>().ConfigurePrimaryHttpMessageHandler(()=>transport));
        api.Urls.Add("http://127.0.0.1:0");
        await using(var scope=api.Services.CreateAsyncScope())
            await IdentitySetup.EnsureRolesAsync(scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.RoleManager<Microsoft.AspNetCore.Identity.IdentityRole<Guid>>>());
        await api.StartAsync();
        try
        {
            using var client=new HttpClient {BaseAddress=NotificationTestSupport.Address(api)};
            var email="remote-"+Guid.NewGuid().ToString("N")+"@example.test";var password="RemoteOnly!"+Guid.NewGuid().ToString("N")+"a9";
            using(var registered=await client.PostAsJsonAsync("api/v1/auth/register",new RegistrationRequest(email,password)))Assert.Equal(HttpStatusCode.Created,registered.StatusCode);
            using var login=await client.PostAsJsonAsync("api/v1/auth/login",new LoginRequest(email,password));
            var old=(await login.Content.ReadFromJsonAsync<AccessTokenDto>())!;
            using var submitted=await client.PostAsJsonAsync("api/v1/auth/password/forgot",new ForgotPasswordRequest(email));
            Assert.Equal(HttpStatusCode.Accepted,submitted.StatusCode);Assert.True(transport.Lost);
            Assert.Equal(2,transport.Attempts);
            await using(var db=_notifications.CreateDbContext())
            {
                Assert.Single(await db.Jobs.ToListAsync());
                Assert.Equal(1,await db.Audits.CountAsync(x=>x.Event=="Accepted"));
                Assert.DoesNotContain(email,(await db.Jobs.SingleAsync()).ProtectedPayload!);
            }
            await worker.StopAsync();await using var restarted=Worker(key,cert);
            // Start a new independent HTTPS host, not just a fresh service provider.
            // Explicit dispatch controls the recovery boundary without sleeps.
            restarted.Urls.Add("https://127.0.0.1:0");await restarted.StartAsync();
            try
            {
                using var replayHandler=new HttpClientHandler {
                    ServerCertificateCustomValidationCallback=(_,actual,_,_)=>actual is not null&&actual.RawData.SequenceEqual(cert.RawData)
                };
                using var replay=new HttpClient(replayHandler){BaseAddress=NotificationTestSupport.Address(restarted)};
                replay.DefaultRequestHeaders.Authorization=new("Bearer",NotificationTestSupport.Token(key));
                using var accepted=await replay.PostAsJsonAsync("internal/v1/deliveries",Assert.IsType<SubmitDeliveryRequest>(transport.Envelope));
                Assert.Equal(HttpStatusCode.Accepted,accepted.StatusCode);
                await using var scope=restarted.Services.CreateAsyncScope();
                var deliveries=scope.ServiceProvider.GetRequiredService<IDeliveries>();
                Assert.Equal(1,await deliveries.DispatchAsync(1));
                Assert.Equal(0,await deliveries.DispatchAsync(1));
                await using var db=_notifications.CreateDbContext();
                var job=Assert.Single(await db.Jobs.ToListAsync());
                Assert.Equal(CommerceFlow.Notifications.Domain.DeliveryState.Delivered,job.State);
                Assert.Equal(1,job.Attempts);
                Assert.Null(job.ProtectedPayload);
                Assert.Equal(1,await db.Audits.CountAsync(x=>x.Event=="Accepted"));
                Assert.Equal(1,await db.Audits.CountAsync(x=>x.Event=="Delivered"));
            }
            finally{await restarted.StopAsync();}
            var file=Assert.Single(Directory.GetFiles(Path.Combine(_root,"mail"),"*.json"));
            var mail=System.Text.Json.JsonSerializer.Deserialize<DeliveryMail>(await File.ReadAllTextAsync(file))!;
            Assert.Equal(email,mail.Email);
            using(var reset=await client.PostAsJsonAsync("api/v1/auth/password/reset",new ResetPasswordRequest(email,mail.Token,"ChangedOnly!"+Guid.NewGuid().ToString("N")+"a9")))
                Assert.Equal(HttpStatusCode.NoContent,reset.StatusCode);
            client.DefaultRequestHeaders.Authorization=new("Bearer",old.AccessToken);
            Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("api/v1/accounts/me")).StatusCode);
            await using(var db=_commerce.CreateDbContext())
            {Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.Payments.ToListAsync());Assert.Empty(await db.InventoryItems.ToListAsync());Assert.Equal(1,await db.AuditLogs.CountAsync(x=>x.Action=="PasswordReset"));}
            // Outage still yields generic acceptance for known and unknown emails.
            using var known=await client.PostAsJsonAsync("api/v1/auth/password/forgot",new ForgotPasswordRequest(email));
            using var unknown=await client.PostAsJsonAsync("api/v1/auth/password/forgot",new ForgotPasswordRequest("missing@example.test"));
            Assert.Equal(HttpStatusCode.Accepted,known.StatusCode);Assert.Equal(known.StatusCode,unknown.StatusCode);
            Assert.Equal(await known.Content.ReadAsStringAsync(),await unknown.Content.ReadAsStringAsync());
        }
        finally{await api.StopAsync();await worker.StopAsync();}
    }
}

