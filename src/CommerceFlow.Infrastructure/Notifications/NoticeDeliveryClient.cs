using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CommerceFlow.Contracts.Notifications.V1;
namespace CommerceFlow.Infrastructure.Notifications;

public sealed class NoticeDeliveryClient(HttpClient client, Func<string,string> token)
{
    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, string scope, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token(scope));
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType());
        var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) { var status = response.StatusCode; response.Dispose(); throw new HttpRequestException("Notification request unavailable.", null, status); }
        return response;
    }
    public async Task AcceptAsync(CommerceNotice notice, CancellationToken ct)
    {
        using var response = await Send(HttpMethod.Post, "internal/v1/commerce-notices", CommerceNoticeProtocol.SubmitScope, notice, ct);
        var accepted = await response.Content.ReadFromJsonAsync<DeliveryAcceptedDto>(ct);
        if (response.StatusCode != HttpStatusCode.Accepted || accepted?.Id != notice.Id || accepted.State != "Accepted")
            throw new HttpRequestException("Notification acceptance could not be confirmed.");
    }
    public async Task<CommerceNoticePage> ListAsync(Guid owner, bool admin, int page, CancellationToken ct)
    {
        using var response = await Send(HttpMethod.Get, $"internal/v1/commerce-notices/{owner}?administrator={admin}&page={page}", CommerceNoticeProtocol.ReadScope, null, ct);
        return await response.Content.ReadFromJsonAsync<CommerceNoticePage>(ct) ?? throw new HttpRequestException("Missing notification page.");
    }
    public async Task<IReadOnlyList<CommerceFlow.Contracts.Monitoring.FailedNoticeIntent>> FailedMailAsync(CancellationToken ct)
    {
        using var response=await Send(HttpMethod.Get,"internal/v1/commerce-notices/admin/failed",CommerceNoticeProtocol.ManageScope,null,ct);
        return await response.Content.ReadFromJsonAsync<List<CommerceFlow.Contracts.Monitoring.FailedNoticeIntent>>(ct)??throw new HttpRequestException("Missing notification failure response.");
    }
    public async Task ReplayMailAsync(Guid id,ReplayCommerceNotice request,CancellationToken ct)
    {
        using var response=await Send(HttpMethod.Post,$"internal/v1/commerce-notices/admin/{id}/replay",CommerceNoticeProtocol.ManageScope,request,ct);
    }
    public async Task ReadyAsync(CancellationToken ct)
    {
        using var response=await Send(HttpMethod.Get,"health/ready",DeliveryProtocol.ReadScope,null,ct);
    }
    public async Task ReadAsync(Guid owner, bool admin, Guid id, CancellationToken ct)
    {
        using var response = await Send(HttpMethod.Post, $"internal/v1/commerce-notices/{owner}/{id}/read?administrator={admin}", CommerceNoticeProtocol.ReadScope, null, ct);
    }
}
