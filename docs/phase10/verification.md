# Phase 10 verification record

Status: **IN PROGRESS / NOT COMPLETE**. Implementation was authorized on 2026-11-29. The approved plan limits delivery to a secured local demonstration: payments and mail remain Development-only simulations. No real provider, public hosting or registry publication is claimed.

## Independent operational checkpoint: 2026-11-30

The user explicitly deferred image remediation until final acceptance and authorized isolated local tests using retained images. This supersedes the earlier sequencing hold on operational verification; it does **not** waive image security or permit promotion/public deployment.

Actual new results: nine-container Distributed startup/four-owner SQL schema and permission verification; nine ingress/security checks and three restarts; 5/5 packaged Distributed browser cases with normal TLS and temporary CA cleanup; 14 additional MVC HTTP interruption/recovery/replay checks; exact financial/stock/notification invariants; 81 original messages deliberately republished and drained before and after cold recovery; 20 volumes restored into a new project; exact HMACs across all 58 user tables/four owners before and after resumed workers and forced replay. Compatible API image A→B→A rollback passed with three real logins, 12 auth/role/CSRF route checks and unchanged SQL HMACs. Original image selection and scoped shutdown passed. No application image was rebuilt for these operational checks.

Final workflow semantics passed actionlint 1.7.12, all four Compose overlays validated, and 17/17 deployment contracts ran successfully inside a restricted Linux SDK container. The workflow now includes these checks and uses the reviewed immutable SQL digest. A fresh remote read still finds no Phase 10 workflow; hosted execution and the full Linux 422-case/15-browser baseline remain unverified. [Exact evidence, scope, failed-attempt history, resource sample and resume commands](operational-verification.md). Image security remains **BLOCKED**; Phase 10 is not complete.

The local independent checkpoint is now sealed under `independent-acceptance-20261130/`. Final Windows safety contracts passed 17/17 and the 422-case fingerprint still matched. Returning to final image security was blocked by actual host headroom of 1,739.66 MiB versus the 2 GiB scanner minimum; all owned labs were stopped, and no scan/rebuild was started. The existing full image failure/SBOMs and two clean single-image candidate reports remain unchanged. Vendor SQL embedded-Go High findings and the unpublished hosted workflow remain explicit blockers.

## Image remediation checkpoint: 2026-11-30

The baseline ten-image failed scan is preserved. `remediation/baseline-attribution/` maps all 623 occurrences to vendor source packages and actual image layers; none map to CommerceFlow-added layers. New, separate single-image audits actually passed for the patched Redis 8.10.3 Alpine image and the official ASP.NET 10.0.15 Azure Linux 3 distroless-extra base: complete CycloneDX SBOMs and **zero vulnerabilities** for each. These are two candidate results, not a passing ten-image deployment gate.

All seven application/operator Dockerfiles now use the clean pinned .NET base; writable directory creation was moved to the SDK stage for the shell-free runtime. The API candidate built successfully. Its image scan did **not** run: the safety preflight measured only 651,304,960 available host bytes, below the required 2 GiB. Host headroom later approached the boundary, but a separate API scan retry still measured only 1,944,330,240 bytes and stopped before starting the scanner. Further heavy builds/scans were held. The initial Azure Linux attempt also stopped at preflight; the separately retained retry completed and passed. No failed attempt is counted as a pass.

RabbitMQ's supported 4.3.8 Alpine digest is resolved but unscanned. Fifteen scanner-listed SQL OS package fixes are pinned in a separate candidate recipe, not yet built/verified. SQL CU11 still embeds Go 1.27.2 in three helpers affected by High CVE-2026-111943; an OS/toolchain update cannot repair their embedded code. The exact 206-occurrence SQL risk register identifies installed/fixed versions, layers, artifact paths, exposure, mitigations and residual risk. No patched vendor SQL artifact was identified and no exception was applied. [Detailed candidate provenance, residual risks and exact continuation commands](image-security-triage.md).

