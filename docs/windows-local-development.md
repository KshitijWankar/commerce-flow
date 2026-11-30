# Explore CommerceFlow on Windows: Atomic first

This is a Windows development workflow for the accepted Phase 9 application. Phase 10 containerization/CI/CD remains unapproved. It runs existing .NET hosts on Windows, with only the existing Redis/RabbitMQ infrastructure in Docker. Do not use acceptance verifiers as a demo launcher: they create and remove isolated test fixtures.

## Prerequisites and existing data

Use ordinary PowerShell **as your normal Windows development user**, in `D:\commerce-flow`. Start Docker Desktop with its Linux engine. Install the .NET 10 SDK, Node/npm, and SQL Server LocalDB `MSSQLLocalDB`. Internet access is required for audited package restoration and Docker images. Close verification fixtures or other apps using ports 7171, 7233, 7244, 7350, 18872, 18873 or 18879. The script refuses occupied app ports and reports the owning PID/process without terminating it. On this PC, Windows CastSrv (PID 8348 at inspection) owns 7250; leave it untouched. The development gateway now uses 7350, verified free at inspection and rechecked at startup. Availability can change before launch.

The selected profile is **Atomic**. Default data stores are `(localdb)\MSSQLLocalDB`, databases `CommerceFlow` and `CommerceFlowNotifications`, using Windows Integrated Authentication. If compatible existing API/Notifications User Secrets name other CommerceFlow Atomic/Notifications LocalDB databases, setup retains those instead. It refuses test/browser and extracted-service Core datasets. It applies checked-in forward EF migrations and inserts missing development catalog/stock records through the existing idempotent seeder. It does not reset existing products, stock, customers, orders or payments, copy Distributed data, run Down migrations, or seed artificial sales.

Before applying migrations to valued development data, take your usual SQL backup. There are no automatic destructive recovery steps. Do not run acceptance scripts concurrently with this demo because infrastructure ports overlap.

## First-time setup and administrator

```powershell
Set-Location D:\commerce-flow
.\scripts\local-development.ps1 -Action Setup -ProvisionAdministrator
```

Setup audits/restores NuGet packages with existing warnings-as-errors, restores EF tools, prepares authentic licensed SignalR assets, audits npm dependencies, builds the existing solution, starts owned infrastructure, applies Core/Notifications forward migrations, and seeds missing catalog records. The Windows certificate dialog may ask you to trust the ASP.NET Core development HTTPS certificate. Trust that certificate normally; the workflow does not disable HTTPS validation.

Enter your chosen administrator email and a strong password at the prompts. The password prompt is hidden. No default credentials exist. For a new account, use at least 12 characters with uppercase/lowercase letters, a digit and a symbol to satisfy Identity rules. If the email already exists, provide its **current password**; provisioning never resets an existing password or bypasses account activation. It assigns Customer/Administrator roles through the existing explicit Development command and revokes prior tokens through the security stamp. Omit `-ProvisionAdministrator` on later setup/build/migration runs unless you intentionally want that operation again. A password is passed only in the temporary seed-process environment, never in command arguments, tracked settings or the private profile.

Existing API/worker JWT and delivery User Secrets are reused when available. A mismatch between existing delivery keys fails setup instead of overwriting secrets. Missing keys are randomly generated, distinct, and persisted in a Windows DPAPI-encrypted profile for this user, with current-user/SYSTEM directory ACLs:

`%LOCALAPPDATA%\CommerceFlow\WindowsDevelopment\settings.clixml`

This workflow does not modify User Secrets or Data Protection key rings. Keep using the same Windows account; existing pending password-reset delivery depends on those key rings. Configuration is tied to this workspace and is not a portable credential export. Administrator passwords are never saved there. Infrastructure environment credentials remain inspectable by the local Docker administrator, as with the existing Compose setup; keep Docker local.

