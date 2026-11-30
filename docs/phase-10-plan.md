# Phase 10 implementation proposal

Status: **IMPLEMENTATION AUTHORIZED 2026-11-29; ACCEPTANCE INCOMPLETE.** The user has explicitly requested execution of this approved scope. See [current implementation/evidence](phase10/verification.md). The original proposal below is retained as the scope record. Prepared 2026-11-27 after inspecting the successful Phase 9 evidence and current source. This document and the accepted identity manifest are planning artifacts only.

## 1. Roadmap scope and accepted starting point

The original Phase 10 roadmap is **Docker, CI/CD, integration testing, documentation and final portfolio preparation**. Earlier phases have already built the business/distributed/cache/gateway/observability features and their tests. This phase packages and operates those features reproducibly, closes delivery/documentation gaps and performs the final hiring review. It does not require more business services, a new checkout protocol or a new frontend.

[Phase 9 completion](phase9/completion.md): run 0bd4fee4d7e444b2a217a1e0dcce2674, completed 2026-11-27T15:09:30.2244677+00:00, passed **411 .NET cases and 15 browser acceptance cases**, zero failures/skips. All 361 Phase 8 .NET identities and 12 prior browser cases were preserved. Build,25-project audits, four SQL models/migrations, independent publication, actual Redis/RabbitMQ/gateway/notification recovery, six-host telemetry/privacy and cleanup passed.

Preserve every accepted identity in [the Phase 10 baseline manifest](phase10/baseline-test-identities.json). New tests may be additive. Domain rules, SQL authority, financial receipts, Saga/outbox/inbox, ownership, auth, CSRF, expiry and replay guarantees remain acceptance obligations. Atomic remains default; Distributed is opt-in on a separate dataset. Visual Studio/Windows LocalDB remains supported.

## 2. Repository findings that affect delivery

- 25 solution projects include six runnable application hosts (Core API/Ordering, Web, Inventory, Payments, Notifications and Gateway), shared libraries, tests and tools. No application Dockerfiles or GitHub Actions workflows currently exist; only owned RabbitMQ/Redis fixture Compose files exist.
- Existing integration fixtures and verification scripts often hardcode LocalDB, Windows paths, Get-NetTCPConnection, Windows certificate storage and Start-Process options. They cannot honestly be described as Linux/container CI-ready today.
- Inventory/Payments/Notifications own separate SQL data. LocalDB's shared Windows identity is a development convenience, not enforced production isolation.
- PaymentsHost and NotificationHost explicitly reject non-Development environments; Remote password-reset simulation also requires Development. Changing a container environment variable to Production will not produce a complete deployable simulation.
- Web tickets live in memory. Persisting its Data Protection keys alone does not preserve login sessions after restart. Reset delivery payloads depend on their correct persistent encryption/key-ring material.
- HTTPS destinations currently use localhost in host profiles. Container DNS, SANs and trust must be configured deliberately; localhost inside one container is not another service.
- The successful Phase 9 operational checks use a private fixture TelemetryProbe. That fixture is not a supported production telemetry backend.
- No real payment/email provider, live cloud deployment, HA, load/capacity result, SBOM pipeline or completed generated interactive OpenAPI delivery is claimed.

## 3. Proposed deployment profiles and ownership

| Profile | Intended use | Services and authority |
|---|---|---|
| WindowsHost | Existing Visual Studio workflow and accepted LocalDB regression | Existing startup projects/Integrated Authentication; current defaults preserved |
| ContainerAtomic | Small, persistent local portfolio demo | Web+API+one SQL engine; cache/notifications/gateway opt-in; Atomic owned database |
| ContainerDistributed | Complete local distributed demo | Six application hosts, one SQL engine with separately owned Core/Inventory/Payments/Notifications databases, RabbitMQ, Redis; optional diagnostics |
| Acceptance | Disposable verification/CI | Unique project/database/vhost/key directories, real dependencies and exact cleanup; never reused as persistent demo storage |

