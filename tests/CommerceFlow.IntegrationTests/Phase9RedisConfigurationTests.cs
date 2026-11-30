using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
namespace CommerceFlow.IntegrationTests;

[Trait("Category","Phase9Redis")]
public sealed class Phase9RedisConfigurationTests
{
    [Fact]
    public async Task Actual_provider_round_trip_and_scoped_ACL_are_ready_before_SQL_cache_assertions()
    {
        var configuration=Environment.GetEnvironmentVariable("CF_TEST_REDIS_CONNECTION")??throw new InvalidOperationException("Real isolated Redis required.");
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cache=new RedisCache(Options.Create(new RedisCacheOptions{Configuration=configuration}));
        var key="cf:provider-contract:"+Guid.NewGuid().ToString("N");var payload=new byte[]{10,20,30};
        await cache.SetAsync(key,payload,new DistributedCacheEntryOptions{AbsoluteExpirationRelativeToNow=TimeSpan.FromSeconds(30),SlidingExpiration=TimeSpan.FromSeconds(10)},budget.Token);
        try
        {
            Assert.Equal(payload,await cache.GetAsync(key,budget.Token));
            using var connection=await ConnectionMultiplexer.ConnectAsync(configuration).WaitAsync(budget.Token);var database=connection.GetDatabase();
            Assert.True(await database.KeyTimeToLiveAsync(key)>TimeSpan.Zero);
            await cache.RefreshAsync(key,budget.Token);
            Assert.Equal(payload,await cache.GetAsync(key,budget.Token));
            // Prove the selected server command is permitted only within cf:*.
            Assert.Equal(1L,(long)await database.ExecuteAsync("UNLINK",key));
            Assert.Null(await cache.GetAsync(key,budget.Token));
            await cache.SetAsync(key,payload,new DistributedCacheEntryOptions{AbsoluteExpirationRelativeToNow=TimeSpan.FromSeconds(30)},budget.Token);
            await cache.RemoveAsync(key,budget.Token);
            Assert.Null(await cache.GetAsync(key,budget.Token));
            await cache.RemoveAsync(key,budget.Token); // Absent-key removal remains idempotent.
            foreach(var command in new Func<Task>[] {
                async()=>{await database.StringGetAsync("outside-cache-namespace");},
                async()=>{await database.ExecuteAsync("UNLINK","outside-cache-namespace");},
                async()=>{await database.ExecuteAsync("CONFIG","GET","maxmemory");}})
            {
                var denied=await Assert.ThrowsAsync<RedisServerException>(command);
                Assert.StartsWith("NOPERM",denied.Message);
            }
        }
        finally{await cache.RemoveAsync(key,budget.Token);}
        Assert.Null(await cache.GetAsync(key,budget.Token));
    }
}
