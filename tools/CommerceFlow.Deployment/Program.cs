using CommerceFlow.Deployment;

// Never print exception messages: SQL/HTTP errors can contain credentials or private records.
try
{
    if (args.Length == 1 && args[0] == "check-fixture") CommerceFlow.Deployment.Fixtures.TestSqlEndpoint.AssertCleanup(File.ReadAllText(Environment.GetEnvironmentVariable("CF_TEST_SQL_CONNECTION_FILE") ?? throw new InvalidOperationException()));
    else if (args.Length == 2 && args[0] == "initialize") DemoSettings.Initialize(args[1]);
    else if (args.Length == 2 && args[0] == "fixture-settings") DemoSettings.FixtureSettings(args[1]);
    else if (args.Length == 1 && args[0] is "migrate" or "verify" or "backup" or "acceptance-mark" or "snapshot" or "readiness")
        await DatabaseOperations.Execute(args[0]);
    else throw new ArgumentException("Use initialize <new-directory>, migrate, verify or backup.");
    if (!(args.Length == 1 && args[0] == "snapshot")) Console.WriteLine("Deployment operation completed.");
}
catch (Exception exception)
{
    var code = exception is Microsoft.Data.SqlClient.SqlException sql ? "; SQL codes=" + string.Join(',', sql.Errors.Cast<Microsoft.Data.SqlClient.SqlError>().Select(x => x.Number).Distinct()) : "";
    Console.Error.WriteLine($"Deployment operation failed ({exception.GetType().Name}{code}); no credentials or SQL error text emitted.");
    Environment.ExitCode = 1;
}