Use one SQL Server process with separate databases and principals for the 16 GB machine. The process is shared for resource efficiency; services still have distinct database credentials and cannot access another owner's tables. Atomic and Distributed Core datasets are separately named and never dual-write stock/money.

```mermaid
flowchart LR
    Browser -->|localhost HTTPS| Gateway[Optional YARP ingress]
    Gateway --> Web[Web / existing cookie tickets]
    Gateway --> Ordering[Core API / Ordering]
    Web --> Ordering
    Ordering --> CoreDB[(Owned Core SQL)]
    Ordering -. read cache .-> Redis[ACL Redis]
    Ordering <-->|Saga / outbox / inbox| Broker[RabbitMQ]
    Broker <--> Inventory[Inventory]
    Broker <--> Payments[Payments simulator]
    Inventory --> InventoryDB[(Owned Inventory SQL)]
    Payments --> PaymentsDB[(Owned Payments SQL)]
    Ordering -->|scoped HTTPS facts/reset| Notifications[Notifications simulator]
    Notifications --> NoticeDB[(Owned Notifications SQL)]
    Notifications -. empty refresh hints .-> Web
    Ordering -. OTLP .-> Diagnostics[Optional private diagnostics]
```

CoreDB/InventoryDB/PaymentsDB/NoticeDB are separate databases on the same local SQL engine. Redis is disposable; SQL/broker/private key volumes are durable. Preserve a documented direct-host recovery profile with loopback-only diagnostic ports, rather than exposing internal endpoints at the public gateway.

## 4. Important environment decision for approval

**Recommended delivery target is a secured local demo, retaining the current Development-only simulation guards.** The application containers use Development for this explicit profile so all accepted simulated payment/private-mail/reset behavior remains honest and unchanged. Bind ingress to loopback by default, keep other application/data ports private, explicitly configure TLS/keys and require sanitized exception responses, secure cookies and restricted logs for the packaged demo even in Development. Add tests that prove no developer stack or private configuration is exposed through ingress.

Document a Production configuration/hardening template and test that unsupported simulator deployment fails closed. Do not silently enable simulators in arbitrary Production environments. Real production payment/email adapters and public internet hosting remain separate scope/approval; no claims of complete production readiness follow from Docker packaging. Approval of this plan should explicitly include this local-demo boundary and the safe-error hardening needed for it.

## 5. Container packaging and Compose

Create multi-stage Dockerfiles for the six deployable hosts, with a shared, reviewed convention rather than a new application framework. Restore/build from solution references, run npm ci and verify the authentic pinned SignalR license during Web asset preparation, publish Release output and copy only runtime dependencies/assets. Test tools/fixtures and SDKs do not ship in application runtime layers. Keep SQL client globalization/crypto requirements until measured tests justify a smaller base.

