using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
namespace CommerceFlow.BrokerTests;

// Pure fixture contract checks, separate from the unchanged real SQL/AMQP cases.
public sealed class BrokerFixtureContractTests
{
    private const string Vhost="cf_phase8_contract";
    private const string Queue="cf.payments";
    private static HttpResponseMessage Response(object body,HttpStatusCode status=HttpStatusCode.OK)=>new(status){Content=JsonContent.Create(body)};
    [Fact]
    public async Task Missing_queue_statistics_is_pending_and_never_reported_as_zero()
    {
        using var pending=Response(new{name=Queue,vhost=Vhost,durable=true,type="quorum",state="running"});
        await Assert.ThrowsAsync<RabbitObservationPendingException>(()=>QueueManagementResponse.ReadReadyAsync(pending,Vhost,Queue));
        using var ready=Response(new{name=Queue,vhost=Vhost,durable=true,type="quorum",state="running",messages_ready=1});
        Assert.Equal(1,await QueueManagementResponse.ReadReadyAsync(ready,Vhost,Queue));
        using var recovering=Response(new{name=Queue,vhost=Vhost,durable=true,type="quorum",state="down",messages_ready=1});
        await Assert.ThrowsAsync<RabbitObservationPendingException>(()=>QueueManagementResponse.ReadReadyAsync(recovering,Vhost,Queue));
    }
    [Fact]
    public async Task Management_authentication_schema_topology_and_count_errors_fail_closed()
    {
        foreach(var status in new[]{HttpStatusCode.Unauthorized,HttpStatusCode.Forbidden})
        {using var response=Response(new{error="not_authorized"},status);await Assert.ThrowsAsync<InvalidOperationException>(()=>QueueManagementResponse.ReadReadyAsync(response,Vhost,Queue));}
        foreach(var body in new object[]{new{error="unexpected_error"},new{name=Queue,vhost="other",durable=true,type="quorum",state="running",messages_ready=1},
            new{name=Queue,vhost=Vhost,durable=false,type="quorum",state="running",messages_ready=1},new{name=Queue,vhost=Vhost,durable=true,type="quorum",state="running",messages_ready=-1}})
        {using var response=Response(body);await Assert.ThrowsAsync<InvalidOperationException>(()=>QueueManagementResponse.ReadReadyAsync(response,Vhost,Queue));}
        using var html=new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("<html>unavailable</html>",System.Text.Encoding.UTF8,"text/html")};
        await Assert.ThrowsAsync<InvalidOperationException>(()=>QueueManagementResponse.ReadReadyAsync(html,Vhost,Queue));
    }
    [Fact]
    public async Task Restart_observations_retry_only_known_pending_states_within_the_existing_deadline()
    {
        foreach(var status in new[]{HttpStatusCode.NotFound,HttpStatusCode.ServiceUnavailable,HttpStatusCode.BadGateway})
        {using var response=Response(new{error="temporarily_unavailable"},status);await Assert.ThrowsAsync<RabbitObservationPendingException>(()=>QueueManagementResponse.ReadReadyAsync(response,Vhost,Queue));}
        var attempts=0;
        await WorkflowHarness.Eventually(_=>{
            if(Interlocked.Increment(ref attempts)==1)throw new RabbitObservationPendingException("Statistics pending.");
            return Task.FromResult(true);
        });
        Assert.Equal(2,attempts);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>WorkflowHarness.Eventually(_=>throw new InvalidOperationException("Authentication must fail immediately.")));
    }
    [Fact]
    public void Original_protected_TLS_material_round_trips_without_reexporting_an_imported_key()
    {
        using var material=FixtureTlsMaterial.Create();var pfx=material.CopyEncryptedPkcs12();
        using var certificate=X509CertificateLoader.LoadPkcs12(pfx,material.Password,X509KeyStorageFlags.EphemeralKeySet);
        try{
            using var imported=X509CertificateLoader.LoadPkcs12(pfx,material.Password,X509KeyStorageFlags.EphemeralKeySet);
            Assert.True(imported.HasPrivateKey);Assert.Equal(certificate.RawData,imported.RawData);
            using var privateKey=imported.GetRSAPrivateKey();using var publicKey=certificate.GetRSAPublicKey();Assert.NotNull(privateKey);Assert.NotNull(publicKey);
            var data=new byte[]{1,2,3};var signature=privateKey.SignData(data,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            Assert.True(publicKey.VerifyData(data,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
        }finally{CryptographicOperations.ZeroMemory(pfx);}
    }
}
