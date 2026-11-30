using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Application.Administration;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Messaging;
using Microsoft.Extensions.Configuration;
namespace CommerceFlow.Infrastructure.Distributed;
public sealed class OwnedCommerceServices(IHttpClientFactory clients,IConfiguration configuration):IOwnedCommerceServices
{
    public static void ValidateConfiguration(IConfiguration configuration)
    {
        var keys=new List<byte[]>();
        foreach(var owner in new[]{"inventory","payments"})
        {
            var address=new Uri(configuration[$"Services:{owner}:BaseUrl"]??throw new InvalidOperationException("Configure the owned service HTTPS endpoint."),UriKind.Absolute);
            if(address.Scheme!="https"||address.UserInfo.Length>0||address.Query.Length>0||address.Fragment.Length>0)throw new InvalidOperationException("Owned service endpoints require HTTPS without URL credentials, query or fragment.");
            var bytes=Convert.FromBase64String(configuration[$"Services:{owner}:SigningKey"]??throw new InvalidOperationException("Configure separate owned service signing keys."));
            if(bytes.Length<32)throw new InvalidOperationException("Owned service signing keys require at least 32 random bytes.");
            keys.Add(bytes);
        }
        var user=Convert.FromBase64String(configuration["Jwt:SigningKey"]??throw new InvalidOperationException("Configure the user signing key."));
        if(keys[0].SequenceEqual(keys[1])||keys.Any(key=>key.SequenceEqual(user)))throw new InvalidOperationException("User, Inventory and Payments signing keys must be distinct.");
    }
    private async Task<T?> Send<T>(string owner,string path,string scope,object? body,CancellationToken ct)
    {
        if(owner is not ("inventory" or "payments"))throw new ArgumentException("Unknown service owner.");
        try
        {
            var address=new Uri(configuration[$"Services:{owner}:BaseUrl"]??throw new InvalidOperationException(),UriKind.Absolute);
            if(address.Scheme!="https"||address.UserInfo.Length>0||address.Query.Length>0||address.Fragment.Length>0)throw new InvalidOperationException();
            var key=configuration[$"Services:{owner}:SigningKey"]??throw new InvalidOperationException();
            if(key==configuration["Jwt:SigningKey"])throw new InvalidOperationException();
            using var client=clients.CreateClient("owned-commerce");client.BaseAddress=address;client.Timeout=TimeSpan.FromSeconds(3);
            using var request=new HttpRequestMessage(body is null?HttpMethod.Get:HttpMethod.Post,path);
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",ServiceSecurity.Token(key,owner,scope));
            if(body is not null)request.Content=JsonContent.Create(body,body.GetType());
            using var response=await client.SendAsync(request,ct);
            if(response.StatusCode==HttpStatusCode.NotFound)return default;
            if(response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.BadRequest)throw new ResourceConflictException("The authoritative service rejected this version or operation. Reload and review.");
            if(!response.IsSuccessStatusCode)throw new OwnedServiceUnavailableException();
            if(typeof(T)==typeof(bool))return (T)(object)true;
            return await response.Content.ReadFromJsonAsync<T>(ct)??throw new OwnedServiceUnavailableException();
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception error) when(error is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException or FormatException)
        {throw new OwnedServiceUnavailableException();}
    }
    public async Task<IReadOnlyList<StockStatusDto>> StockAsync(CancellationToken ct=default)=>await Send<List<StockStatusDto>>("inventory","internal/v1/inventory","read",null,ct)??[];
    public Task<StockStatusDto?> StockAsync(Guid variant,CancellationToken ct=default)=>Send<StockStatusDto>("inventory",$"internal/v1/inventory/{variant}","read",null,ct);
    public async Task<StockStatusDto> AdjustAsync(Guid variant,StockAdjustmentCommand command,Guid actor,CancellationToken ct=default)=>
        await Send<StockStatusDto>("inventory",$"internal/v1/inventory/{variant}/adjustments","write",new StockAdjustmentRequest(command.OperationId,actor,command.Delta,command.Reason,command.Version,command.LowStockThreshold),ct)??throw new ResourceNotFoundException();
    public async Task<IReadOnlyList<StockMovementDto>> MovementsAsync(Guid variant,CancellationToken ct=default)=>await Send<List<StockMovementDto>>("inventory",$"internal/v1/inventory/{variant}/movements","read",null,ct)??[];
    public Task<ReservationStatusDto?> ReservationAsync(Guid order,CancellationToken ct=default)=>Send<ReservationStatusDto>("inventory",$"internal/v1/inventory/reservations/{order}","read",null,ct);
    public Task<PaymentStatusDto?> PaymentAsync(Guid order,CancellationToken ct=default)=>Send<PaymentStatusDto>("payments",$"internal/v1/payments/{order}","read",null,ct);
    public async Task<IReadOnlyList<QuarantinedMessageDto>> QuarantineAsync(string owner,CancellationToken ct=default)=>await Send<List<QuarantinedMessageDto>>(owner,$"internal/v1/{owner}/messages","read",null,ct)??[];
    public async Task ReplayAsync(string owner,Guid message,Guid actor,string reason,CancellationToken ct=default)=>await Send<bool>(owner,$"internal/v1/{owner}/messages/{message}/replay","replay",new ReplayRequest(actor,reason),ct);
}
