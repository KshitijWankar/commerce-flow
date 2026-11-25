using CommerceFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.IntegrationTests;

public sealed class SqlServerFixture : IAsyncLifetime, IDbContextFactory<CommerceFlowDbContext>
{
    // Generated internally: no setting can redirect cleanup to an existing database.
    private readonly string _database = "CommerceFlowTests_" + Guid.NewGuid().ToString("N");
    public DbContextOptions<CommerceFlowDbContext> Options { get; }

    public SqlServerFixture()
    {
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\MSSQLLocalDB",
            InitialCatalog = _database,
            IntegratedSecurity = true,
            Encrypt = true,
            TrustServerCertificate = true,
            ConnectTimeout = 10
        };
        Options = new DbContextOptionsBuilder<CommerceFlowDbContext>().UseSqlServer(connection.ConnectionString).Options;
    }

    public CommerceFlowDbContext CreateDbContext() => new(Options);

    public async Task InitializeAsync()
    {
        await using var db = CreateDbContext();
        if (!db.Database.GetMigrations().Any())
            throw new InvalidOperationException("Generate InitialPersistence before SQL tests; EnsureCreated is intentionally not used.");
        await db.Database.MigrateAsync();
        if (!await db.Database.CanConnectAsync()) throw new InvalidOperationException("SQL connectivity check failed.");
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateDbContext();
        var connection = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
        if (connection.InitialCatalog != _database || !_database.StartsWith("CommerceFlowTests_", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing cleanup outside generated test database.");
        await db.Database.EnsureDeletedAsync();
    }
}



