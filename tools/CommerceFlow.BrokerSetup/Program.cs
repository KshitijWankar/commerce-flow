using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CommerceFlow.Messaging;
using CommerceFlow.Transport.RabbitMQ;

if(args.Contains("--probe-participants"))
{
    // Read-only fixture probe, using the same scoped credentials and TLS
    // validation as the real caller. Never print tokens or configuration secrets.
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(60));
    using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(3)};
    var results=new List<object>();
    foreach(var owner in new[]{"inventory","payments"})
    {
        var address=new Uri(Environment.GetEnvironmentVariable($"Services__{owner}__BaseUrl")??throw new InvalidOperationException("Owned fixture endpoint missing."));
        if(address.Scheme!="https"||!address.IsLoopback||address.UserInfo.Length>0)throw new InvalidOperationException("Probe requires the isolated local HTTPS fixture.");
        var key=Environment.GetEnvironmentVariable($"Services__{owner}__SigningKey")??throw new InvalidOperationException("Owned fixture credential missing.");
        var ready=false;int? lastStatus=null;
        while(!deadline.IsCancellationRequested)
        {
            try
            {
                using var request=new HttpRequestMessage(HttpMethod.Get,new Uri(address,"health/ready"));request.Headers.Authorization=new("Bearer",ServiceSecurity.Token(key,owner,"read"));
                using var response=await http.SendAsync(request,deadline.Token);lastStatus=(int)response.StatusCode;
                if(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)throw new InvalidOperationException("Owned readiness rejected the fixture credential.");
                if(response.StatusCode==HttpStatusCode.OK){ready=true;break;}
                if(response.StatusCode!=HttpStatusCode.ServiceUnavailable)throw new InvalidOperationException($"Unexpected {owner} readiness HTTP {lastStatus}.");
            }
            catch(HttpRequestException){ }
            catch(OperationCanceledException) when(!deadline.IsCancellationRequested){ }
            // Conditional polling respects the unchanged 100/minute service limiter.
            await Task.Delay(TimeSpan.FromSeconds(1),deadline.Token);
        }
        if(!ready)throw new InvalidOperationException($"{owner} SQL/migration/broker readiness not established; last HTTP {lastStatus}.");
        var path=owner=="inventory"?"internal/v1/inventory":"internal/v1/payments/"+Guid.NewGuid();
        using var read=new HttpRequestMessage(HttpMethod.Get,new Uri(address,path));read.Headers.Authorization=new("Bearer",ServiceSecurity.Token(key,owner,"read"));
        using var result=await http.SendAsync(read,deadline.Token);
        var expected=owner=="inventory"?HttpStatusCode.OK:HttpStatusCode.NotFound;
        if(result.StatusCode!=expected)throw new InvalidOperationException($"{owner} protected SQL read returned unexpected HTTP {(int)result.StatusCode}.");
        if(owner=="inventory")
        {
            var stock=await result.Content.ReadFromJsonAsync<CommerceFlow.Contracts.Distributed.V1.StockStatusDto[]>(deadline.Token)??throw new InvalidOperationException("Inventory probe returned no rows.");
            while(true)
            {
                var complete=true;
                foreach(var seed in new[]{(1,20),(2,12),(3,1)})
                {
                    var variant=Guid.Parse($"30000000-0000-0000-0000-{seed.Item1:D12}");var row=stock.SingleOrDefault(x=>x.VariantId==variant);
                    if(row is null){complete=false;continue;}
                    if(row.Available!=seed.Item2||row.Reserved!=0||row.Sold!=0)throw new InvalidOperationException("Unexpected initial authoritative inventory balances.");
                }
                if(complete)break;
                // Conditional polling respects the unchanged 100/minute service limiter.
            await Task.Delay(TimeSpan.FromSeconds(1),deadline.Token);
                using var retry=new HttpRequestMessage(HttpMethod.Get,new Uri(address,path));retry.Headers.Authorization=new("Bearer",ServiceSecurity.Token(key,owner,"read"));
                using var retried=await http.SendAsync(retry,deadline.Token);retried.EnsureSuccessStatusCode();
                stock=await retried.Content.ReadFromJsonAsync<CommerceFlow.Contracts.Distributed.V1.StockStatusDto[]>(deadline.Token)??throw new InvalidOperationException("Inventory rows missing.");
            }
        }
        results.Add(new{Owner=owner,Readiness=200,ProtectedRead=(int)result.StatusCode,SqlAndBrokerReady=true});
    }
    Console.WriteLine(JsonSerializer.Serialize(new{Passed=true,Services=results,CompletedAtUtc=DateTimeOffset.UtcNow}));
    return;
}
var uri=Environment.GetEnvironmentVariable("CF_BROKER_PROVISION_URI")??throw new InvalidOperationException("Configure CF_BROKER_PROVISION_URI through the process environment.");
using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
await RabbitTransport.ProvisionAsync(uri,timeout.Token);
Console.WriteLine("Owned commerce topology provisioned.");