Added a sequential candidate build/scan driver and focused Redis TLS/ACL/restart probe; the latter has only passed Python syntax compilation and has not run its runtime assertions. Python compilation for the audit/attribution tools and PowerShell parsing of the candidate driver passed; the focused deployment safety suite also ran and passed **17/17 checks**, with no Docker/database mutations. The sealed **422-case .NET checkpoint was validated against its source/binary/result fingerprints again**, without rerunning tests; all prior 15 browser, broker and dependency-audit evidence remains intact. Existing deployment images, databases, volumes, keys and backups were untouched. Full security, Distributed recovery/replay, compatible-image rollback and hosted Linux CI remain unverified.

## Resumed checkpoint: 2026-11-30

The ten previously failed Windows identities now pass: the focused run executed all thirteen associated theory/data cases with zero failures/skips (`windows-focused-970c56ae7ded4ede880ed0686ce8d0b6`). Test collections use the checked-in sequential settings; each test's own concurrent commands, assertions and deadlines are unchanged. Under the staged runner, all 269 integration cases passed, including real Redis interruption recovery. The observed host headroom was approximately 2.5-2.9 GiB during those stages, compared with the earlier low-memory failure record. This is evidence of successful execution under controlled conditions, not proof of every earlier timeout's causal chain.

The broker stage exposed and fixed a separate Phase 10 portability defect: private process logs allowed only `phase8/phase9` acceptance paths. It now additionally accepts only the exact GUID-owned `phase10/windows-acceptance-*` and `phase10/linux-*` paths. Existing unowned/path-traversal rejection assertions, including rejection of generic `phase10/acceptance-*`, remain intact. The focused nine-case guard suite passed; the real 31-case broker suite then passed.

**Windows acceptance now passes all 422 unique .NET identities and all fifteen browser identities, with zero failures/skips and confirmed owned shutdown.** The 391 already passing unit/integration results were reused only after input/result fingerprints matched; the repaired broker assembly ran again. The final Windows browser stage reused that sealed .NET checkpoint instead of rerunning it. Exact provenance is retained in:

- `windows-acceptance-0f48633763374c52ad8eb250cd8e0c62/`: unit 122/122 and integration 269/269, plus the retained pre-fix broker failure.
- `windows-acceptance-583c0ac99e2a4ac491f4c557db54aef0/`: new broker 31/31, byte-preserved unit/integration TRX files, matched input proofs and the sealed 422-identity checkpoint.
- `windows-acceptance-551d73fb589f4f339a931d19dc7cd5b8/`: passing Windows stage summary and the .NET reuse receipt.
- `windows-browser-551d73fb589f4f339a931d19dc7cd5b8/`: fresh fifteen-identity browser summary; gateway/notification/telemetry cases include actual process restarts and privacy checks.

No historical Phase 1-9 verification entry point was executed on resume. Browser fixture lifecycle code was extracted into shared functions; compatibility entry points retain their original parameters and behavior. The dedicated Phase 10 drivers call the shared functions and write Phase 10 evidence. All accepted browser assertions/deadlines are retained. Phase 10 deployment/script contracts currently pass 17 checks. The broker-test-only change required a focused project rebuild; no application Docker image was rebuilt.

The existing remote repository can be read, but `.github/workflows/phase10.yml` returns 404 on its default branch (`master`); the remote README still describes the older Phase 5 checkpoint. The local workflow cannot supply hosted run evidence until the reviewed working tree is published. No remote mutation was performed. Release review now follows the repository's actual default branch instead of assuming `main`; the named review environment still requires repository protection-rule configuration before any future promotion.

## Actual execution

