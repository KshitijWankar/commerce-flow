# Current verified test baseline

Current accepted baseline: **411 .NET cases and 15 browser acceptance cases**, zero failures/skips, all 361/12 Phase 8 identities preserved. Reviewed Phase 9 run 0bd4fee4d7e444b2a217a1e0dcce2674; [evidence](phase9/completion.md). The following phase-specific notes describe how the strategy developed; final acceptance supersedes historical pending checkpoints. [Phase 10 portable/packaged testing](phase-10-plan.md) is proposed only.


Phase 8 is COMPLETE. Run 6d3868b99c724528a8fcfecb88378cc4 passed **361/361 .NET cases** (109 unit, 230 integration, 18 real broker/SQL, four broker-fixture contracts), zero failures/skips; all 295 prior and 357 pre-fix identities are present exactly once. All **12 browser acceptance cases** passed (seven baseline plus five Distributed); six supplemental transport/polling contracts passed. Full build/model/migration/publication/audit/smoke/cleanup gates also passed. [Evidence](phase8/completion.md).

Phase 9 must preserve all 361 .NET and 12 browser identities, not merely their totals. Its proposed real Redis/SQL, YARP, notification/hub, export/privacy and dependency-failure coverage is in [the approval plan](phase-9-plan.md). No new implementation/tests were added during this documentation-only completion review. Earlier phase strategies below describe their historical introduction; completion evidence above supersedes their pending status.

# Testing strategy and evidence

## Accepted results
- Phase 2: 66 passed (54 unit, ten SQL Server, two HTTP), zero failures/skips.
- Phase 3 final: 110 passed (63 unit, 28 SQL Server, 19 HTTP), zero failures/skips. Reviewed latest verification.json and referenced TRX reports, including all six completion SQL scenarios. Build/migrations/smokes and saved all-project transitive audit passed.
- Phase 4 final: 156 executed/passed (75 unit, 58 SQL Server, 23 HTTP), zero failures/skips. Inspected verification.json and both TRX files in artifacts/phase4/commerce-tests-ca2f9150eb974e4789f2ffd25e482e07; all original 110 cases matched as Passed. All 29 SQL commerce cases and the real Identity/HTTP/SQL journey passed.
- Earlier sandbox checks passed 98 selected non-SQL cases but failed SQL fixture setup/cleanup (50/0x89c50118). These historical failures are superseded for acceptance by the inspected successful normal-terminal run; they are never relabelled as passing.
- Phase 4 build/migration/model/seed/smokes passed. Inspected saved online NuGet.org direct/transitive audit across all eight projects: no known vulnerabilities reported. The earlier sandbox socket failure remains a historical blocked attempt.

## Method
Pure C# tests verify domain invariants/lifecycle. Real Kestrel HTTP tests verify routing, validation, JWT middleware and policies. SQL tests create internally named isolated LocalDB databases, apply real migrations and use independent contexts/connections; cleanup verifies exact database identity. No EF in-memory or SQLite substitute is used for relational/concurrency claims.

Race tests synchronize starts without sleeps, then assert a single winner and reconcile ledger sums with all stock counters. Idempotency is tested under concurrent identical requests, changed payloads, different keys and reused keys on another order. Fault injection triggers in the generated test database reject receipt writes and prove business changes/cart/history/capture roll back together; finally removes each trigger. Upgrade tests stage old schema/data before applying the current migrations.

TimeProvider controls expiry at the exact deadline. SQL tests assert pending settlement, failure release, cancellation/refund/fulfillment rules, ownership, zero totals and frozen snapshots. Both current state and counts/ledger are checked; a returned HTTP status alone cannot prove financial correctness.

## Repeatable Phase 4 verification
Run scripts/verify-phase4.ps1 in ordinary PowerShell. It uses .local/packages, restores/audits, builds, checks model/migration alignment, applies the additive migration, seeds, runs ALL tests and both smoke checks. Gates require every original 110 test case, all commerce test classes and critical concurrency/recovery scenarios to actually pass. Unique run directories avoid stale TRX mixing.

The full acceptance checklist is phase-4-acceptance.md. Discovery proves case retention only. Failure before assertions is a blocked environment check, not a successful scenario. Keep warnings-as-errors and NuGetAudit enabled, with no NU1902/NU1903 suppression.

