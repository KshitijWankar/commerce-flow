# Roadmap

| Phase | State / exit deliverable |
|---|---|
| 1 | COMPLETE: requirements, architecture/schema proposal, solution and runnable hosts |
| 2 | COMPLETE: domain/EF/migration/seed; 66 verified tests including ten SQL cases |
| 3 | COMPLETE: catalog/Identity/JWT/authorization/management/recovery; 110 verified tests |
| 4 | COMPLETE, 156 verified tests: persistent carts, atomic checkout/snapshots/reservations, idempotent simulator payments, failure/expiry, cancellation/refund and ownership |
| 5 | Pending: responsive MVC customer/admin journeys and error/empty/loading states |
| 6 | Pending: broaden measured concurrency/fault scenarios and harden proven rules; essential cart/expiry/idempotency tests already accompany Phase 4 |
| 7 | Pending: extract justified modules with independent data ownership |
| 8 | Pending: RabbitMQ, durable Saga, outbox/inbox, retries/replay |
| 9 | Pending: Redis/YARP/notifications/SignalR/Serilog/OpenTelemetry and fault tests |
| 10 | Pending: Docker/Compose/CI/E2E demos/screenshots/scored portfolio review |

Tests/docs accompany every phase. User authorized the Phase 3 -> Phase 4 transition after its inspected completion reports. Phase 4 acceptance is verified. Phase 5 requires user approval. See phase-4-acceptance.md.

## Learning sequence
Phase 1 establishes compile-time boundaries, nullable C#, DI, hosts and repeatable checks. Phase 2 builds encapsulated aggregates, lifecycle, EF backing-field configuration, transactions/rowversions, constraints and relational testing. Phase 3 adds established Identity/security rather than custom password/token protocols. Phase 4 teaches business orchestration, snapshotting, concurrency/idempotency and recovery before introducing distribution.

Phase-specific implementation details, files and interview Q&A are in phase-2-persistence.md, phase-3-completion.md and phase-4-commerce.md. Every technology must address an observed problem; extraction is not automatic.

## Interview questions
- Why dependency inversion? Application defines required capabilities; Infrastructure implements them and API composes them.
- Why no generic repository? EF already provides change tracking/unit of work; a CRUD wrapper hides useful queries/transactions.
- Why no microservices yet? Network failures add states; first demonstrate local business invariants and ownership.
- Why separate Contracts and Domain? Wire compatibility and business invariants change for different reasons.
- Does rowversion alone prevent overselling? It can reject competing stale updates, but all lines/reservations/ledger must share a transaction and contention strategy.
- Why SQL tests? Relational constraints, locking, rollback and generated SQL cannot be proved by an in-memory provider.


