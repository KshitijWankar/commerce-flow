using CommerceFlow.Contracts.Catalog;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace CommerceFlow.Infrastructure.Caching;

public sealed class ReadCacheOptions
{
    public bool Enabled { get; init; }
    public string Namespace { get; init; } = "";
    public TimeSpan OperationTimeout { get; init; } = TimeSpan.FromMilliseconds(150);
    public TimeSpan CatalogLifetime { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan CartLifetime { get; init; } = TimeSpan.FromSeconds(15);
    public void Validate()
    {
        if (!Enabled) return;
        if (!System.Text.RegularExpressions.Regex.IsMatch(Namespace, "^[a-zA-Z0-9:_-]{1,100}$") ||
            OperationTimeout < TimeSpan.FromMilliseconds(10) || OperationTimeout > TimeSpan.FromSeconds(1) ||
            CatalogLifetime <= TimeSpan.Zero || CatalogLifetime > TimeSpan.FromMinutes(5) ||
            CartLifetime <= TimeSpan.Zero || CartLifetime > TimeSpan.FromSeconds(30))
            throw new ValidationException("Invalid read-cache namespace or budgets.");
    }
}

public sealed class CommerceReadCache(IDbContextFactory<CommerceFlowDbContext> factory,
    IDistributedCache storage, ReadCacheOptions options, TimeProvider clock, ILogger<CommerceReadCache> log)
{
    private static readonly Meter Meter = new("CommerceFlow.Cache");
    private static readonly Counter<long> Events = Meter.CreateCounter<long>("commerce.cache.operations");
    // Fixed stripes bound coordination memory even for adversarial unique queries.
    private readonly SemaphoreSlim[] _fills = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private long _retryAt;
    public bool Enabled => options.Enabled;
    public bool CircuitOpen => clock.GetUtcNow().UtcTicks < Interlocked.Read(ref _retryAt);
    public async Task<bool> AvailableAsync(CancellationToken ct)
    {
        if(CircuitOpen)return false;
        try
        {
            using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);budget.CancelAfter(options.OperationTimeout);
            await storage.GetAsync($"cf:{options.Namespace}:health",budget.Token).WaitAsync(budget.Token);
            return true;
        }
        catch(Exception error) when(CacheFailure(error,ct)){OpenCircuit("health");return false;}
    }
    public static string Digest(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private string Key(string kind, long generation, object query) =>
        $"cf:{options.Namespace}:v1:{kind}:{generation}:{Digest(JsonSerializer.Serialize(query))}";
    private void Observe(string kind, string outcome)
    {
        Events.Add(1, new KeyValuePair<string, object?>("cache.kind", kind), new("cache.outcome", outcome));
        log.LogDebug("Read cache {CacheKind} {CacheOutcome}", kind, outcome);
    }
    public async Task<T> CatalogAsync<T>(string kind, object query, Func<Task<T>> load, CancellationToken ct)
    {
        if (!Enabled) return await load();
        await using var db = await factory.CreateDbContextAsync(ct);
        var generation = await db.Set<CacheRevision>().AsNoTracking().Select(x => x.Generation).SingleAsync(ct);
        return await ReadAsync(Key(kind, generation, query), kind, options.CatalogLifetime, load, ct);
    }
    public async Task<CartDto> CartAsync(Guid customer, Func<Task<CartDto>> load, CancellationToken ct)
    {
        if (!Enabled) return await load();
        await using var db = await factory.CreateDbContextAsync(ct);
        var cart = await db.Carts.AsNoTracking().Where(x => x.CustomerId == customer)
            .Select(x => new { x.Id, x.ExpiresAtUtc, Version = EF.Property<byte[]>(x, "RowVersion") }).SingleOrDefaultAsync(ct);
        if (cart is null || cart.ExpiresAtUtc <= clock.GetUtcNow()) return await load();
        var generation = await db.Set<CacheRevision>().AsNoTracking().Select(x => x.Generation).SingleAsync(ct);
        var result = await ReadAsync(Key("cart", generation, new { customer, cart.Id, Version = Convert.ToBase64String(cart.Version) }),
            "cart", options.CartLifetime, load, ct);
        if(result.Id!=cart.Id||result.Version!=Convert.ToBase64String(cart.Version)||result.ExpiresAtUtc<=clock.GetUtcNow())
        {Observe("cart","invalid");return await load();}
        return result;
    }
    private async Task<T> ReadAsync<T>(string key, string kind, TimeSpan ttl, Func<Task<T>> load, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (clock.GetUtcNow().UtcTicks < Interlocked.Read(ref _retryAt)) { Observe(kind, "bypass"); return await load(); }
        var stripe = _fills[(int)(Convert.ToUInt32(Digest(key)[..8], 16) % (uint)_fills.Length)];
        // Never serialize authoritative SQL fallback behind a failed Redis connection.
        if (!await stripe.WaitAsync(options.OperationTimeout, ct)) return await load();
        try
        {
            byte[]? bytes;
            try
            {
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
                budget.CancelAfter(options.OperationTimeout);
                bytes = await storage.GetAsync(key, budget.Token).WaitAsync(budget.Token);
            }
            catch (Exception error) when (CacheFailure(error, ct)) { OpenCircuit(kind); return await load(); }
            if (bytes is { Length: > 0 and <= 1048576 })
            {
                try
                {
                    var value = JsonSerializer.Deserialize<T>(bytes);
                    if (Valid(value)) { Observe(kind, "hit"); return value!; }
                }
                catch (JsonException) { Observe(kind, "invalid"); }
            }
            Observe(kind, "miss");
            var result = await load(); // SQL errors and cancellation are never swallowed.
            bytes = JsonSerializer.SerializeToUtf8Bytes(result);
            if (result is null || bytes.Length > 1048576) return result;
            try
            {
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
                budget.CancelAfter(options.OperationTimeout);
                await storage.SetAsync(key, bytes, new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl }, budget.Token).WaitAsync(budget.Token);
            }
            catch (Exception error) when (CacheFailure(error, ct)) { OpenCircuit(kind); }
            return result;
        }
        finally { stripe.Release(); }
    }
    private static bool Valid<T>(T? value) => value switch
    {
        null=>false,
        CartDto cart=>cart.Id!=Guid.Empty&&cart.Items is not null&&cart.Items.Count<=100&&cart.Version is {Length:12}&&cart.Quote is {Length:64}&&cart.Currency=="INR"&&cart.Items.All(x=>x is not null&&x.VariantId!=Guid.Empty&&x.Quantity is >=1 and <=1000&&x.UnitPrice>=0&&x.Name is not null&&x.Sku is not null),
        CatalogPageDto page=>page.Items is not null&&page.Page>0&&page.PageSize is >=1 and <=100&&page.TotalCount>=0&&page.Items.All(x=>x is not null&&x.Id!=Guid.Empty&&x.Name is not null&&x.Currency=="INR"&&x.FromPrice>=0),
        CatalogProductDetailsDto product=>product.Id!=Guid.Empty&&product.Variants is not null&&product.Name is not null&&product.Variants.All(x=>x is not null&&x.Id!=Guid.Empty&&x.Name is not null&&x.Price>=0&&x.Currency=="INR"),
        IReadOnlyList<CatalogCategoryDto> categories=>categories.All(x=>x is not null&&x.Id!=Guid.Empty&&x.Name is not null),
        _=>true
    };
    private static bool CacheFailure(Exception error, CancellationToken ct) => !ct.IsCancellationRequested &&
        error is not (OutOfMemoryException or StackOverflowException or AccessViolationException);
    private void OpenCircuit(string kind)
    {
        Interlocked.Exchange(ref _retryAt, clock.GetUtcNow().AddSeconds(5).UtcTicks);
        Observe(kind, "unavailable"); // Never log cache exception text, keys, payloads or credentials.
    }
}