| Gate | Observed result |
|---|---|
| Solution | 27 projects built with zero warnings/errors |
| Application images | All six Linux application images built; inspected UID 1654 and health probes; operator image also built |
| Models/migration artifacts | Four owner models aligned; four idempotent SQL scripts and hash manifest generated |
| Container SQL | Controlled Atomic/Notifications migrations and real catalog seeding succeeded, without a reset |
| Runtime privileges | Real forbidden DDL, history writes and cross-owner SELECT/UPDATE checks passed for both Atomic owners using the corrected source candidate |
| Packaged operation | API, Web, Gateway, Notifications and SQL reached health/readiness; HTTPS ingress/auth/internal-route/CSRF checks and three service/catalog restart checks passed |
| Packaged browser journey | One original customer/administrator scenario passed against actual Atomic containers with normal TLS, real private simulated reset delivery and temporary CA cleanup; additional evidence, not baseline replacement |
| Atomic cold-volume restore | Verified SQL backups; 17 private volumes restored into a new project; all 41 tables across two owners matched exact content HMACs before and after resumed workers; source retained |
| Strict TLS | TLS 1.3 roundtrip passed; wrong hostname and untrusted CA rejected; no host trust change in this three-case probe |
| Original unit suite | 122 passed, zero failures/skips |
| Added deployment tests | 11 passed, zero failures/skips, including encrypted key restart/wrong-key rejection and real JWT-protected generated OpenAPI |
| Browser contracts | 12 transport/selector cases passed using Edge; these are not the 15 full application journeys |
| Script contracts | Earlier 45 Windows launcher, 6 Node lifecycle, 12 TRX parser and 7 asset attribution checks retained; resumed Phase 10 contracts: 17 passed |
| Dependency audits | Last successful live audit: 27 NuGet projects and two npm projects, zero known reported vulnerabilities |
| Latest operator rebuild | Passed after DNS recovered; restored SQL schema/permission checks also passed with that standard image |
| Image scan | Current full run completed ten vulnerability scans and ten SBOMs, but failed the security gate: 623 package/image occurrences, 168 distinct CVEs, including 54 High occurrences; no exclusions/severity reduction |
| Hosted CI / Linux baseline parity | Workflow implemented; no hosted execution evidence yet |

Private evidence is under `artifacts/phase10/`. Principal files: `container-images.json`, `strict-tls-bootstrap.json`, `container-smoke-rfc/container-ingress-restart.json`, `test-results/phase10-rfc-certificates.trx`, `test-results/unit.trx`, `browser-contracts.tap`, `audits/summary.json`, `migrations/manifest.json` and `windows-regression-attempt.json`. Initial failed TRX files are retained as attempt history; do not aggregate repeated runs as accepted identities.

## Full Windows attempt failed

Run `09f1a037013e4f889ff4c6855e02353b` failed its integration stage. Raw TRX reports **374 passed, 22 failed, zero skipped, 396 results**, including five duplicate identities caused by fixture-cleanup failure reporting. There are 391 distinct identities and 18 identities with at least one failure. Broker and full browser stages were not reached. Parent RabbitMQ/Redis cleanup both passed. SQL timeouts, EF migration-lock failures and an administrator 503 were observed; their engine-level cause is not established. Two selected failures subsequently passed unchanged (2/2) after image compilation ended; that does not replace a fresh full run. No assertions or original deadlines were weakened.