An existing owned broker container retains its credentials and volume. If only the existing volume remains, setup asks for its existing setup credentials; it does not reset that volume. Existing infrastructure must have the expected Compose ownership labels. If Docker ownership or saved credentials disagree, inspect configuration privately and resolve the disagreement; do not delete containers/volumes to bypass the check.

## Start and open the frontend

```powershell
.\scripts\local-development.ps1 -Action Start
```

Keep this supervisor console open. It launches hidden child hosts in this order and waits on real HTTPS responses:

| Order | Component | Local URL | Purpose |
|---|---|---|---|
| 1 | Notifications.Worker | https://localhost:7244 | Owned notifications SQL, durable commerce notices, private simulated mail |
| 2 | CommerceFlow.API | https://localhost:7233 | Atomic catalog/cart/orders/payments and Identity |
| 3 | CommerceFlow.Web | https://localhost:7171 | MVC, secure browser sessions, SignalR refresh hints |
| 4 | CommerceFlow.Gateway | **https://localhost:7350/** | Optional HTTPS browser/API ingress |

Open **https://localhost:7350/** only after the console reports `CommerceFlow Atomic ready`. Use this origin consistently for browsing and sign in through Account/Login with your administrator credentials. Register a separate customer for ownership and checkout exploration. Admin navigation opens persisted analytics and editing screens; `/Monitoring` is administrator-only and checks SQL, cache and remote notice capabilities. An empty sales dashboard reflects actual stored transactions. Create simulated orders/payments to populate it; no real card details are used.

Redis binds to `127.0.0.1:18879`, authenticated as scoped `cf_cache` with `cf:*` restrictions and the existing reviewed ACL. SQL remains authoritative, including checkout price/stock validation; Redis loss falls back to SQL. Cache keys include dataset/profile isolation. RabbitMQ binds only loopback on 18872 (AMQP) and 18873 (management). It is healthy and available but **idle for Atomic checkout**; Inventory/Payments hosts and Saga consumers are deliberately not started. Distributed checkout is a separate dataset/profile and requires its existing full service setup; this launcher does not switch or migrate to it.

The existing Compose files are used under project `commerceflow-development`, with existing RabbitMQ named volume `commerceflow-development_broker-data`. `up --no-recreate --wait` retains owned containers/credentials. Redis is intentionally disposable; RabbitMQ messages and SQL state are not deleted. If setup fails after starting infrastructure, the script leaves it available for diagnosis/retry rather than deleting anything.

## Check connectivity

In another ordinary PowerShell window:

```powershell
Set-Location D:\commerce-flow
.\scripts\local-development.ps1 -Action Status
```

Status checks both actual SQL connections (`SELECT 1`), expected container ownership/health, credential consistency, authenticated RabbitMQ management response, direct host liveness, Web, gateway liveness, and the public catalog through Gateway to API/SQL. It also signs a one-minute **read-only machine readiness token** for Notifications `/health/ready`, which checks its SQL connection and pending migrations. No customer/admin token is minted by the launcher. Protected backend readiness remains inaccessible through public ingress. Administrator `/Monitoring` gives application cache and notice delivery checks; perform an actual checkout and observe the notification inbox to verify the business path. Startup/status are operational probes, not a replacement for the accepted full regression suite.

All app endpoints are HTTPS with the normally trusted development certificate. The launcher explicitly sets `Encrypt=False` for its two validated `(localdb)\MSSQLLocalDB` Windows-authenticated connections. LocalDB transport is not encrypted; changing `TrustServerCertificate` alone cannot supply unsupported encryption. This development-only SQL setting does not disable HTTPS certificate validation or change production SQL configuration. Gateway preserves backend authentication/authorization, trusted forwarding, cookies, ownership and CSRF. No global certificate bypass, permissive CORS, anonymous admin endpoints or remote public binding is introduced.

Password-recovery emails are simulated locally, never sent externally. Private reset files are under `%LOCALAPPDATA%\CommerceFlow\NotificationsOutbox`; commerce mail is under `%LOCALAPPDATA%\CommerceFlow\CommerceNotificationsOutbox`. Treat links/tokens and raw logs as private. The app retains its existing expiry and account/session rules. Browser sessions are single-host, expire normally and require sign-in again after Web restart.

