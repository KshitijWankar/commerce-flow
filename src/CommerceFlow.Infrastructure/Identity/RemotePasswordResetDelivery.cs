using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Diagnostics;
using System.Text.Json;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Notifications.V1;
namespace CommerceFlow.Infrastructure.Identity;

public sealed class RemotePasswordResetDelivery(HttpClient client,IDeliveryAccessToken tokens):IPasswordResetDelivery
{
    // Configuration, not per-account/transient service health. Never enumerate accounts.
    public bool Available=>true;
    public async Task DeliverAsync(string email,string token,DateTimeOffset expiresAtUtc,CancellationToken ct)
    {
        var envelope=new SubmitDeliveryRequest(Guid.NewGuid(),"password-reset",email,token,expiresAtUtc,
            Activity.Current?.TraceId.ToHexString()??Guid.NewGuid().ToString("N"));
        // Both attempts keep the same ID, content and original expiry. No retry loop
        // surrounds a password change or any commerce transaction.
        for(var attempt=0;attempt<2;attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var request=new HttpRequestMessage(HttpMethod.Post,"internal/v1/deliveries") {Content=JsonContent.Create(envelope)};
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",tokens.Create());
                using var response=await client.SendAsync(request,ct);
                if(response.IsSuccessStatusCode)
                {
                    var accepted=await response.Content.ReadFromJsonAsync<DeliveryAcceptedDto>(ct);
                    if(accepted?.Id==envelope.DeliveryId&&accepted.State=="Accepted")return;
                }
                else if((int)response.StatusCode<500 && response.StatusCode is not (HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests))
                    break;
            }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
            catch(Exception error) when(error is HttpRequestException or JsonException){}
        }
        // Existing PasswordRecovery intentionally catches IO delivery failures and
        // returns its generic response without logging address/token/exception.
        throw new IOException("Notification delivery could not be confirmed.");
    }
}