Phase 5 adds MVC/SQL customer/admin journeys, version-conflict and actor/owner assertions, HTTP authorization/CSRF tests and two real Edge/Chromium browser workflows. The single scripts/verify-phase5.ps1 command executes all C# tests (at least 208, no skips/failures), preserves every accepted 172-case identity, audits both dependency graphs and runs desktop/mobile HTTPS acceptance on a generated SQL database. The browser fixture captures actual screenshots, tests Secure cookies and account revocation, and uses no route mocks. See phase-5-acceptance.md. Phase 5 final accepted result is 208/208 .NET and 2/2 browser cases. Phase 6 adds 46 .NET cases and two browser cases, preserving all accepted identities. The final scripts/verify-phase6.ps1 requires at least 254 passing .NET cases, all four browser cases, zero failures/skips, model/build/smokes and fresh audits. Final Phase 6 verification passed 254/254 .NET cases (86 unit, 168 integration), both focused selector tests and all four real browser journeys, with zero failures/skips and clean saved audits. All 208 prior identities were retained; see phase-6-completion.md.

Messaging duplicate delivery/crash/outbox/Saga recovery and Redis invalidation/outage are now verified in Phases 8-9. Packaged SQL/CI/recovery parity remains Phase 10 proposal work. Coverage/throughput/load claims require measured artifacts.




Phase 7 acceptance preserved all 254 .NET identities, two selector tests and four browser case identities, and add independently owned delivery-service security/SQL/replay/restart tests. The earlier Phase 6 completion review was documentation-only.

## Phase 7 verified test strategy
The new service uses NotificationSqlFixture-generated databases with real migrations, isolated private mail/key folders and exact cleanup guards. NotificationPersistenceSqlTests cover encrypted acceptance, duplicate contention, concurrent claims, transactional audit faults, external-file/completion ambiguity, retries/expiry and lease cancellation recovery. NotificationContractSqlTests exercise authorized HTTP/status/migrations; RemoteRecoverySqlTests uses real HTTPS with a fixture-only pinned generated certificate, actual Identity and two owned SQL databases. No product TLS bypass or in-memory relational substitute.

All 254 baseline identities and six browser checks remain. Verified Phase 7 count is 295 (41 new, including the MVC rate-budget regression); browser adds one Remote-profile recovery journey. Local focused tests use controlled HTTP faults for transport behavior and real filesystem tests for privacy/idempotency. The full verify-phase7.ps1 audits the expanded solution, publishes independently and runs all cases. Source discovery and selected successes are not full acceptance; phase-7-progress.md records actual evidence.

## Phase 7 final acceptance
Ordinary-PowerShell run ed606703aaec46809c7c87cf3dd93a20 passed all 295 .NET cases and all seven browser checks, with zero failures/skips and clean twelve-project NuGet/npm audits. The completion document links actual TRX, owned migration, independent publication and browser reports. Earlier source-discovery/focused checks are historical; they are not substituted for this final run. Phase 8's SQL/RabbitMQ/process-restart matrix subsequently passed final acceptance; see phase8/completion.md.


## Phase 8 acceptance
Phase 8 is verified complete: 361 .NET and 12 browser acceptance cases. The verified Atomic behavior remains the default. See [implementation and protocol](phase8/implementation.md), [ADR 0009](adr/0009-distributed-commerce-saga.md), [owned database/local profile migration](phase8/local-development.md), [required verification evidence](phase8/acceptance.md) and [actual progress](phase8/progress.md). Use the actual final reports in phase8/completion.md; source changes and isolated checks alone are not acceptance.

## Phase 9 acceptance additions

[Phase 9 acceptance](phase9/acceptance.md) adds actual SQL/Redis invalidation, stale-fill fencing and outage recovery; notification ownership, dedup and rollback/replay; scoped HTTP/hub authorization; actual YARP HTTPS transport; bounded read-policy/privacy assertions; and real gateway/hint/notification-process/Redis/broker/collector browser recovery. Narrow transport/cleanup adapters test policy mechanics and do not replace real storage or broker gates. The consolidated verifier requires all baseline identities and zero skipped cases. Final ordinary-PowerShell acceptance passed 411 .NET cases and 15 browser journeys, including all 361 prior .NET/12 browser identities. The new fixtures/operational checks run against actual SQL/Redis/RabbitMQ; narrow policy adapters are supplemental, not storage substitutes.

## Phase 10 proposal acceptance boundary

[Baseline manifest](phase10/baseline-test-identities.json) captures all 411/15 accepted identities exactly. Proposed checks preserve those identities in Windows LocalDB and portable Linux/container SQL, add real database-principal denial/TLS/image/persistence/restart/restore/CI checks, and retain security audits, typed process exits and safe cleanup. No Phase 10 test, fixture refactor or workflow has been implemented in this planning turn. Focused modes must never mark full acceptance or omit baseline cases silently.
