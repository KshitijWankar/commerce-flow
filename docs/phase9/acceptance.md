# Phase 9 acceptance

Status: **COMPLETE**. All required gates passed in ordinary-PowerShell run **0bd4fee4d7e444b2a217a1e0dcce2674**, completed **2026-11-27T15:09:30.2244677+00:00**. [Detailed completion/evidence](completion.md). Original reports remain unchanged; no sandbox execution is implied.

| Gate | Verified evidence (all passed) |
|---|---|
| Regression | All 361 accepted .NET identities exactly once and passing; all 12 accepted browser identities preserved; zero failures/skips |
| Full source | Audited restore, warnings-as-errors build of all 25 projects; real current NuGet transitive and browser npm audits without known vulnerabilities |
| EF/data ownership | Four models aligned, idempotent migration scripts, forward migrations on real SQL; independent service publications exclude foreign persistence |
| Redis/SQL | Actual ACL Redis, TTL/malformed entry handling, cross-instance generation invalidation, held stale fill, SQL rollback/synchronous SaveChanges, cart owner/version separation, SQL price revalidation and actual Redis stop/restart fallback |
| Notifications | Real SQL concurrent dedup/conflict, owner/read isolation, independent admin markers, transactional audit rollback, source rollback, threshold rearming, durable mail replay/exhaustion/versioned audit and private stable files |
| Security/HTTP | Scoped machine tokens, no cookie/bearer confusion, CSRF, current account/roles, hidden foreign reads, SignalR origin/scope/current-session checks; actual YARP HTTPS transport tests |
| Resilience/privacy | Safe reads only, bounded dependency circuit and recovery; structured-log and export redaction assertions; actual six-host OTLP trace/span/metric presence and secret-canary absence |
| Real browser | All baseline seven and Distributed five; three additional gateway journeys: confirmation/live empty hints/owner/CSRF, actual notification process restart, Redis/broker/collector interruption and recovery |
| Existing distributed guarantees | All existing real SQL/broker Saga/financial/contention/compensation/reconciliation/replay/restart and ACL checks remain passing |
| Operations | API/Web smokes, bounded resource observations, exact owned Docker/process/database/vhost cleanup; cleanup failure cannot create a passing summary or mask primary errors |

Verified **411/411 .NET cases** (122 unit, 258 integration, 31 broker/fixture) and **15/15 browser cases**, zero failed/skipped. Every 361 accepted Phase 8 .NET identity and 12 browser identities appears exactly once. Build.log reports zero warnings/errors; 25-project transitive NuGet and npm audits have no known vulnerabilities. Actual Node exit 0 is known; six-host OTLP/privacy/restart and owned cleanup evidence passed.

The accepted identity roster for future changes is [411/15 baseline](../phase10/baseline-test-identities.json). Run scripts/verify-phase9.ps1 to reproduce the complete profile; focused modes are diagnostic and never constitute a new full-phase acceptance. Preserve original assertions, actual SQL/Redis/RabbitMQ fixtures, owner/financial guards, known process exit requirements and exact cleanup. Passing TAP/JSON cannot substitute for a failed process or missing gate.

Earlier failures (historical restore, license, schema/fixture/ACL, evidence parsing, standalone JWT and Process.ExitCode) remain documented in [progress](progress.md), [failure investigation](failure-analysis-7efed1b8.md) and private original artifacts. They do not describe the final current state. No fabricated coverage, benchmark, HA or production-deployment claims follow from this acceptance. Phase 10 remains a [proposal](../phase-10-plan.md) awaiting approval.
