using System.Net;
using System.Net.Http.Json;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Infrastructure.Identity;
namespace CommerceFlow.IntegrationTests;
public sealed class RemoteDeliveryHttpTests
{
    private sealed class Credential:IDeliveryAccessToken {public string Create()=>"test-machine-token";}
    private sealed class Transport(string failure):HttpMessageHandler
    {
        public List<string> Bodies {get;}=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Assert.Equal("test-machine-token",request.Headers.Authorization!.Parameter);
            Assert.Equal("https://localhost:7244/internal/v1/deliveries",request.RequestUri!.ToString());
            var text=await request.Content!.ReadAsStringAsync(ct);Bodies.Add(text);
            var envelope=System.Text.Json.JsonSerializer.Deserialize<SubmitDeliveryRequest>(text,new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
            if(Bodies.Count==1)
            {
                if(failure=="timeout")throw new TaskCanceledException();
                if(failure=="malformed")return new(HttpStatusCode.Accepted){Content=new StringContent("[]",System.Text.Encoding.UTF8,"application/json")};
                if(failure=="denied")return new(HttpStatusCode.Forbidden);
                return new(HttpStatusCode.ServiceUnavailable);
            }
            return new(HttpStatusCode.Accepted){Content=JsonContent.Create(new DeliveryAcceptedDto(envelope.DeliveryId,"Accepted"))};
        }
    }
    [Theory][InlineData("timeout")][InlineData("unavailable")][InlineData("malformed")]
    public async Task Ambiguous_submission_reuses_id_payload_and_expiry_without_exposing_machine_credential(string failure)
    {
        var transport=new Transport(failure);using var client=new HttpClient(transport){BaseAddress=new("https://localhost:7244/")};
        await new RemotePasswordResetDelivery(client,new Credential()).DeliverAsync("private@example.test","private-token",DateTimeOffset.UtcNow.AddMinutes(10),default);
        Assert.Equal(2,transport.Bodies.Count);Assert.Equal(transport.Bodies[0],transport.Bodies[1]);Assert.DoesNotContain("test-machine-token",transport.Bodies[0]);
    }
    [Fact] public async Task Permanent_denial_is_not_retried_and_uses_safe_existing_delivery_failure_contract()
    {
        var transport=new Transport("denied");using var client=new HttpClient(transport){BaseAddress=new("https://localhost:7244/")};
        var error=await Assert.ThrowsAsync<IOException>(()=>new RemotePasswordResetDelivery(client,new Credential()).DeliverAsync("private@example.test","private-token",DateTimeOffset.UtcNow.AddMinutes(10),default));
        Assert.Single(transport.Bodies);Assert.DoesNotContain("private",error.Message);
    }
}

