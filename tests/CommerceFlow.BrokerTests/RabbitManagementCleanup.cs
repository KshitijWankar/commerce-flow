using System.Net;
namespace CommerceFlow.BrokerTests;

internal static class RabbitManagementCleanup
{
    // DELETE of our exact prevalidated fixture identity is idempotent. A broker
    // restart may close an old pooled connection even after readiness returns.
    public static async Task DeleteAsync(HttpClient client,string path,CancellationToken ct)
    {
        while(true)
        {
            try
            {
                using var response=await client.DeleteAsync(path,ct);
                if(response.IsSuccessStatusCode||response.StatusCode==HttpStatusCode.NotFound)return;
                if(response.StatusCode is not (HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout))
                    response.EnsureSuccessStatusCode();
            }
            catch(HttpRequestException error) when(error.StatusCode is null){}
            ct.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromMilliseconds(100),ct);
        }
    }
}
