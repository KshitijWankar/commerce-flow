using CommerceFlow.Contracts.Catalog;
using Microsoft.AspNetCore.WebUtilities;

namespace CommerceFlow.Web.Services;

public sealed class CatalogUnavailableException : Exception;
public sealed class CatalogClient(HttpClient http)
{
    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => http.SendAsync(request,ct);
    public async Task<T?> GetAsync<T>(string path, CancellationToken ct) where T : class
    {
        try
        {
            using var response = await http.GetAsync(path, ct);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode) throw new CatalogUnavailableException();
            return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new CatalogUnavailableException();
        }
        catch (HttpRequestException) { throw new CatalogUnavailableException(); }
        catch (System.Text.Json.JsonException) { throw new CatalogUnavailableException(); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new CatalogUnavailableException(); }
    }
    public static string Query(CatalogSearchRequest request) => QueryHelpers.AddQueryString("api/v1/catalog/products",
        new Dictionary<string, string?> { ["page"] = request.Page.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["pageSize"] = request.PageSize.ToString(System.Globalization.CultureInfo.InvariantCulture), ["search"] = request.Search,
            ["categoryId"] = request.CategoryId?.ToString(), ["sort"] = request.Sort });
}


