# Secured local container demonstration

Phase 10 implementation is in progress. The approved target is a **secured local simulation**, not public production hosting. Payments and private mail retain their Development-only guards. No real funds, cards or external email providers are configured. Windows 422-case/15-browser acceptance, Atomic and Distributed local operations, populated cold recovery/replay and compatible API image rollback have actual passing evidence. **Image security is BLOCKED and hosted full Linux acceptance is unverified.** The user authorized retained images only for isolated local verification while remediation is deferred. See [actual evidence and limits](operational-verification.md); no candidate/release promotion is implied.

Prerequisites: Windows Docker Desktop in Linux x64 mode (or Linux x64 Docker Engine), Compose v2+, .NET SDK from global.json, Node 20+, at least an 8 GiB Docker VM budget and adequate disk for SDK/image layers and recovery archives. SQL Server Developer is for development/testing, not licensed production use. See [Microsoft's SQL container guidance](https://learn.microsoft.com/sql/linux/quickstart-install-connect-docker?view=sql-server-ver17).

Full Windows browser verification requires at least 2 GiB available host RAM at preflight; the smaller sequential .NET stage requires 1 GiB and starts Redis and RabbitMQ only for their respective stages. A real earlier rerun captured only about 95 MiB free and SQL memory-pressure flags. The resumed staged run passed all 422 .NET identities and fifteen browser identities with the original assertions/deadlines. The verifier disables idle build-node/compiler reuse without changing shared SQL or Docker VM settings. Run image scans and verification sequentially on a constrained PC. Image scanning also checks 2 GiB host headroom and caps its one-at-a-time scanner at one CPU/1 GiB.

From ordinary PowerShell at the repository root:

```powershell
dotnet restore CommerceFlow.sln
.\scripts\prepare-web-assets.ps1
dotnet build CommerceFlow.sln --no-restore -m:1
.\scripts\deploy-phase10.ps1 -Action Initialize
.\scripts\deploy-phase10.ps1 -Action ResolveSqlImage
.\scripts\deploy-phase10.ps1 -Action Build
.\scripts\deploy-phase10.ps1 -Action Prepare
.\scripts\deploy-phase10.ps1 -Action Migrate
.\scripts\deploy-phase10.ps1 -Action Seed
.\scripts\deploy-phase10.ps1 -Action ProvisionAdministrator
```

ResolveSqlImage records an immutable SQL Server 2025 digest once in `.local/phase10-demo/sql-image.txt`. Review its version/license and scan the image before proceeding. Application base versions are explicit .NET 10.0.15 / SDK 10.0.403; the Web builder uses pinned Node and npm lockfile integrity checks. Redis and RabbitMQ use the accepted Phase 9 digests, subject to a fresh scan. These pins are reproducibility inputs, not evidence that an image is currently vulnerability-free.

Initialize refuses an existing directory and creates a private CA, distinct service certificates with real DNS SANs, random credentials, owner connection strings, scoped broker definitions and the Redis ACL. Windows files inherit a current-user-only ACL; Linux private files use 0600 and the state root 0700. Prepare copies only each service's material into its own volume with the required Linux UID. It refuses a foreign deployment ID or changed profile in an existing material volume. No host trust store is silently changed.

After reviewing the generated CA, explicitly trust **only the public certificate** for the local browser:

```powershell
Import-Certificate -FilePath .local\phase10-demo\trust\ca.crt -CertStoreLocation Cert:\CurrentUser\Root
.\scripts\deploy-phase10.ps1 -Action Up
Start-Process https://localhost:7443/
.\scripts\deploy-phase10.ps1 -Action Verify
.\scripts\deploy-phase10.ps1 -Action Stats
```

The URL is **https://localhost:7443/**. Normal client chain, hostname and expiry validation remains enabled. Each application imports its deployment public CA into its current-user trust store inside the container. The SQL engine is configured to force TLS with its matching certificate. See [Microsoft's SQL Linux TLS configuration](https://learn.microsoft.com/sql/linux/security/encrypted-connections?view=sql-server-ver17). No certificate-accept-any callback or global TLS bypass is added.

ProvisionAdministrator prompts privately and runs the existing idempotent Identity setup in a removed one-shot container. Its credentials are forwarded by environment variable **names**, not values in arguments, and are cleared in finally. The Docker host can inspect that short-lived container's environment; this is a trusted local setup operation. Neither normal API configuration nor image layers retain the administrator password. Existing administrators require their current password; no password reset is performed. SQL setup credentials are confined to SQL initialization and the explicit operator job; the gateway receives no SQL credential.

Stop and restart without deleting financial state:

```powershell
.\scripts\deploy-phase10.ps1 -Action Stop
.\scripts\deploy-phase10.ps1 -Action Up
```

Stop addresses only the selected Compose project and retains containers, volumes and credentials. No prune, database reset or volume removal is part of these commands. Web tickets remain in memory: sign in again after Web restart even though Data Protection keys persist.

## Profiles

| Selection | Result |
|---|---|
| Default Atomic | API, Web, Gateway, Notifications and one SQL engine; no broker-dependent checkout |
| `-Profile Distributed` on every action | Six hosts, one SQL engine with distinct owned databases, Redis TLS and RabbitMQ TLS |
| `-Diagnostics` | Explicit loopback API/Web diagnostics ports 7444/7445; no SQL/Redis/broker ports |
| `infra/compose/testing.yml` | Ephemeral CI SQL endpoint on loopback 14339, plus a server-side run marker |

Pass `-Profile Distributed` on every action to select the separate stable project `commerceflow-demo-distributed` and private state `.local/phase10-demo-distributed`. Initialize, ResolveSqlImage, Build, Prepare, Migrate, Seed, ProvisionAdministrator and Up all accept that selection. Default Atomic uses `commerceflow-demo` and `.local/phase10-demo`. Explicit unique acceptance/restore projects are also supported. Never switch an existing project's dataset/profile; Prepare rejects that change. Never start both graphs concurrently on a small machine. Stable demo subnets are 172.30.108.0/24 (Atomic) and 172.30.109.0/24 (Distributed); acceptance/restore projects derive a distinct subnet from their run ID (the ephemeral Linux runner uses 172.30.110.0/24); an existing conflicting Docker network causes setup to fail, and must be resolved without removing unrelated networks.

Only Gateway publishes a port in the default file, bound to loopback. Backend forwarding trusts the fixed gateway IP and explicit localhost hosts, not a whole Docker subnet. Public ingress rejects forged forwarding headers and hides readiness, internal routes and generated OpenAPI. Health probes are managed .NET executables, so images do not install curl just for health checks. Liveness deliberately does not depend on broker availability; explicit owner readiness and SQL verification are separate gates.

## Secrets and rotation

`.local` is private and ignored by both Git and Docker context. Keep its original deployment directory and protected backups. File mounts/volumes are not an encrypted vault; Docker-host access remains privileged. Do not upload Compose resolved configuration, process environments, raw HTTP logs, private mail, PFX/PEM keys, connection templates or Playwright traces.

JWT user keys differ between Atomic and Distributed. Inventory, Payments, notification delivery and notification hints have independent signing keys. Rotation is coordinated: quiesce admission/workers, retain old key rings/certificate decryptors, update matching callers and validators together and restart. Current JWT validation does not implement seamless multi-key rollover. Changing JWT keys ends active API/browser sessions. Do not regenerate deployment material to fix a startup failure. Certificate private keys also protect Data Protection XML; deleting them can make queued reset payloads unrecoverable. Leaf certificates last one year and the CA two years; renewal with retained old decryptors needs a separate tested operation before expiry.

## Resource budget and current verification

Configured caps: SQL 3 GiB (engine target 2 GiB), RabbitMQ 768 MiB, Redis 256 MiB with 128 MiB cache, six hosts 384 MiB each. The Distributed cap sum is approximately 6.25 GiB, excluding build/operator and Docker overhead. These caps are a sizing proposal. One five-container Atomic startup/idle sample measured **904.32 MiB** in total; full Distributed/load/recovery consumption remains unmeasured. Stats records actual owned-container samples to `artifacts/phase10/resources-<id>.jsonl`; compare cold start, idle, checkout and recovery separately. No CPU/RAM, throughput, startup-time or recovery-time benchmark is claimed yet.

See [verification](verification.md), [recovery](recovery.md), [API usage](api.md), [architecture](architecture.md) and the existing [Windows development guide](../windows-local-development.md). Windows development remains on port 7350 with its existing LocalDB datasets, independent of these containers.


## Additional packaged browser rehearsal

On a newly owned Atomic acceptance lab, the additional packaged workflow uses the original real customer/administrator scenario with normal TLS verification. It runs at a human pace so the existing 600-per-minute ingress policy remains unchanged, and reads actual remote reset simulation files only into the private state directory. It does not replace the 15 original browser acceptance identities. Explicit `-TrustAcceptanceCa` temporarily trusts the generated public CA in the current user's Windows store and verifies cleanup afterward; review that certificate first. Node receives the same CA through a process-scoped NODE_EXTRA_CA_CERTS value, never a TLS bypass. Raw TAP/traces/mail remain private.

```powershell
.\scripts\phase10-packaged-browser.ps1 -Project $acceptanceProject `
  -StateDirectory $acceptanceState -TrustAcceptanceCa
```

The `-UseLocalOperatorCandidate` switch is diagnostic only: it runs an explicitly built local operator publication read-only when the standard image rebuild is blocked. Such a run is labeled in its summary and cannot certify the missing standard image/audit/CI gates.

For a newly owned Distributed acceptance project, use `-AcceptanceFixture` on the deployment actions to add `infra/compose/acceptance.yml`. It retains the original browser fixture's server-persisted two-minute reservation deadline; stable demo projects reject this override. Then run:

```powershell
.\scripts\phase10-packaged-browser.ps1 -Profile Distributed `
  -Project $acceptanceProject -StateDirectory $acceptanceState -TrustAcceptanceCa
```

This entry point requires all five original Distributed browser identities with normal TLS, the unchanged gateway rate limit and guarded control of only the matching owned broker. It creates actual simulated financial records for recovery rehearsal. Implementation does not imply a passing run; see the evidence record.

## Checkpoint-aware Windows verification

The Windows and Linux Phase 10 entry points call shared browser fixture functions rather than historical verification scripts. Completed .NET stages can be reused only when their actual TRX identities/counters and source/binary/settings fingerprints still match. Failed attempts remain retained.

```powershell
# Only when needed after a source/binary change; do not repeat a valid checkpoint.
.\scripts\verify-phase10.ps1 -Layer WindowsFocused
.\scripts\verify-phase10.ps1 -Layer WindowsDotNet
# Reuses a valid 422-case .NET checkpoint; executes fifteen current browser cases.
.\scripts\verify-phase10.ps1 -Layer WindowsRegression
```

`phase10-windows-acceptance.ps1 -Stage DotNet -ResumeRun <owned-run>` supports repairing only the broker stage when the stored unit/integration input fingerprints still match. It records the source TRX/provenance and never replaces a failed report with invented passing results. The sequential xUnit collection settings follow [xUnit's supported RunSettings configuration](https://xunit.net/docs/config-runsettings); in-test concurrent operations and deadlines remain unchanged.
