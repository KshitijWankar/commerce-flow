using System.Net;
using System.Text.Json;
namespace CommerceFlow.BrokerTests;

internal sealed class RabbitObservationPendingException(string message):Exception(message);

// Validates Management observations only. It never infers that an absent
// statistic means zero, publishes work, or substitutes for AMQP acceptance.
internal static class QueueManagementResponse
{
    internal static async Task<int> ReadReadyAsync(HttpResponseMessage response,string vhost,string queue,
        Action<string>? record=null,CancellationToken ct=default)
    {
        var media=response.Content.Headers.ContentType?.MediaType;
        void Record(string condition,string? state=null,IEnumerable<string>? keys=null,int? messagesReady=null)=>record?.Invoke(JsonSerializer.Serialize(new{
            AtUtc=DateTimeOffset.UtcNow,Status=(int)response.StatusCode,ContentType=media,Vhost=vhost,Queue=queue,
            Condition=condition,State=state,MessagesReady=messagesReady,Properties=keys?.Order().ToArray()
        }));
        if(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {Record("authentication_or_permission_failure");throw new InvalidOperationException($"RabbitMQ Management rejected fixture authentication/permission: HTTP {(int)response.StatusCode}.");}
        if(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
        {Record("http_not_ready");throw new RabbitObservationPendingException($"Management not ready: HTTP {(int)response.StatusCode}; queue {queue}; vhost {vhost}.");}
        if(response.StatusCode!=HttpStatusCode.OK||!string.Equals(media,"application/json",StringComparison.OrdinalIgnoreCase))
        {Record("invalid_http_contract");throw new InvalidOperationException($"Unexpected Management response: HTTP {(int)response.StatusCode}; content type {media??"missing"}.");}
        using var stream=await response.Content.ReadAsStreamAsync(ct);
        using var document=await JsonDocument.ParseAsync(stream,cancellationToken:ct);
        var root=document.RootElement;
        if(root.ValueKind!=JsonValueKind.Object){Record("invalid_json_root");throw new InvalidOperationException("Management queue response must be an object.");}
        var properties=root.EnumerateObject().Select(x=>x.Name).ToArray();
        if(root.TryGetProperty("error",out _)||!root.TryGetProperty("name",out var name)||name.ValueKind!=JsonValueKind.String||name.GetString()!=queue
            ||!root.TryGetProperty("vhost",out var host)||host.ValueKind!=JsonValueKind.String||host.GetString()!=vhost)
        {Record("wrong_queue_or_error_schema",keys:properties);throw new InvalidOperationException("Management response does not identify the intended isolated queue/vhost.");}
        if(!root.TryGetProperty("durable",out var durable)||durable.ValueKind!=JsonValueKind.True
            ||!root.TryGetProperty("type",out var type)||type.ValueKind!=JsonValueKind.String||type.GetString()!="quorum")
        {Record("wrong_topology",keys:properties);throw new InvalidOperationException("Expected an existing durable quorum queue.");}
        var state=root.TryGetProperty("state",out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
        if(state!="running"||!root.TryGetProperty("messages_ready",out var ready))
        {Record("queue_or_statistics_pending",state,properties);throw new RabbitObservationPendingException($"Queue/statistics not ready; state {state??"missing"}; queue {queue}; vhost {vhost}.");}
        if(ready.ValueKind!=JsonValueKind.Number||!ready.TryGetInt32(out var count)||count<0)
        {Record("invalid_message_count",state,properties);throw new InvalidOperationException("Management messages_ready must be a nonnegative integer.");}
        Record("ready",state,properties,count);return count;
    }
}
