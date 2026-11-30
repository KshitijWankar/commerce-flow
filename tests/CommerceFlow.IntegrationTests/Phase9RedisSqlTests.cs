using System.Diagnostics;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Infrastructure.Caching;
using CommerceFlow.Infrastructure.Commerce;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
namespace CommerceFlow.IntegrationTests;

[Trait("Category","Phase9Redis")]
public sealed class Phase9RedisSqlTests(SqlServerFixture sql):IClassFixture<SqlServerFixture>
{
    private readonly string _namespace="phase9-"+Guid.NewGuid().ToString("N");
    private string Connection=>Environment.GetEnvironmentVariable("CF_TEST_REDIS_CONNECTION")??throw new InvalidOperationException("Use verify-phase9.ps1: real isolated Redis is required.");
    private CommerceReadCache Cache(RedisCache storage)=>new(sql,storage,new ReadCacheOptions{Enabled=true,Namespace=_namespace,OperationTimeout=TimeSpan.FromMilliseconds(500)},TimeProvider.System,NullLogger<CommerceReadCache>.Instance);
    private RedisCache Storage()=>new(Options.Create(new RedisCacheOptions{Configuration=Connection}));
    private async Task<Product> Product()
    {
        await using var db=sql.CreateDbContext();var unique=Guid.NewGuid().ToString("N");
        var category=new Category(Guid.NewGuid(),"Redis SQL test","cache-"+unique);
        var product=new Product(Guid.NewGuid(),category.Id,"Original","product-"+unique,"Authoritative product");
        db.AddRange(category,product);await db.SaveChangesAsync();return product;
    }
    private async Task<string> Name(Guid id){await using var db=sql.CreateDbContext();return await db.Products.Where(x=>x.Id==id).Select(x=>x.Name).SingleAsync();}
    [Fact]
    public async Task Real_Redis_hit_is_shared_and_committed_SQL_revision_invalidates_both_instances()
    {
        var product=await Product();using var storage=Storage();var a=Cache(storage);var b=Cache(storage);var loads=0;
        async Task<string> Load(){loads++;return await Name(product.Id);}
        Assert.Equal("Original",await a.CatalogAsync("test",product.Id,Load,default));
        Assert.Equal("Original",await b.CatalogAsync("test",product.Id,Load,default));Assert.Equal(1,loads);
        await using(var db=sql.CreateDbContext()){var row=await db.Products.FindAsync(product.Id);row!.Rename("Committed");await db.SaveChangesAsync();}
        Assert.Equal("Committed",await a.CatalogAsync("test",product.Id,Load,default));
        Assert.Equal("Committed",await b.CatalogAsync("test",product.Id,Load,default));Assert.Equal(2,loads);
        long revision;await using(var db=sql.CreateDbContext())revision=await db.Set<CacheRevision>().Select(x=>x.Generation).SingleAsync();
        var key=$"cf:{_namespace}:v1:test:{revision}:{CommerceReadCache.Digest(System.Text.Json.JsonSerializer.Serialize(product.Id))}";
        using var connection=await ConnectionMultiplexer.ConnectAsync(Connection);var database=connection.GetDatabase();
        var ttl=await database.KeyTimeToLiveAsync(key);Assert.True(ttl>TimeSpan.Zero&&ttl<=TimeSpan.FromSeconds(30));
        await storage.SetAsync(key,System.Text.Encoding.UTF8.GetBytes("invalid-json"),new Microsoft.Extensions.Caching.Distributed.DistributedCacheEntryOptions{AbsoluteExpirationRelativeToNow=TimeSpan.FromSeconds(30)});
        Assert.Equal("Committed",await a.CatalogAsync("test",product.Id,Load,default));Assert.Equal(3,loads);
        Assert.True(await database.KeyExpireAsync(key,TimeSpan.Zero));
        Assert.Equal("Committed",await a.CatalogAsync("test",product.Id,Load,default));Assert.Equal(4,loads);
    }
    [Fact]
    public async Task Fill_held_across_committed_edit_cannot_revive_a_stale_generation()
    {
        var product=await Product();using var storage=Storage();var a=Cache(storage);var b=Cache(storage);
        var read=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var old=a.CatalogAsync("race",product.Id,async()=>{var value=await Name(product.Id);read.SetResult();await release.Task;return value;},default);
        try
        {
            await read.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using(var db=sql.CreateDbContext()){var row=await db.Products.FindAsync(product.Id);row!.Rename("New generation");await db.SaveChangesAsync();}
            Assert.Equal("New generation",await b.CatalogAsync("race",product.Id,()=>Name(product.Id),default));
        }
        finally{release.TrySetResult();}
        Assert.Equal("Original",await old);
        Assert.Equal("New generation",await b.CatalogAsync<string>("race",product.Id,()=>throw new InvalidOperationException("Current generation should be cached."),default));
    }
    [Fact]
    public async Task SQL_rollback_restores_revision_and_data_including_synchronous_writes()
    {
        var product=await Product();long before;
        await using(var db=sql.CreateDbContext())before=await db.Set<CacheRevision>().Select(x=>x.Generation).SingleAsync();
        await using(var db=sql.CreateDbContext())
        {
            await using var tx=await db.Database.BeginTransactionAsync();await db.Database.ExecuteSqlRawAsync("SET NOCOUNT ON");var row=await db.Products.FindAsync(product.Id);row!.Rename("Uncommitted");db.SaveChanges();
            Assert.True(await db.Set<CacheRevision>().Select(x=>x.Generation).SingleAsync()>before);await tx.RollbackAsync();
        }
        await using var check=sql.CreateDbContext();Assert.Equal(before,await check.Set<CacheRevision>().Select(x=>x.Generation).SingleAsync());Assert.Equal("Original",await Name(product.Id));
    }
    [Fact]
    public async Task Cached_cart_is_owner_and_version_isolated_and_checkout_revalidates_SQL_price()
    {
        var product=await Product();var variant=new ProductVariant(Guid.NewGuid(),product.Id,Guid.NewGuid().ToString("N"),"Real stock",10);
        await using(var db=sql.CreateDbContext()){db.AddRange(variant,new InventoryItem(Guid.NewGuid(),variant.Id,3,DateTimeOffset.UtcNow));await db.SaveChangesAsync();}
        using var storage=Storage();var commerce=new SqlCommerce(sql,TimeProvider.System,cache:Cache(storage));var owner=Guid.NewGuid();var other=Guid.NewGuid();
        var cart=await commerce.CartAsync(owner);cart=await commerce.SetItemAsync(owner,variant.Id,new(1,cart.Version));var cached=await commerce.CartAsync(owner);
        Assert.Equal(cart.Version,cached.Version);Assert.Empty((await commerce.CartAsync(other)).Items);
        await using(var db=sql.CreateDbContext()){var row=await db.Variants.FindAsync(variant.Id);row!.ChangePrice(11);await db.SaveChangesAsync();}
        var reviewed=await commerce.CartAsync(owner);Assert.NotEqual(cached.Quote,reviewed.Quote);Assert.Equal(11m,reviewed.Total);
        var request=new CheckoutRequest(Guid.NewGuid().ToString("N"),cached.Version,cached.Quote,new("Fixture","1 Road",null,"Pune","MH","411001","IN"));
        await Assert.ThrowsAsync<CommerceFlow.Application.Administration.ResourceConflictException>(()=>commerce.CheckoutAsync(owner,request,"cache-test"));
        await using var check=sql.CreateDbContext();Assert.Empty(await check.Orders.Where(x=>x.CustomerId==owner).ToArrayAsync());Assert.Equal(3,(await check.InventoryItems.SingleAsync(x=>x.VariantId==variant.Id)).Available);
    }
    private static async Task<string> Docker(params string[] arguments)
    {
        var start=new ProcessStartInfo("docker"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var argument in arguments)start.ArgumentList.Add(argument);
        using var process=Process.Start(start)!;var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));var output=await stdout;await stderr;Assert.Equal(0,process.ExitCode);return output.Trim();
    }
    [Fact]
    public async Task Actual_Redis_process_loss_falls_back_to_SQL_and_restart_recovers_current_data()
    {
        var container=Environment.GetEnvironmentVariable("CF_TEST_REDIS_CONTAINER")??throw new InvalidOperationException("Owned Redis fixture required.");
        Assert.Matches("^cfphase9-[a-f0-9]{32}-redis-1$",container);
        var project=Environment.GetEnvironmentVariable("CF_TEST_REDIS_PROJECT");Assert.Equal(project+"-redis-1",container);
        var labels=await Docker("inspect","--format","{{index .Config.Labels \"com.docker.compose.project\"}}|{{index .Config.Labels \"com.docker.compose.service\"}}",container);
        Assert.Equal(project+"|redis",labels);
        var product=await Product();using var storage=Storage();var cache=Cache(storage);
        Assert.Equal("Original",await cache.CatalogAsync("outage",product.Id,()=>Name(product.Id),default));
        try
        {
            await Docker("stop",container);
            await using(var db=sql.CreateDbContext()){var row=await db.Products.FindAsync(product.Id);row!.Rename("SQL during outage");await db.SaveChangesAsync();}
            Assert.Equal("SQL during outage",await cache.CatalogAsync("outage",product.Id,()=>Name(product.Id),default));Assert.True(cache.CircuitOpen);
        }
        finally{await Docker("start",container);}
        // docker start only acknowledges process creation, not Redis readiness.
        // Observe the authenticated Redis protocol within one bounded budget.
        using var readyBudget=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Exception? lastError=null;
        while(true)
        {
            try
            {
                using var connection=await ConnectionMultiplexer.ConnectAsync(Connection).WaitAsync(readyBudget.Token);
                await connection.GetDatabase().PingAsync().WaitAsync(readyBudget.Token);
                break;
            }
            catch(Exception error) when(error is RedisException or TimeoutException)
            {
                lastError=error;
                if(readyBudget.IsCancellationRequested)throw new InvalidOperationException("Owned Redis did not become ready after restart.",lastError);
                await Task.Delay(TimeSpan.FromMilliseconds(100),readyBudget.Token);
            }
        }
        using var recovered=Storage();Assert.Equal("SQL during outage",await Cache(recovered).CatalogAsync("outage",product.Id,()=>Name(product.Id),default));
    }
}
