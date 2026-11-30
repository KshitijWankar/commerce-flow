# Roadmap

| Phase | State / exit deliverable |
|---|---|
| 1 | COMPLETE: requirements, architecture/schema proposal, solution and runnable hosts |
| 2 | COMPLETE: domain/EF/migration/seed; 66 verified tests including ten SQL cases |
| 3 | COMPLETE: catalog/Identity/JWT/authorization/management/recovery; 110 verified tests |
| 4 | COMPLETE, 156 verified tests: persistent carts, atomic checkout/snapshots/reservations, idempotent simulator payments, failure/expiry, cancellation/refund and ownership |
| 5 | COMPLETE: 208 verified .NET cases, two real browser cases, complete responsive customer/admin journeys |
| 6 | COMPLETE: 254 verified .NET cases, two focused browser checks and four real browser journeys; concurrency/expiry/idempotency/recovery hardening |
| 7 | COMPLETE: 295 .NET cases, seven browser checks, independent Notifications.Worker/SQL, HTTPS replay/restart and clean twelve-project audits |
| 8 | COMPLETE: 361 .NET cases, 12 browser cases, owned Inventory/Payments, opt-in Saga/outbox/inbox, real SQL/broker recovery and cleanup |
| 9 | COMPLETE:411 .NET/15 browser cases; SQL-authoritative Redis, optional YARP, durable notices/SignalR, Serilog/OTel, health/resilience and recovery/privacy gates |
| 10 | PROPOSAL PREPARED, awaiting explicit approval: Docker/Compose, portable SQL CI, deployment/security/operations, reproducible demos and scored portfolio review; see phase-10-plan.md |

Tests/docs accompany every phase. Phases 1-9 are verified complete; Phase 9 ordinary-PowerShell evidence was inspected on 2026-11-27 (phase9/completion.md). Phase 10 implementation requires explicit approval of phase-10-plan.md.

## Learning sequence
Phase 1 establishes compile-time boundaries, nullable C#, DI, hosts and repeatable checks. Phase 2 builds encapsulated aggregates, lifecycle, EF backing-field configuration, transactions/rowversions, constraints and relational testing. Phase 3 adds established Identity/security rather than custom password/token protocols. Phase 4 teaches business orchestration, snapshotting, concurrency/idempotency and recovery before introducing distribution.

Phase-specific implementation details, files and interview Q&A are in phase-2-persistence.md, phase-3-completion.md and phase-4-commerce.md. Every technology must address an observed problem; extraction is not automatic.

## Interview questions
- Why dependency inversion? Application defines required capabilities; Infrastructure implements them and API composes them.
- Why no generic repository? EF already provides change tracking/unit of work; a CRUD wrapper hides useful queries/transactions.
- Why start with a modular monolith? Network failures add states; first demonstrate local business invariants and ownership.
- Why separate Contracts and Domain? Wire compatibility and business invariants change for different reasons.
- Does rowversion alone prevent overselling? It can reject competing stale updates, but all lines/reservations/ledger must share a transaction and contention strategy.
- Why SQL tests? Relational constraints, locking, rollback and generated SQL cannot be proved by an in-memory provider.



## Current handoff

[Phase 9 completion](phase9/completion.md) verifies 411/411 .NET and 15/15 browser acceptance cases in run 0bd4fee4d7e444b2a217a1e0dcce2674, with all prior identities and required gates. [Phase 10 proposal](phase-10-plan.md) covers the original final delivery roadmap; [accepted baseline manifest](phase10/baseline-test-identities.json) records all 411/15 identities. Approval is required before implementation, publishing or deployment.
