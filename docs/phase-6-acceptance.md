# Phase 6 acceptance
**Status: COMPLETE.** Inspected final acceptance run 55a6137a17ca476391ac99ccf7b1a39b, completed 2026-11-26T02:49:10.3773701Z: 254/254 .NET cases, 2/2 focused variant checks and 4/4 real browser journeys passed; zero failures/skips. All 208 prior .NET identities and both original browser identities retained. Build/model/migrations/smokes and saved NuGet/npm audits passed. All mandatory evidence below is satisfied. See phase-6-completion.md. Phase 7 remains proposal-only.

| Requirement | Mandatory evidence |
|---|---|
| Preserve Phases 1–5 | Every accepted Phase 5 .NET test identity passes exactly once; both accepted browser case IDs retained |
| Many buyers / no overselling | Phase6ReliabilitySqlTests fanout (8/12 buyers, capacities 1/3), all independent connections synchronized at stock-command boundary; exact winners/carts/stock/reservation/ledger checks |
| Overlapping carts | Reverse line order across buyers; one complete multi-line order, no partial reservation |
| Admin contention | Stock correction, price update and retirement racing checkout; no stale purchase price, negative stock or invalid ledger |
| Financial races | Customer/admin refund and fulfillment arbitration; one permitted terminal effect, preserved owner and unique refund/return |
| Deadline races | Settlement/expiry just before/at/after deadline; customer/admin cancellation vs expiry |
| Bounded expiry | Concurrent workers, bounded committed counts, new service instances drain persisted deadlines |
| Failed expiry isolation | Scoped movement-write fault rolls back one candidate, logs order ID, allows healthy candidate; recovery after fault removal |
| Cancellation | Held order lock + cancellation rolls back, then original payment succeeds; worker shutdown cancels active operation |
| Transaction rollback | Receipt failures during settlement/cancel/refund leave complete snapshots unchanged; same-command replay commits once |
| Durable replay | Two actual API hosts share one receipt; restart recovers checkout/payment using original keys; changed payload and foreign owner rejected |
| Actual ambiguous response | MVC -> real API -> SQL commits, test transport loses financial response; original form replays without duplicate movement/receipt |
| Error classification | Actual held SQL order lock produces retryable HTTP 409; stale/business conflicts require review and return safe metadata |
| HTTP/MVC recovery | Original key/body preserved across timeout, malformed JSON and service errors; explicit retry; no overposted owner/amount |
| Worker behavior | Controlled timer proves failed batch waits until next tick, recovers and shuts down cleanly |
| Unit invariants | Deterministic mixed reservation outcomes preserve conserved stock, ledger sums and terminal replay |
| Real browser | Existing desktop/mobile cases plus last-unit competition/release/retry and stale-price review/payment/refund; real SQL/API, no route mocks |
| Security and build | Full build/model/migrations/smokes; fresh eight-project NuGet and browser npm audits; zero failed/skipped cases |

## Final verifier
Run only the consolidated command:

```powershell
& .\scripts\verify-phase6.ps1
```

Expected source discovery: **254 .NET cases**: 208 preserved + 46 new (3 unit, 18 HTTP/worker/error, 25 real SQL/HTTP/MVC). New class counts: Phase6ReliabilitySqlTests 19; Phase6ReplayHttpSqlTests 6; Phase6FinancialRecoveryHttpTests 12; Phase6ExpiryWorkerTests 2; Phase6ProblemDetailsTests 4; Phase6InvariantTests 3. The script requires these classes/counts, at least 254 passing cases and exact baseline identity preservation. Browser acceptance requires all four specific case IDs, no missing baseline.

Use actual SQL Server LocalDB with Integrated Authentication. No in-memory/SQLite substitution or audit suppression. New reliability tests use one internally generated database per test instance to isolate expiry scans and injected faults; existing fixtures remain intact. Cleanup never selects an operator database.

Final artifacts: unique artifacts/phase6/acceptance-*/test-results/*.trx, vulnerabilities.json, migrations.sql, verification.json; unique browser-* with npm audit, browser-verification.json, logs and five genuine screenshots. artifacts/phase6/verification.json is written only on complete success. A failed-attempt.json records the stopped stage; an older success must never be mistaken for a later failed attempt.

During development use focused tests. Final verification runs the entire suite once after source is ready. If sandbox SQL/network/browser execution is blocked, document exact failures and leave Phase6Complete=false for ordinary-PowerShell acceptance. Do not mark complete from source/build/discovery alone.

## Historical fixes and final disposition
Earlier attempts exposed an outdated 302 ownership-denial assertion and a corrupted Unicode option-label selector. Tests were corrected/strengthened without weakening backend ownership, data consistency or browser assertions. Sandbox failures and intermediate failed runs remain historical artifacts. The inspected final acceptance above supersedes all earlier pending states. No Phase 7 code changes have begun.