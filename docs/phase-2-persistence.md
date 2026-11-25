# Phase 2 persistence — verified implementation

Status: COMPLETE. See [acceptance evidence](phase-2-acceptance.md) for the inspected normal-terminal reports: all eight projects built, migration 20261125103358_InitialPersistence applied, LocalDB reachable, development seed completed, 66 tests passed and both HTTP smoke checks passed.

## Structure and C# concepts
Domain uses private setters, validated constructors, immutable price/address snapshots and read-only collections to protect rules. Explicit UTC timestamps keep expiry tests deterministic. Infrastructure supplies a typed DbContext, nine IEntityTypeConfiguration implementations and an IDesignTimeDbContextFactory for EF tooling. API is the DI composition root.

Backing fields preserve aggregate collection ownership during EF materialization. Owned shipping values are columns of Orders. OrderItems and history are separate dependent tables with restrictive FKs. Monetary values use decimal(18,2); merchandise totals derive from lines. Queries that need order totals must load/project lines rather than reading an unloaded aggregate.

No generic CRUD repository wraps DbContext. A narrow SqlInventoryReservations service owns a meaningful transactional operation. Each call uses an independent context from IDbContextFactory, ensuring tracked state does not leak across requests.

## Integrity and concurrency
SQL CHECK constraints enforce stock/quantity/status/currency/delta/UTC rules; unique indexes protect slugs, SKU, order numbers, order lines, reservation pairs and ledger operations. rowversion detects stale writes.

A reserve transaction loads stock with parameterized UPDLOCK/ROWLOCK SQL and the ledger required by domain rules. It checks availability, invokes domain Reserve, tracks the reservation, and saves counters/reservation/movement together. It commits only after successful save. Insufficient stock returns false; optimistic concurrency failure rolls back and returns false. Other SQL errors surface rather than being mislabeled as insufficient stock.

Update locks serialize competing modifications of a stock row. ROWLOCK is only a hint. The original conditional UPDATE proposal was refined to preserve domain accounting instead of duplicating arithmetic SQL. All-line checkout and deterministic multi-row lock order are still later work.

## Seeding and configuration
DevelopmentCatalogSeeder is explicitly invoked after migrations, never silently on normal API startup. Stable IDs insert missing demo catalog/stock records and preserve edited prices/counters. It assumes exclusive development setup.

EF provider/Design/tool versions align at 10.0.15. Default Development/tooling connection uses (localdb)\MSSQLLocalDB, database CommerceFlow, Windows Integrated Authentication and encrypted local certificate trust. Production requires explicit secure configuration. No passwords/tokens are committed.

## Repeat verification
In ordinary Windows PowerShell at the repository root:

    & .\scripts\verify-phase2.ps1

The existing script verifies the current solution: audited restore, full transitive scan, build, migration SQL/application, explicit Development seeding, all tests and live smoke checks. Reports are under artifacts/phase2. SQL fixtures create/drop only internally generated CommerceFlowTests_<GUID> databases and apply migrations; EnsureCreated is not used.

## Proven limits
Real SQL tests passed for last-unit contention, stale-write/FK rollback, reservation terminal actions/replay, historical snapshots, constraints, seed preservation and ledger reconciliation. These are selected correctness scenarios, not exhaustive concurrency, load or distributed guarantees.

Full ledger loading is a deliberate development limitation. Larger history requires persisted operation keys/append operations without loading unbounded history. No customer ownership/payment validation, multi-line checkout, durable request deduplication, outbox or messaging is claimed yet.

## Interview questions
- Why rowversion as well as locks? Locks coordinate the reserve path; rowversion catches stale tracked updates through other paths.
- Why a database transaction? In-memory mutations do not make counter/reservation/ledger writes durable together.
- Why decimal and snapshots? Decimal enforces the chosen money precision; snapshots preserve the purchase contract after catalog changes.
- Why real SQL? In-memory providers cannot prove SQL Server lock/rowversion/constraint/rollback semantics.
- Why not microservices now? Verified local invariants and ownership are prerequisites; extracting services introduces failure and compensation states.

