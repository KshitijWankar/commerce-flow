using CommerceFlow.Infrastructure.Persistence;
using CommerceFlow.Inventory.Infrastructure;
using CommerceFlow.Payments.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.IntegrationTests;

internal sealed class OwnedSqlFactory<T>(string database, Func<DbContextOptions<T>, T> create) : IDbContextFactory<T> where T : DbContext
{
    public string Database { get; } = database;
    public string Connection { get; } = TestSqlEndpoint.ForDatabase(database, connectTimeout: 5).ConnectionString;
    public T CreateDbContext() => create(new DbContextOptionsBuilder<T>().UseSqlServer(Connection).Options);
    public async Task MigrateAsync() { await using var db = CreateDbContext(); await db.Database.MigrateAsync(); Assert.True(await db.Database.CanConnectAsync()); }
    public async Task DeleteAsync()
    {
        if (new SqlConnectionStringBuilder(Connection).InitialCatalog != Database || !System.Text.RegularExpressions.Regex.IsMatch(Database, "^CommerceFlow(Distributed|Inventory|Payments)Tests_[a-f0-9]{32}$")) throw new InvalidOperationException("Refusing unsafe fixture cleanup.");
        await using var db = CreateDbContext(); TestSqlEndpoint.AssertCleanup(Connection); await db.Database.EnsureDeletedAsync();
    }
}
internal sealed class ControlledCommerceClock : TimeProvider
{
    private DateTimeOffset _now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}
internal sealed class DistributedSqlFixture : IAsyncLifetime
{
    private readonly string _id = Guid.NewGuid().ToString("N");
    public OwnedSqlFactory<CommerceFlowDbContext> Core { get; }
    public OwnedSqlFactory<InventoryDbContext> Inventory { get; }
    public OwnedSqlFactory<PaymentsDbContext> Payments { get; }
    public ControlledCommerceClock Clock { get; } = new();
    public DistributedSqlFixture()
    {
        Core = new("CommerceFlowDistributedTests_" + _id, x => new(x)); Inventory = new("CommerceFlowInventoryTests_" + _id, x => new(x)); Payments = new("CommerceFlowPaymentsTests_" + _id, x => new(x));
    }
    public async Task InitializeAsync() { await Core.MigrateAsync(); await Inventory.MigrateAsync(); await Payments.MigrateAsync(); }
    public async Task DisposeAsync() { try { await Core.DeleteAsync(); } finally { try { await Inventory.DeleteAsync(); } finally { await Payments.DeleteAsync(); } } }
}
