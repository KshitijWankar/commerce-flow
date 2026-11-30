# ADR 0007: Reliability hardening inside the modular monolith
Date: 2026-11-25. Status: accepted and verified in Phase 6 on 2026-11-26.

## Context
Phase 5 verified 208 .NET cases and two browser journeys. Local transaction/idempotency foundations exist. Phase 6 broadens concurrency/fault evidence before service extraction.

## Decision
Preserve SQL authority, aggregate rules, transaction-owned application/stock locks, optimistic versions and durable atomic command receipts. Add deterministic SQL synchronization and scoped test faults rather than production fault endpoints or new infrastructure.

Isolate expiry errors per candidate transaction and log the failed order; count only commits. Retain cancellation propagation, bounded scan/cadence and payment-side deadline enforcement. Persisted deadlines support API/service restart; no new scheduler/queue is introduced.

Preserve original typed financial commands after uncertain responses. Offer explicit replay/current-order inspection; no automatic new-key financial retry. Add compatible safe Problem Details metadata distinguishing contention from review-required conflicts. Session/auth/CSRF/ownership semantics remain.

## Consequences
Focused tests cover actual persisted effects, not only returned statuses. Multiple hosts/restarts prove receipts are not memory deduplication. New MVC/SQL tests discard a committed response only in test transport. Browser tickets remain single-host. Persistent expiry failures are visible but require remediation; a batch wholly occupied by failures does not promise unlimited fairness. Full ledger loading/receipt retention remain documented limits.

No schema/package change is justified by this increment. No distributed exactly-once guarantee, performance claim or service-extraction readiness is inferred solely from green tests. Final Phase 6 completion requires full regression, audits and real browser/SQL evidence.

## Accepted validation
Inspected final run 55a6137a17ca476391ac99ccf7b1a39b: 254/254 .NET, two focused selector checks and four actual browser journeys passed, zero failures/skips; all 208 prior case identities and both original browser identities retained. Build/model/migrations/smokes and saved NuGet/npm audits passed. See phase-6-completion.md for exact artifacts and limits. Phase 7 remains proposal-only.
