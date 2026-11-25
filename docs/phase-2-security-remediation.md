# Phase 2 dependency security remediation — verified

## Cause and fix
The original restored chain was EF SqlServer 10.0.7 -> Microsoft.Data.SqlClient 6.1.1 -> System.Security.Cryptography.Pkcs 9.0.4. API and IntegrationTests inherited it through Infrastructure.

Upgraded the originating provider, both Design references and local dotnet-ef to stable 10.0.15. Its dependencies require SqlClient >= 6.1.7 and patched Pkcs >= 10.0.13. No separate Pkcs override was necessary.

## Verified resolution
Inspected resolved project.assets.json files for Infrastructure, API and IntegrationTests: all contain EF SqlServer 10.0.15, SqlClient 6.1.7 and Pkcs 10.0.13. The old 9.0.4 Pkcs is absent from the resolved graph.

Both reported advisories list Pkcs 10.0.13 as patched:
- https://github.com/advisories/GHSA-2fmv-rv2c-59x7
- https://github.com/advisories/GHSA-846f-f764-76mx

Inspected artifacts/phase2/vulnerabilities.json from the successful normal-terminal run: NuGet.org, all eight solution projects, no known vulnerable direct/transitive packages. Full Phase 2 build/tests succeeded (66 passed). See phase-2-acceptance.md for report IDs.

## Policy and fresh-scan limitation
TreatWarningsAsErrors remains true; NuGetAudit is true/all/low. No NoWarn, WarningsNotAsErrors or NuGetAuditSuppress was added.

verify-phase2.ps1 gates on audited restore plus an explicit transitive vulnerability scan before migrations. It rejects findings, scan failures, empty results or reported problems. Package-list exit zero alone is not a clean result.

During acceptance review, a fresh live scan was attempted and failed because sandbox socket permissions deny NuGet access. The clean result is therefore attributed to the saved normal-terminal audit, not a newly refreshed advisory feed. No audit guarantees safety against future disclosures. Repeat online auditing during subsequent verification.

Primary package metadata: https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.SqlServer/10.0.15

Phase 2 is accepted; Phase 3 has started with no new package versions in its first catalog increment.

