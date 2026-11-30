# Phase 6 verified completion
Date: 2026-11-26. **Phase 6 COMPLETE. Phase 7 has not started and awaits approval.**

## Inspected acceptance evidence
Accepted run: 55a6137a17ca476391ac99ccf7b1a39b, completed 2026-11-26T02:49:10.3773701Z.
- artifacts/phase6/verification.json and matching acceptance-55a6137a17ca476391ac99ccf7b1a39b/verification.json: Phase6Complete=true.
- Both referenced TRX files: **254/254 passed** (86 unit, 168 integration), zero failures/skips.
- All **208 Phase 5 case identities** matched; all six Phase 6 test classes have their required counts: 3 invariant, 19 reliability SQL, 6 replay/HTTP/SQL, 12 recovery HTTP, 2 worker and 4 Problem Details.
- **2/2 focused variant browser regressions** passed as reported by the operator and enforced by verify-browser.ps1 before commerce execution; the final run has no separate selector-results JSON.
- **4/4 real Edge commerce journeys** passed: existing customer/admin workflow and mobile journey, plus last-unit/release/retry and stale-price review. All four case IDs are in browser-a301c2802a404246bbe7f9022f557d2e/browser-verification.json; both original browser identities retained.
- Five actual nonempty screenshots, public catalog/option diagnostic and empty host error logs inspected in that browser directory.
- NuGet audit JSON covers all eight projects with no problems/logs/vulnerable packages; npm audit reports total vulnerabilities=0.
- Build, model/migration application and API/Web smokes passed the verifier's gates. Idempotent migration SQL exists. No new Phase 6 schema was needed.
- Browser completion at 02:49:05.530Z precedes the matching final summary; success is published only after the full script and fixture cleanup succeed.

The earlier sandbox failures, obsolete 302 ownership expectation and corrupted Unicode selector are historical failed attempts. They are superseded by the accepted full run, never relabelled as passing.

## Delivered behavior and architectural decisions
Existing SQL transactions, stable stock locks, rowversions, owner checks, snapshots, lifecycle and atomic receipts remain authoritative. Tests now synchronize 8/12 independent buyers at the stock-lock boundary, test overlapping carts/admin contention/financial races, reconcile persisted counters/active reservations/ledger and inject transactional write faults.

Expiry isolates failed selected candidates in individual transactions, logs their IDs, counts commits only and preserves cancellation/bounded scheduling. Financial recovery preserves the original typed command/key after uncertain responses; retry is explicit. Non-retryable ownership denial is 404 without a replay form. Compatible Problem Details distinguishes contention from review-required conflicts.

Real MVC/API/SQL tests discard a committed financial response and verify replay produces one receipt/effect. Multiple application hosts and host restart exercise persisted receipt recovery. Tests rebuild application hosts within the test process; they do not establish OS-crash or remote-provider recovery.

Browser selection uses persisted variant GUIDs, exact label/price/enabled assertions and real catalog-response comparison. Unicode separator escaping avoids Windows code-page corruption. No sleeps, weaker assertions, skip switches, security suppression or new infrastructure were introduced.

## Practical limits
The simulator processes no funds/cards. Refunds remain full and pre-fulfillment. Web restart ends in-process sessions. Persistent expiry failures require remediation; no unlimited backlog fairness guarantee. Full ledger loading/receipt retention still need a measured growth policy. The audits are snapshots of this run; no future-vulnerability guarantee, coverage percentage, throughput or production deployment is claimed.

## Interview explanations
- **Why locks and versions?** Locks coordinate competing transactional decisions; rowversions reject stale writes. Multi-line effects still need a transaction.
- **Why reconcile a ledger?** A correct HTTP response alone does not prove all persisted counters and reservations agree.
- **Why same-key recovery?** A lost response can follow a commit. Atomic receipts return the original result without repeating effects.
- **Why distinguish contention?** Stale price/version and invalid lifecycle require review; indiscriminate automatic retries can repeat invalid intent.
- **Why isolate expiry failures?** One rollback should not stop healthy candidates in the selected batch; failures remain visible.
- **Why test the browser separately?** HTTP tests do not establish actual Secure-cookie transport, dropdown selection, navigation or mobile behavior.
- **What changes at extraction?** Cross-service calls cannot join the current SQL transaction. Data ownership, service authentication and recovery protocols must become explicit.

See phase-6-acceptance.md for requirement mapping and ADR 0007 for the decision. The current eight-project modular monolith remains intact. Phase 7 is proposal-only: phase-7-plan.md.
