# ADR 0003: Restore tests offline and use real HTTP integration tests
Status: Accepted, 2026-11-25.

NuGet is unreachable but the installed package cache contains xUnit/runner 2.8.1 and Test SDK 17.10.0. The initial template versions and ASP.NET Core MVC.Testing 10.0.14 are unavailable.

Use the cached test packages (test dependencies only) and factor API composition into ApiHost.Build. Integration tests start the actual net10.0 Kestrel host on an ephemeral loopback port instead of introducing an older ASP.NET testing package. Remove the unused coverage collector. All tests and the full solution have now built and run successfully.

Restore from the existing cache only for this environment; do not commit a machine-specific feed or disable audit globally. Online vulnerability audit remains pending. SQL Server remains required for persistence/concurrency verification; absence of its provider/engine is a blocker, not permission to substitute another database.

