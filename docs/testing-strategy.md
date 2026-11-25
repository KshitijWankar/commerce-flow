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

Phase 5 adds MVC/SQL customer/admin journeys, version-conflict and actor/owner assertions, HTTP authorization/CSRF tests and two real Edge/Chromium browser workflows. The single scripts/verify-phase5.ps1 command executes all C# tests (at least 208, no skips/failures), preserves every accepted 172-case identity, audits both dependency graphs and runs desktop/mobile HTTPS acceptance on a generated SQL database. The browser fixture captures actual screenshots, tests Secure cookies and account revocation, and uses no route mocks. See phase-5-acceptance.md. Current accepted milestone is 172/172; new full SQL/browser execution remains pending.

Future tests include messaging duplicate delivery/crash/outbox/Saga recovery and Redis invalidation/outage. Coverage/throughput/load claims require measured artifacts.



