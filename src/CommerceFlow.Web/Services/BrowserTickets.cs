using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;

namespace CommerceFlow.Web.Services;

// Single-host milestone: restart signs users out. Multi-host deployment needs a shared protected store.
public sealed class BrowserTickets : ITicketStore, IDisposable
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 10000 });
    public Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        return Save(key, ticket);
    }
    private Task<string> Save(string key, AuthenticationTicket ticket)
    {
        var expiry = ticket.Properties.ExpiresUtc ?? DateTimeOffset.UtcNow.AddMinutes(15);
        _cache.Set(key, TicketSerializer.Default.Serialize(ticket),
            new MemoryCacheEntryOptions { AbsoluteExpiration = expiry, Size = 1 });
        return Task.FromResult(key);
    }
    public async Task RenewAsync(string key, AuthenticationTicket ticket) => await Save(key, ticket);
    public Task<AuthenticationTicket?> RetrieveAsync(string key) =>
        Task.FromResult(_cache.TryGetValue(key, out byte[]? bytes) && bytes is not null ? TicketSerializer.Default.Deserialize(bytes) : null);
    public Task RemoveAsync(string key) { _cache.Remove(key); return Task.CompletedTask; }
    public void Dispose() => _cache.Dispose();
}

