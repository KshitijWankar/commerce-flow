using System.Security.Cryptography.X509Certificates;
using CommerceFlow.Infrastructure.Persistence;
using CommerceFlow.Inventory.Infrastructure;
using CommerceFlow.Notifications.Infrastructure;
using CommerceFlow.Payments.Infrastructure;
using CommerceFlow.Transport.RabbitMQ;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.Deployment;

internal static class DatabaseOperations
{
    private const string Root = "/run/deployment/operator";
    private static string Read(string name) => File.ReadAllText(Path.Combine(Root, name)).Trim();
    private static string Connection(string database, string user, string password) => new SqlConnectionStringBuilder
    { DataSource = "sql", InitialCatalog = database, UserID = user, Password = password, Encrypt = true, TrustServerCertificate = false, ConnectTimeout = 15 }.ConnectionString;
    private static async Task Command(string connection, string sql)
    {
        await using var client = new SqlConnection(connection); await client.OpenAsync();
        await using var command = new SqlCommand(sql, client) { CommandTimeout = 180 }; await command.ExecuteNonQueryAsync();
    }
    internal static async Task Execute(string action)
    {
        using var ca = X509CertificateLoader.LoadCertificateFromFile("/run/deployment/trust/ca.crt");
        using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser); store.Open(OpenFlags.ReadWrite); store.Add(ca);
        var expectedIdentity = Environment.GetEnvironmentVariable("CF_EXPECTED_DEPLOYMENT_ID") ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(expectedIdentity, "^[a-f0-9]{32}$") ||
            !string.Equals(File.ReadAllText("/run/deployment/deployment-id").Trim(), expectedIdentity, StringComparison.Ordinal))
            throw new InvalidOperationException("Mounted material belongs to another deployment.");
        var profile = Environment.GetEnvironmentVariable("CF_PROFILE") ?? throw new InvalidOperationException("Select a profile.");
        if (profile is not ("Atomic" or "Distributed")) throw new ArgumentException("Unknown profile.");
        if (action == "readiness") { await DeploymentReadiness.Verify(profile, Read); return; }
        var owners = profile == "Atomic" ? new[] { "atomic", "notifications" } : new[] { "ordering", "inventory", "payments", "notifications" };
        var admin = Connection("master", "sa", Read("sa-password"));
        if (action == "acceptance-mark")
        {
            var run = Environment.GetEnvironmentVariable("CF_ACCEPTANCE_RUN") ?? "";
            if (!System.Text.RegularExpressions.Regex.IsMatch(run, "^[a-f0-9]{32}$")) throw new InvalidOperationException("Acceptance run identity required.");
            await using var client = new SqlConnection(admin); await client.OpenAsync();
            await using var check = new SqlCommand("SELECT CONVERT(nvarchar(32),value) FROM sys.extended_properties WHERE class=0 AND name=N'CF_Acceptance_Run'", client);
            var existing = await check.ExecuteScalarAsync();
            if (existing is not null && !string.Equals(existing as string, run, StringComparison.Ordinal)) throw new InvalidOperationException("Foreign SQL acceptance identity.");
            if (existing is null) await Command(admin, $"EXEC sys.sp_addextendedproperty @name=N'CF_Acceptance_Run', @value=N'{run}';");
            return;
        }
        var snapshots = new List<DatabaseSnapshot.Owner>();
        foreach (var owner in owners)
        {
            var database = DemoSettings.Database(owner); var login = "cf_" + owner;
            if (action != "snapshot") Console.WriteLine($"Operator {action}: {owner}.");
            var password = Read(owner + "-password");
            // All SQL identifiers originate in the fixed owner map; generated passwords are hex.
            if (action == "migrate")
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(password, "^Cf!9[A-F0-9]{64}$")) throw new InvalidOperationException("Invalid generated credential.");
                await Command(admin, $"IF DB_ID(N'{database}') IS NULL CREATE DATABASE [{database}]; IF SUSER_ID(N'{login}') IS NULL CREATE LOGIN [{login}] WITH PASSWORD=N'{password}', CHECK_POLICY=ON;");
                var migration = Connection(database, "sa", Read("sa-password"));
                await using var db = Context(owner, migration);
                await db.Database.MigrateAsync();
                if ((await db.Database.GetPendingMigrationsAsync()).Any()) throw new InvalidOperationException("Pending migrations.");
                // No db_owner/db_ddladmin and no server roles in application credentials.
                await Command(migration, $"IF USER_ID(N'{login}') IS NULL CREATE USER [{login}] FOR LOGIN [{login}]; GRANT SELECT, INSERT, UPDATE, DELETE TO [{login}]; DENY CREATE TABLE, ALTER ANY SCHEMA, ALTER ANY USER TO [{login}]; DENY INSERT, UPDATE, DELETE ON OBJECT::[dbo].[__EFMigrationsHistory] TO [{login}];");
            }
            else if (action == "backup")
            {
                var release = Environment.GetEnvironmentVariable("CF_BACKUP_ID") ?? throw new InvalidOperationException("Supply a unique backup identifier.");
                if (!System.Text.RegularExpressions.Regex.IsMatch(release, "^[a-f0-9]{32}$")) throw new InvalidOperationException("Backup id must be a generated GUID N.");
                await Command(admin, $"BACKUP DATABASE [{database}] TO DISK=N'/var/opt/mssql/backup/{database}-{release}.bak' WITH COPY_ONLY, CHECKSUM; RESTORE VERIFYONLY FROM DISK=N'/var/opt/mssql/backup/{database}-{release}.bak' WITH CHECKSUM;");
            }
            else if (action == "snapshot")
            {
                snapshots.Add(await DatabaseSnapshot.Capture(owner, Connection(database, login, password), Convert.FromBase64String(Read("snapshot-key"))));
            }
            else
            {
                var runtime = Connection(database, login, password);
                await using var db = Context(owner, runtime);
                if (!await db.Database.CanConnectAsync() || !db.Database.GetMigrations().SequenceEqual(await db.Database.GetAppliedMigrationsAsync(), StringComparer.Ordinal)) throw new InvalidOperationException("Schema mismatch, including an unknown newer migration.");
                await using var sql = new SqlConnection(runtime); await sql.OpenAsync();
                await using var command = new SqlCommand("SELECT HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')", sql);
                if (Convert.ToInt32(await command.ExecuteScalarAsync()) != 0) throw new InvalidOperationException("Runtime DDL permission detected.");
                await MustDeny(runtime, "CREATE TABLE dbo.__Phase10Forbidden (Id int NOT NULL);", [262, 2760, 229]);
                await MustDeny(runtime, "UPDATE dbo.__EFMigrationsHistory SET ProductVersion=ProductVersion WHERE 1=0;", [229]);
                foreach (var other in owners.Where(x => x != owner))
                {
                    try { await Command(runtime, $"SELECT TOP(0) * FROM [{DemoSettings.Database(other)}].[dbo].[__EFMigrationsHistory];"); }
                    catch (SqlException e) when (e.Number is 916 or 911 or 4060)
                    {
                        await MustDeny(runtime, $"UPDATE [{DemoSettings.Database(other)}].[dbo].[__EFMigrationsHistory] SET ProductVersion=ProductVersion WHERE 1=0;", [916, 911, 4060, 229]);
                        continue;
                    }
                    throw new InvalidOperationException("Cross-owner database access was not denied.");
                }
            }
        }
        if (action == "snapshot")
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { Profile = profile, DeploymentId = expectedIdentity, Owners = snapshots }));
        if (action == "migrate" && profile == "Distributed")
            await RabbitTransport.ProvisionAsync(Read("broker-uri"));
    }
    private static async Task MustDeny(string connection, string statement, int[] errors)
    {
        await using var client = new SqlConnection(connection); await client.OpenAsync();
        await using var transaction = await client.BeginTransactionAsync();
        try
        {
            await using var command = new SqlCommand(statement, client, (SqlTransaction)transaction);
            await command.ExecuteNonQueryAsync();
        }
        catch (SqlException error) when (errors.Contains(error.Number)) { return; }
        finally { await transaction.RollbackAsync(); }
        throw new InvalidOperationException("A forbidden runtime SQL operation succeeded.");
    }
    private static DbContext Context(string owner, string connection) => owner switch
    {
        "atomic" or "ordering" => new CommerceFlowDbContext(new DbContextOptionsBuilder<CommerceFlowDbContext>().UseSqlServer(connection).Options),
        "inventory" => new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>().UseSqlServer(connection).Options),
        "payments" => new PaymentsDbContext(new DbContextOptionsBuilder<PaymentsDbContext>().UseSqlServer(connection).Options),
        "notifications" => new NotificationDbContext(new DbContextOptionsBuilder<NotificationDbContext>().UseSqlServer(connection).Options),
        _ => throw new ArgumentException("Unknown owner.")
    };
}