Use reviewed official .NET 10 SDK/runtime images pinned to concrete versions/digests; preserve the supported SDK/target rather than introducing a major upgrade. Use a non-root application user, unprivileged HTTPS port, explicit writable mounts, dropped Linux capabilities and no Docker socket in app containers. Read-only root filesystems/tmpfs are applied where tested; persisted private mail/key paths get explicit ownership. Handle SIGTERM and bounded graceful shutdown without acknowledging uncommitted work. Microsoft documents non-root .NET images and unprivileged ports: [official .NET container guidance](https://learn.microsoft.com/dotnet/core/docker/).

Proposed files: src/<six-host>/Dockerfile (or clearly named equivalent), root .dockerignore, infra/compose/compose.yml with small Atomic/Distributed/diagnostics overrides, reviewed image manifest and non-secret configuration examples. Compose has stable persistent demo names and random acceptance names; never conflate them. Avoid relying on experimental Compose features.

Startup sequence: SQL health -> scoped provisioning -> owner migrations -> explicit seed/topology initialization -> application startup -> semantic readiness (actual catalog projection and protected owner capabilities) -> browser/demo admission. Basic startup ordering is not runtime recovery. Preserve SQL-backed admission during broker degradation; readiness must not cause a restart loop or remove a healthy durable-admission endpoint solely because asynchronous processing is delayed. [Docker startup-order guidance](https://docs.docker.com/compose/how-tos/startup-order/).

Keep broker/Redis runtime ACLs at least as strict as Phase 9, including cf:* and the provider's actual HMSET/UNLINK requirements. Single-node quorum queues are retained as a local demo, without an HA claim. Published SQL/Redis/Management ports are off by default, loopback-only when explicitly requested for diagnostics.

## 6. Configuration, TLS and persistent secrets

Add one narrow, standard configuration mechanism to consume mounted secret files before composition roots validate configuration, preferably built-in key-per-file support. Do not invent a cryptographic secret manager. Each service mounts only its SQL credential, required scoped machine keys/certificates and applicable user/hint keys. No SA/setup credentials in app containers, Docker build args/layers, committed examples, process arguments or telemetry.

Compose secrets are file mounts, not an encrypted vault; host filesystem ACLs and Docker-host access remain part of the trust boundary. Bootstrap the SQL image without echoing its initialization secret and remove setup credentials from normal app configuration. [Docker secrets documentation](https://docs.docker.com/compose/how-tos/use-secrets/) describes per-service file grants.

Generate persistent demo credentials once; reuse them across ordinary restarts. Acceptance credentials remain random/disposable. Validate distinct signing keys, issuer/audience/profile matching, missing/short/invalid keys and SQL configuration on startup. Keep current revocation behavior and document coordinated key rotation; do not promise seamless multi-key rollover that the code does not implement.

Generate private local CA/service certificates with SANs for actual Compose DNS and the selected localhost ingress name. Mount private material read-only and configure normal client trust; no global Node TLS bypass or certificate-accept-any callback. Document an explicit operator trust step for the demo CA; do not silently modify host trust stores. Encrypt SQL transport with a matching certificate in the packaged profile. Preserve the existing explicit LocalDB-only SQL certificate exception for Windows development; do not expand it to container deployment.

Persist owner-specific Data Protection key rings and necessary at-rest protectors. Private simulation files stay outside web roots on restricted volumes, with retention. Test reset delivery restart with the same key material and reject a mismatched/missing protector. Windows DPAPI-protected material is not assumed portable to Linux: container demo uses new isolated datasets/key rings; no live encrypted-job transfer is attempted. Web restart still requires login because its server tickets remain in memory. [ASP.NET Core Data Protection guidance](https://learn.microsoft.com/aspnet/core/security/data-protection/configuration/overview) explains persistent key-ring configuration.

## 7. SQL bootstrap, migrations and staged rollout

Use a reviewed SQL Server 17/2025 Developer Linux x64 image for the local/CI demo, matching the accepted LocalDB major family. Confirm license terms/CU/image availability and security before pinning. Microsoft lists Linux x64 support and minimum resources; ARM emulation is not silently treated as supported: [SQL container documentation](https://learn.microsoft.com/sql/linux/install-upgrade/quickstart-install-docker?view=sql-server-ver17).

Create separate runtime principals with access only to their owned database/schema and required operations; separate setup/migration privileges from runtime DML. Automated negative SQL checks must prove foreign SELECT/UPDATE/DDL is denied, not merely rely on connection names. The gateway has no SQL credential. Keep existing in-process shared pure Domain code; do not share DbContexts between services.

Produce versioned per-owner migration bundles or equivalent reviewed idempotent SQL plus release metadata, executed as explicit one-shot jobs. Runtime pods/containers do not race to apply migrations. Preserve migration history, real relational checks and existing initial-data semantics. No new business schema migration is currently planned; any necessary operational additions must be additive and justified.

Rollout: record accepted baseline -> build/test images -> fresh disposable deployment -> privilege/migration/seed/readiness checks -> full regressions -> persistent local demo -> restart/restore rehearsal -> release artifact review. Existing LocalDB databases and private mail remain untouched. This is packaging on new datasets, not a live ownership migration.

Rollback: stop admission if necessary, restore compatible prior images/configuration, retain all SQL receipts/Sagas/outbox/inbox, RabbitMQ volume and encryption material, then reconcile. No down migration, clearing a broker volume or routing accepted Distributed orders to Atomic. Destructive reset is a separately named operator action against a proven lab target, never a default cleanup step.

## 8. Portable fixtures and reproducible verification

Refactor only test infrastructure/configuration that assumes LocalDB/Windows. Keep existing test method/theory identities and assertions. Introduce an explicit test backend selection: Windows LocalDB default; isolated container SQL opt-in. Test fixtures receive server/authentication information only and always generate their own database names. Caller configuration cannot select a database for deletion. Verify intended owned container/server/run identity before creating/dropping fixture databases; preserve all owner-prefix/profile guards.

Use one SQL container for test-owned databases and real RabbitMQ/Redis fixtures. Do not replace concurrency, financial or messaging acceptance with in-memory storage. Make port checks, child-process launch, private file permissions and certificate handling OS-aware; retain tested Windows PowerShell5.1 behavior while supporting PowerShell7 in Linux CI. Continue exact typed process-exit gates, unique TRX names, namespace/counter/identity validation, and failure-preserving cleanup. Passing TAP or partial JSON cannot override process failure or missing gates.

Create scripts/verify-phase10.ps1 as the proposed consolidated entry point (not created in this planning turn). It should orchestrate audit/build/model/image checks, the 411-case/15-browser baseline under Windows mode and the portable real SQL/container profile, added packaging/security/recovery checks, resource observations, manifests and owned cleanup. Allow focused layers for diagnosis, with Phase10Complete=false on partial runs; full completion requires all mandatory layers, including Windows regression evidence. Avoid repeated complete runs during implementation.

Preserve tests of all original recruiter scenarios: normal purchase, last unit contention, failure release, duplicate requests/events, dependency interruption/recovery and admin analytics/order tracing. Add packaged equivalents and restart persistence checks rather than new fictitious demo endpoints. Use bounded condition polling and exact persisted balances, not arbitrary sleeps, broader timeouts or eventual assertions that accept an incorrect terminal state.

## 9. CI/CD architecture

| Job | Trigger/boundary | Required evidence |
|---|---|---|
| Windows compatibility | Pull request/push, hosted Windows | SDK restore/build/audits, unit and applicable HTTP/security/script checks, documented LocalDB/Visual Studio compatibility; do not label this a Docker/full acceptance job |
| Linux real integration and packaging | Pull request/push on an adequate x64 hosted runner | Container SQL plus real Redis/RabbitMQ, all 411 accepted .NET identities and 15 browsers, packaged route/TLS/permission/recovery checks, model alignment and images |
| Release artifact assembly | Trusted merge/tag after required jobs | Release binaries/images, digest/version manifest, migration artifacts, SBOM/license notices, sanitized test evidence and deployment/runbooks |
| Optional publication/deployment | Explicit trusted operator dispatch and protected environment | Reviewed immutable artifact, approval and rollback target; no automatic public deployment or untrusted-PR credentials |

Hosted Windows jobs are not assumed to have a Linux Docker daemon. Container integration belongs on Linux with explicit runner resource preflight. If a free hosted runner is too small, tune/sequentialize first and record the capacity failure; do not silently drop real tests or call subsets complete. A trusted manual self-hosted Windows run may supplement evidence, but untrusted PR code must never execute on the developer's privileged Docker machine. Hosted Linux parity work is part of this proposal, not a claim about current CI.

Use minimal GitHub token permissions (contents read by default), full commit-SHA action pins with reviewed updates, bounded jobs/concurrency, clean ephemeral fixture credentials, cache keys tied to SDK/lockfiles and no secrets in cached artifacts. Keep warnings-as-errors, all-level transitive NuGet audits, npm audits and image vulnerability scanning. No blanket warning/CVE ignores; resolve known runtime vulnerabilities or report a genuine blocker. [GitHub secure-use reference](https://docs.github.com/actions/reference/security/secure-use) supports least-privilege tokens and immutable action pinning.

PR checks never use deployment secrets or pull_request_target to execute untrusted code. Credentials generated during tests must be masked at creation as well as redacted structurally. Do not upload raw Playwright traces, private mail/key files, cookie-bearing HTTP logs or complete Compose configurations with resolved secrets as public artifacts. Publish sanitized summaries only; controlled debug artifacts have explicit privacy/retention. A default local build does not publish to a registry. Optional GHCR/release publication and any external deployment require a concrete review and explicit authorization.

## 10. Operational documentation and resource budget

Produce concise runbooks for clean install, Visual Studio startup, local Compose demo, profile selection, migration/seed, secret/certificate generation/rotation, health/capability interpretation, degraded dependencies, dead-letter/replay/reconciliation, backups/restores, release rollback and scoped teardown. Include troubleshooting of expired cookies/stamps, missing JWT config, empty TRX reports, Node exit handling, Redis ACL/provider commands and SQL latency evidence. No operational procedure should tell a reviewer to bypass TLS or delete financial state to fix a demo.

Rehearse a **quiesced local backup/restore** into a new uniquely owned project: pause admission, drain/reconcile or safely stop workers, capture owner SQL backups and matching broker/key material, restore to isolated volumes/principals, compare persisted order/stock/ledger/payment/refund/receipt invariants and resume replay. Preserve the source dataset and do not claim live distributed point-in-time recovery/RPO/RTO without separate measurement. Verify a prior compatible image rollback without losing committed operations.

Initial sizing proposal for measurement: one SQL engine about 3 GiB; RabbitMQ 768 MiB; Redis 256 MiB/max cache 128 MiB; app containers about 256 MiB each with per-host adjustment; optional diagnostics about 256 MiB. Target the full lab within an 8 GiB Docker VM budget, leaving host/Visual Studio headroom on 16 GB. These are starting caps, **not measured results**. Tune from actual Docker/process/resource and startup observations, preserve throughput/invariant tests, and avoid starting Atomic and Distributed demo graphs concurrently. Choose at most a small optional diagnostics backend suited to the enabled OTLP traces/metrics; do not ship the fixture TelemetryProbe as a production collector or add a mandatory large monitoring stack.

## 11. API documentation and portfolio readiness

Close the currently documented OpenAPI gap with a compatible audited .NET 10 generator and a local/protected interactive viewer if needed. Cover real request/response/problem/ownership/idempotency contracts, Atomic versus Distributed202 behavior and scoped internal contracts. Keep private/operational documentation inaccessible through public ingress; examples contain synthetic identifiers and no real tokens. This is delivery documentation, not a new business API framework.

Rewrite README around the final verified system: exact quickstarts, diagrams/ER and checkout sequence, trade-offs, run/test/deploy commands, limits and failure recovery. Select actual passed-run screenshots for repository presentation after reviewing privacy; retain original evidence privately and label seeded demonstration data honestly. Provide repeatable six-scenario recruiter demo scripts, generated synthetic data, expected persisted outcomes and safe reset instructions. Demo scripts must use real backend operations.

Conduct the original hiring rubric only after verification: C#/.NET: 15, architecture 15, business integrity 20, distributed reliability 15, security 10, testing 10, frontend 5, DevOps 5, documentation 5. Report an evidence-based score/100 and remaining weaknesses; do not guarantee a target score. Produce accurate resume bullets and implementation-specific interview Q&A, including why packaging is not HA, why key persistence differs from sessions and how a restore preserves idempotency.

## 12. Work packages, files and risks

| Package | Dependencies / relative size | Proposed deliverables |
|---|---|---|
| P10-A baseline/config portability | First; large | Confirm411/15 manifest, audit current gaps, portable SQL/port/process/cert fixture configuration with original identities |
| P10-B images/local profiles | A; medium-large | Six Dockerfiles, .dockerignore, profile Compose, pinned image/asset/license build |
| P10-C secure bootstrap/TLS/data | A/B; large | Mounted secrets, private cert/key volumes, per-owner SQL principals, migration/topology/seed jobs, sanitized LocalDemo errors |
| P10-D deterministic packaged tests | B/C; large | Real SQL/broker/Redis/API/browser identity parity, internal-route/permission denial, restart/backup/rollback/cleanup checks |
| P10-E CI/release preparation | A-D; medium-large | Windows and Linux workflows, least privilege/pins/audits/scans, sanitized artifact/SBOM/migration manifest |
| P10-F runbooks/demo/API docs | B-E; medium | Installation, operations, OpenAPI, real screenshots, recruiter scripts, Q&A |
| P10-G final acceptance/evaluation | All; medium | Consolidated reports, all baseline/new gates, honest score and resume bullets |

This is a substantial delivery phase; fixture portability, TLS and recoverable persistence are the larger work, not the Dockerfile syntax. Execute continuously after approval with focused builds/tests and saved checkpoints, then one comprehensive acceptance. External runner access, trust-store setup, registry publication, destructive operations or a genuine architecture change may require specific input; routine milestones do not require repeated approval.

Principal risks: cross-platform crypto and path behavior; runtime SQL privileges that are too narrow/broad; unsafe environment inheritance; secret exposure in test artifacts; consumer termination during commits; memory/I/O stalls; nonportable certificate/key backups; image/migration version mismatch; misleading Development-versus-Production claims. Mitigate each with explicit configuration, real negative/recovery tests and documented observed limitations. No new business-pattern refactor is justified solely to package the app.

## 13. Final Phase 10 acceptance criteria

1. All **411 accepted .NET identities** and **15 accepted browser identities** remain exactly once, passing, with zero skipped/failed baseline cases. Windows/LocalDB and new Linux/container SQL results are distinguished and both mandatory.
2. Clean-machine documented setup works on supported Windows/Visual Studio and Linux x64/Docker profiles with no embedded secrets or paid cloud dependency. Full resource use is observed within the declared development budget; unsupported environments fail clearly.
3. All six appropriate application images build/publish independently with correct Web assets/licenses, non-root runtime and no foreign persistence/build secrets. Audited packages/npm/images have no unresolved known runtime vulnerability gate failure or warning suppression.
4. Atomic remains default and independent; opt-in Distributed preserves separate datasets, SQL ownership and all financial/Saga/Outbox/Inbox/replay/compensation invariants. Database permission-denial tests prove the packaged boundary.
5. Fresh and repeat migrations/topology/seed are explicit, idempotent and preserve existing financial/history snapshots. Runtime users cannot migrate or modify another owner. Existing LocalDB data is not destructively moved/reset.
6. HTTPS/SAN/trust, signed scopes/roles/current-session/ownership, CSRF, private ingress denial, safe errors and log/trace/SignalR privacy pass real packaged HTTP/browser tests. Unsupported Production simulator configuration fails closed.
7. Graceful/abrupt restart, broker/cache/notification/collector interruption, durable replay, key persistence, retained Web restart-login semantics, quiesced restore and compatible-image rollback demonstrate correct persisted outcomes.
8. CI jobs and release artifacts are executed and linked as real evidence; no green subset is mislabeled complete. Publication/deployment uses explicit authorization and no untrusted privileged runner path.
9. Consolidated verification records versions/digests, model/migrations, unique identities/counters, actual typed process exits, audits/scans, browser/recovery evidence and exact owned cleanup. Any missing/error/unknown/cleanup-failed gate keeps Phase 10 incomplete.
10. README/runbooks/OpenAPI/diagrams/screenshots/recruiter scenarios are reproducible; final score, limitations, resume bullets and interview answers derive only from implemented verified functionality.

## Approval boundary

Review this scope, particularly **local-demo simulation boundaries, portable real-SQL CI, per-owner SQL/TLS/key provisioning and the non-destructive recovery rehearsal**. After explicit approval, implement these work packages. This planning turn creates no Dockerfile, CI workflow, migration, verifier or deployment. It does not publish images, install certificates or alter databases. Phase 9 is complete; Phase 10 implementation awaits approval.