The last complete acceptance remains [Phase 9's actual 411 .NET / 15 browser run](../phase9/completion.md). A clean current run must preserve every accepted identity exactly once, plus the eleven added .NET cases (expected total **422**), on both required platforms.

A second unchanged full attempt (`a22cf3de80324ac0b7bbe21accfdede8`) finished with **381 passed / 10 failed / zero skipped, 391 unique results and no duplicates**: unit 122/122, integration 259/269. All eleven added deployment cases passed. Broker tests and the fifteen full browser cases were not reached; both parent infrastructure cleanups passed. Read-only diagnostics captured SQL 17.0.4025.3, `SLEEP_BPOOL_STEAL` waits, `process_physical_memory_low=true` and only 97,276 KiB available host RAM out of 16,610,308 KiB. This establishes observed memory pressure, not the complete causal chain of every failure. Idle .NET build servers and the uniquely matched task scanner were stopped. Available host RAM afterward was 1,385.21 MiB, below the declared 2 GiB headroom minimum for another full run. The Phase 10 Windows entry point now records and enforces that preflight; build-node/compiler reuse is disabled within its restored process environment. No test assertion/deadline or shared SQL/VM setting was changed. See `windows-regression-rerun.json`, `windows-rerun-sql-diagnostics.json`, `windows-rerun-memory-diagnostics.json` and `host-headroom-after-cleanup.json`.

## Bootstrap corrections and limits

Actual container execution exposed and corrected SQL Server 2025's group-10001 startup requirement, a new probe incorrectly checking undeployed Distributed databases in Atomic, and missing certificate authority/subject key identifiers required by strict OpenSSL clients. The first lab was stopped and retained; a new isolated lab received the corrected certificates. Existing databases, volumes and encryption material were not deleted or regenerated.

After external DNS stopped resolving Docker Hub/NuGet, the corrected operator was compiled from the already restored/audited dependency closure and mounted read-only for one-shot diagnostics. After DNS recovered, the standard operator Dockerfile restored and published successfully; image ID `sha256:1631230c634f9b55636b477b374550438bc335aa4870fb22d6e9ffd60c3a0c9c`. Its real permission/schema checks passed on restored SQL without a source mount. Earlier candidate-labeled checks retain their original qualification. The normal warning-as-error audit gate remains enforced.

The packaged browser attempts are recorded separately. The first run exposed Node's need for an explicit CA file; the second reached the unchanged 600-per-minute ingress limit. The successful paced run `packaged-browser-86f6a05661a347b6b620d9760b998f9d` completed the original customer/administrator scenario with normal browser and Node TLS, real remote simulated reset delivery and verified temporary CA cleanup. The harness supplies NODE_EXTRA_CA_CERTS, sanitizes sensitive error headers and leaves the original baseline deadlines/assertions intact. A canceled initial CA removal was subsequently completed and checked (`temporary-ca-cleanup.json`). Do not publish raw browser traces/mail/key material or unreviewed screenshots.

## Actual resource sample

One startup/idle Atomic sample measured API 98.33 MiB, Web 62.02 MiB, Gateway 43.07 MiB, Notifications 105.70 MiB and SQL 595.20 MiB: **904.32 MiB total**. The combined reported CPU point was 5.46%. Source: `resources-b856cd61bbf842a88d9d4734f49326cc.jsonl`. This five-container sample predates business/load workflows and is not a capacity benchmark. Docker reported an approximately 8 GiB VM. Full Distributed resource/recovery observations remain required.

## Remaining mandatory acceptance

Windows identity acceptance is verified above. All ten image scan/SBOM coverage gates executed, but the vulnerability gate failed; see [image security triage](image-security-triage.md), `image-scans-20261130/status.json`, `triage-summary.json` and `vendor-tag-review.json`. The scanner ran alone with one CPU/1 GiB and observed 2,530.64 MiB free host RAM during execution. A fresh dependency audit completed 2026-11-30T06:44:36Z: 27 NuGet projects and two npm projects, zero reported package vulnerabilities. This does not cancel the OS/vendored image findings.

Remaining: reviewed image remediation and a clean gate; Linux/container-SQL 411+11 .NET / fifteen-browser parity; packaged Distributed broker/cache interruption and populated persisted financial recovery/replay; compatible prior-image rollback; actual hosted workflow links and final portfolio evaluation. Further image-dependent acceptance is held behind the failed image gate rather than deploying those artifacts for sign-off. Distributed strict-TLS browser and GUID-only acceptance timing tooling is prepared but unverified. Atomic restore is verified separately above. No partial verifier can set Phase10Complete=true.

All owned acceptance/restore application and dependency containers are stopped; source/restored volumes, original state and private backups are retained. No unrelated container, development database or Docker volume was deleted. Free host memory before further acceptance; run scans and full suites sequentially on this machine.

From ordinary Windows PowerShell with dependencies available:

```powershell
# The completed Windows cases do not need another run while fingerprints match.
python scripts/phase10-checkpoint.py check `
  artifacts/phase10/windows-acceptance-583c0ac99e2a4ac491f4c557db54aef0
# If a code/binary change invalidates that checkpoint, use the dedicated stages:
# .\scripts\verify-phase10.ps1 -Layer WindowsFocused
# .\scripts\verify-phase10.ps1 -Layer WindowsDotNet
# .\scripts\verify-phase10.ps1 -Layer WindowsRegression
# Run separately, after the full suite has finished and resources are available:
$lab=Get-Content .local/phase10-current.json -Raw|ConvertFrom-Json
python scripts/phase10-scan-images.py $lab.Project artifacts/phase10/image-scans --static
```

The hosted ephemeral Linux x64 runner executes:

```powershell
.\scripts\verify-phase10.ps1 -Layer LinuxAcceptance
```

See [deployment](deployment.md), [recovery](recovery.md), [API usage](api.md), [architecture](architecture.md) and [portfolio](portfolio.md). The existing Windows development launcher remains independent at port 7350; packaged ingress uses 7443.
