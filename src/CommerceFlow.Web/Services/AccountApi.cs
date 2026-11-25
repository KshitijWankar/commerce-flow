using System.Net.Http.Headers;
using CommerceFlow.Contracts.Identity;

namespace CommerceFlow.Web.Services;
public sealed class AccountApi(CatalogClient catalog)
{
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, string? token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType());
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await catalog.SendAsync(request, ct);
    }
    public async Task<AccountDto?> CurrentAsync(string token, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, "api/v1/accounts/me", null, token, ct);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<AccountDto>(ct);
    }
}