## Stop safely

From another PowerShell window:

```powershell
Set-Location D:\commerce-flow
.\scripts\local-development.ps1 -Action Stop
```

The supervisor stops its four recorded children in reverse order and stops **only** the two owned Compose services. PID, executable, exact entry DLL, start time and workspace are checked before terminating a recorded child, preventing recycled PIDs from stopping unrelated processes. No `kill-all-dotnet`, Compose `down`, container removal, volume removal or database deletion is used. LocalDB remains running. Ctrl+C in the startup console also enters shutdown; the explicit Stop command provides clearer completion feedback. Forced process exit can interrupt an HTTP request: check persisted state after restart instead of resubmitting a financial operation with a new identity.

If the supervisor process has died, Stop can recover the recorded child session only after the same identity checks. If it is still alive but fails to acknowledge shutdown within the bounded deadline, inspect that console/logs; the script refuses to guess which unrelated process should be killed. Retain the runtime manifest until safe shutdown has completed.

Use the same Start command to restart. Do not manually remove the encrypted settings or Data Protection directories to fix startup; that can invalidate service credentials or pending reset links. Inspect private logs in `%LOCALAPPDATA%\CommerceFlow\WindowsDevelopment` (`API`, `Web`, `Gateway`, `Notifications.Worker` stdout/error files). Resolve unavailable services, occupied ports, key disagreements or migration errors directly. Do not publish those raw files.

## Implementation checks and limits

Added development-only scripts: `scripts/local-development.ps1`, `scripts/local-development-helpers.ps1`; regression contracts: `tests/CommerceFlow.ScriptTests/LocalDevelopment.Tests.ps1`. They leave application source, production configuration, Compose ACLs and accepted test identities unchanged.

Executed in Windows PowerShell 5.1 in the sandbox: 45 script contract checks passed; the earlier focused Gateway build passed with zero warnings/errors (the earlier Web build also passed). These checks cover a real recognized parameter block, Setup/Start/Status/Stop binding, administrator switch/default/invalid values, caller-variable isolation, a single UTF-8 BOM, an occupied real socket with PID diagnostics, unsafe dataset rejection, scoped credentials/environment restoration, process identity guards and scoped readiness-token signature/lifetime. They validate contracts rather than claiming live service startup for those actions. Live LocalDB, Docker and Windows certificate verification are blocked in this sandbox; **no live startup/connectivity success is claimed here**. Run Setup, Start and Status above in ordinary PowerShell to obtain those results. Phase 9's accepted 411 .NET/15 browser baseline remains the last complete acceptance run; Phase 10 delivery implementation has started; full container/recovery acceptance is pending (see [the separate container guide](phase10/deployment.md)).

## Windows PowerShell 5.1 launcher repair

The earlier launcher started with UTF-8 bytes `EF BB BF C3 AF C2 BB C2 BF`: one real BOM followed by a corrupted second BOM rendered as `???` before `param`. PowerShell parsed that prefix plus `param` as a command, not a script parameter block; the following expression attempted to put `Status False` into the validated Action variable. A syntax-error-only check missed this because the malformed command is syntactically parseable.

The file now has exactly one UTF-8 BOM, `#requires -Version 5.1`, `[CmdletBinding()]`, and the genuine parameter block. `ValidateSet(Setup, Start, Stop, Status)` remains in force. No intrinsic Action-name conflict was found; a caller variable named Action is explicitly tested for isolation. The regression now asserts that the AST has a ParamBlock and actually binds each action rather than only counting parser errors.

Port detection now uses the Windows TCP listener table through .NET, with netstat PID enrichment, rather than silently treating CIM access-denied as an available port. Unknown availability fails closed. An occupied port is never taken over. The local Gateway launch profile, launcher bind, Status/catalog probes and displayed URLs all use 7350. Web/API downstream origins, allowed host `localhost`, JWT keys, secure cookies, antiforgery, Data Protection and all existing stores remain unchanged. Redirects use the forwarded request host (including 7350) or local relative paths; no production authentication or route rewrite was needed. Historical acceptance reports retain their original ports.

