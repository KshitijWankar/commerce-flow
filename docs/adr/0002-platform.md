# ADR 0002: Platform and staged packages
Status: Accepted.
Observed 2026-11-25: SDKs 10.0.101/10.0.403; runtime 10.0.14; VS Community 2026 18.11.3; Git 2.44.0; Docker 29.8.0/Compose 5.5.1. sqlcmd installed; no SQL Server engine service observed (SQLWriter is not the engine). Docker config access warning; container readiness unverified.

Target net10.0, pin SDK 10.0.403 with latestPatch roll-forward. Use template xUnit package versions and MVC.Testing 10.0.14. Restore/build verifies actual compatibility. EF Core SQL Server/Design/dotnet-ef versions must match in Phase 2. Add Identity in Phase 3.

Redis, RabbitMQ/MassTransit, YARP, SignalR, Serilog, OpenTelemetry and Swagger packages are deferred until their use cases. Pin/test them then; assess MassTransit version support and license terms before adoption. No package choice or installation is implied by the roadmap. Update SDK/runtime servicing patches before deployment.

Official references checked:
- https://learn.microsoft.com/en-us/dotnet/core/install/windows
- https://learn.microsoft.com/en-us/dotnet/core/porting/versioning-sdk-msbuild-vs
- https://dotnet.microsoft.com/en-us/platform/support/policy

.NET 10 is LTS and net10.0 requires VS 18+. The installed stack meets that target. Installed versions are not claimed to be latest.

