using System.Text.Json;

namespace CommerceFlow.Web.Services;
public sealed class FinancialCommandSender(AccountApi api)
{
    public async Task<(bool Completed,int Status,string Message)> SendAsync(string path,object request,
        string? token,Guid orderId,CancellationToken ct)
    {
        try
        {
            using var response=await api.SendAsync(HttpMethod.Post,path,request,token,ct);
            if(response.IsSuccessStatusCode)
            {
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                if(json.RootElement.ValueKind==JsonValueKind.Object && json.RootElement.TryGetProperty("orderId",out var id) &&
                    id.ValueKind==JsonValueKind.String && id.TryGetGuid(out var actual) && actual==orderId)
                    return (true,200,"");
                return Uncertain();
            }
            if(response.StatusCode==System.Net.HttpStatusCode.Conflict)
                return (false,409,"The operation conflicts with current data or another request. Check the current order before retrying this original command.");
            if((int)response.StatusCode>=500 || response.StatusCode==System.Net.HttpStatusCode.RequestTimeout)
                return Uncertain();
            return (false,(int)response.StatusCode,"The operation was not accepted. Check your permissions and validated request.");
        }
        catch(JsonException){return Uncertain();}
        catch(HttpRequestException){return Uncertain();}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return Uncertain();}
    }
    private static (bool,int,string) Uncertain() => (false,503,
        "The response could not be confirmed. The operation may already have committed. Check the current order, or retry the exact original command below.");
}