Optional focused script regression command (no real SQL/Docker service setup):

```powershell
.\tests\CommerceFlow.ScriptTests\LocalDevelopment.Tests.ps1
```

Actual operational Setup, Start, Status and Stop still require your ordinary Windows user with working LocalDB/Docker. No successful live startup is claimed by the focused results above.

## LocalDB encryption correction

The original launcher defaults were:

```text
Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true;Encrypt=true;TrustServerCertificate=true
Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowNotifications;Integrated Security=true;Encrypt=true;TrustServerCertificate=true
```

Those values were also retained under CoreConnection/NotificationConnection in the private settings.clixml. The PowerShell `Test-LocalDatabases` probe uses .NET Framework **System.Data.SqlClient**, unlike the .NET 10 EF hosts' **Microsoft.Data.SqlClient**. Requiring encryption with the older client can produce the reported unsupported-encryption error even after the modern EF migrations/provisioning succeed. See [Microsoft's LocalDB connection guidance](https://learn.microsoft.com/en-us/sql/connect/ado-net/connection-string-syntax?view=sql-server-ver17).

The launcher now validates both database endpoints and Windows Integrated Authentication before normalizing **only this local profile** to explicit `Encrypt=False`. It preserves database names and other SQL options, applies the same strings to migration/seed/provisioning/service processes and probes, and atomically updates an existing encrypted profile without regenerating its secret bundle. The original profile remains intact if serialization fails. PowerShell 5.1 requires `[NullString]::Value` for File.Replace's optional backup-path argument; that path is covered by a real file-replacement contract. User Secrets, production config, EF factory defaults and application business logic are untouched. No database or Docker volume is deleted or recreated.

Re-run Setup with -ProvisionAdministrator and the same email/current password. The previous attempt may already have provisioned the administrator before its final legacy-client SQL probe failed. Existing Identity provisioning checks that password/account activation, retains the password, ensures roles, and updates the security stamp as before; it never resets credentials. No manual profile deletion is needed. Start and Status automatically load the corrected profile.

Actual repair results: **45/45 local contract checks passed** in Windows PowerShell 5.1. These include explicit local encryption options, implicit-keyword handling, unchanged database names/options, settings shared by host/provisioning processes, idempotence, remote-endpoint refusal before partial mutation, and atomic public-profile replacement, in addition to the earlier parameter/port/security checks. The separate **real DPAPI encrypted-profile persistence checks** are in `tests/CommerceFlow.ScriptTests/LocalDevelopmentProfile.Tests.ps1`; executing them here failed at Export-Clixml because the sandbox's user context cannot perform Windows data protection. They have not passed here, and are not replaced by mocked encryption. LocalDB is also blocked by registry access. No live administrator or service startup success is claimed.

To verify the encrypted saved-profile upgrade in ordinary PowerShell before Setup, optionally run:

```powershell
.\tests\CommerceFlow.ScriptTests\LocalDevelopmentProfile.Tests.ps1
```

This test uses generated synthetic keys and a unique ignored workspace artifact directory, not your actual credentials, accounts or databases. Then run the Setup/Start/Status commands above; successful Setup includes actual administrator validation and both SQL probes. The browser URL remains **https://localhost:7350/**. Phase 10 implementation is now in progress; this Windows launcher remains independent of [container deployment](phase10/deployment.md).


## Phase 10 container boundary

The existing Windows launcher, LocalDB datasets, DPAPI settings and URL https://localhost:7350/ remain supported. Phase 10 uses new container-owned datasets and https://localhost:7443/; do not copy DPAPI-protected Windows reset jobs into Linux key rings. See [setup](phase10/deployment.md) and [the honest verification record](phase10/verification.md). No Docker volumes or existing databases were deleted by this implementation session.
