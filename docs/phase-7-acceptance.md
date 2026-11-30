# Phase 7 acceptance
Status: **COMPLETE**, all gates verified in run ed606703aaec46809c7c87cf3dd93a20. Phase 8 remains proposed only.

| Gate | Mandatory evidence |
|---|---|
| Regression | All 254 Phase 6 .NET identities pass exactly once; all two selector and four commerce browser identities retained |
| Independent ownership | Four notification projects have no commerce implementation references; separate NotificationDbContext/migrations; independent publish contains only notification assemblies and Contracts |
| Authentication | Separate service key/audience/issuer/subject/scope; anonymous, invalid signature/issuer/audience/expiry/scope/subject denied before SQL |
| Profiles | Local default unchanged; explicit Remote uses HTTPS and a distinct machine key; unsafe URLs/profiles fail closed; production mail remains unconfigured |
| Durable acceptance | Same ID/content replays; changed content conflicts; foreign owner invisible; acknowledgement after job/audit commit |
| SQL correctness | Real owned schema/migrations, encrypted payload, concurrent acceptance/claim, bounded retries, expiry/purge and transaction rollback |
| Restart/failure | Cancelled worker leaves recoverable lease; completion failure after file creation replays safely; persisted key ring decrypts after host restart |
| Identity/commerce safety | Real HTTPS remote recovery accepts a lost acknowledgement once; password reset revokes old token; outage responses remain generic and commerce tables untouched |
| Privacy | Safe status DTOs, no recipient/token in audit/error/status; private ACL/file simulation, atomic files and original-expiry purge |
| Browser | Six accepted checks in Local mode, then actual recovery and old-session revocation with API Remote profile and independent worker |
| Security/build | All projects audited including transitives; npm audit clean; warnings-as-errors preserved; both models aligned and build/smokes passed |

## One final command
From ordinary PowerShell at repository root:

```powershell
& .\scripts\verify-phase7.ps1
```

The verifier preserves Phase 6 evidence and uses unique artifacts/phase7/acceptance-* directories. Required source count is **295 .NET cases**: 254 retained plus 41 new (7 domain, 24 non-SQL integration, 10 real SQL integration). The exact MVC recovery rate-budget isolation regression is required alongside the service cases. It requires NotificationJobTests 7, NotificationSecurityHttpTests 8, RemoteDeliveryHttpTests 4, NotificationArchitectureTests 5, RemoteProfileConfigurationTests 4, PrivateMailSinkTests 2, NotificationPersistenceSqlTests 8, NotificationContractSqlTests 1 and RemoteRecoverySqlTests 1.

It audits all projects listed in the expanded 12-project solution, builds, checks both models, emits both migration scripts, independently publishes the notification host, rejects commerce implementation DLLs in that publication, applies non-destructive migrations to both named development databases, seeds compatibility data, runs ALL cases without a filter and checks the commerce hosts.

Browser acceptance runs two focused selector regressions (TAP saved), four commerce journeys (existing IDs), then an additional remote recovery journey (separate JSON/screenshot). Both existing and new profiles use real APIs/SQL. After all six existing browser cases finish, the API switches to Remote mode and a fresh Web host isolates the new group from the consumed per-IP account budget. Production limits and session code remain unchanged; the browser never receives machine credentials. Notification HTTPS uses the standard development certificate; the normal-terminal workflow may prompt for its standard trust installation if absent. Product HttpClient does not bypass certificate validation.

Only success of every gate writes Phase7Complete=true. Failed stages write failed-attempt.json; old successful summaries must be compared by timestamp/run ID. SQL/network/browser limitations must remain pending, with no skipped acceptance case or in-memory substitute.

Generated test databases/notification mail folders/processes are internally named and validated before cleanup. Main CommerceFlow and CommerceFlowNotifications databases are migrated but never dropped. Existing mail files are not migrated or deleted. Local rollback selects the original adapter; no dual delivery or database destruction.

## Verified evidence
295/295 .NET cases (93 unit, 202 integration), seven browser checks, zero failures/skips; all 254 baseline identities and ten service SQL cases passed. Twelve-project NuGet and npm audits clean; build/smokes, both model/migration checks and independent publication passed. Actual reports inspected: artifacts/phase7/verification.json and its referenced TRX/browser/audit directories. See phase-7-completion.md for the full gate table and precise limitations. Earlier blocked/failed attempts are historical in phase-7-progress.md.
