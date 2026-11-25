# Phase 2: domain foundation — historical increments

Phase 2 is now verified complete; see phase-2-acceptance.md. Counts/blockers below describe earlier increments and are superseded by the accepted 66-test SQL run.

## What and why
Business rules now live in Domain independently of ASP.NET, EF and SQL. This lets us exercise invalid inputs, immutable order lines and reservation state changes before exposing a checkout API. Persistence remains blocked; this is not a completed checkout feature.

## Implemented files
- Domain/Common/Guard.cs: nonempty IDs, bounded trimmed strings, UTC timestamps, exact decimal(18,2) prices.
- Domain/Catalog/ProductVariant.cs: validated identity/SKU/name, price updates, soft deletion and INR pricing.
- Domain/Ordering/OrderItem.cs: immutable SKU/name/unit-price snapshot and bounded quantity.
- Domain/Ordering/OrderStatus.cs and Order.cs: lifecycle graph, read-only line/history collections, transition history, monotonic UTC time.
- Domain/Inventory/InventoryItem.cs and InventoryReservation.cs: available/reserved/sold accounting, bounded reservation lifetime, capture/release/expiry.
- API/ApiHost.cs: reusable host composition for real HTTP integration tests.
- UnitTests/CommerceRulesTests.cs: snapshots, invalid inputs/lifecycle, stock accounting, expiry and replay behavior.
- IntegrationTests/HealthTests.cs: actual Kestrel listener on an OS-assigned port, with guaranteed shutdown.

Paths above are relative to src/CommerceFlow.* or tests/CommerceFlow.*. Test csproj files use cached xUnit 2.8.1, VS runner 2.8.1 and Test SDK 17.10.0; the unavailable coverage collector and MVC.Testing dependency were removed. No runtime framework downgrade was made.

## Important rules and C# concepts
Private setters prevent callers from setting stock/order status arbitrarily. A snapshot copies scalar values, not a reference to the current variant price. IReadOnlyList plus AsReadOnly prevents ordinary callers from mutating aggregate collections. Explicit timestamps make tests deterministic; application use cases will supply TimeProvider.GetUtcNow().

The switch expression specifies allowed edges. It does not prove authorization, payment capture or inventory availability. Future application use cases must verify those preconditions and persist transitions/history atomically.

Currency is currently INR only. Prices must already have at most two decimal places; inputs are rejected rather than silently rounded. Line totals use exact decimal multiplication by an integer; aggregate total must fit decimal(18,2). Taxes, discounts, shipping and their rounding policy are deferred to checkout; order total currently means merchandise subtotal only. Cart quantities must merge by variant; order lines reject duplicates.

Reservation IDs and expiry are validated before decrementing stock. Capture and expiry disagree at exactly the deadline in one defined way: capture rejects, expiry releases. A successful repeated capture/release returns false without repeating its effect. Capture after release and release after capture reject. These guarantees apply to the same loaded domain state. They are NOT database idempotency or thread safety; independent processes need transactions, unique keys and guarded SQL writes.

## Verification on 2026-11-25
- Offline restore from installed NuGet cache: succeeded for all eight projects.
- Full solution build: zero warnings/errors.
- xUnit: 22 unit + 2 HTTP integration = 24 passed, 0 failed/skipped.
- Live API and Web smoke checks: passed.
- TRX reports written under artifacts/test-results (ignored by Git).
- SQL provider restore probe: NU1101, Microsoft.EntityFrameworkCore.SqlServer absent from local cache.
- NuGet HTTPS connection: failed; Docker daemon pipe: access denied; no SQL Server engine observed.

Offline restore used --source C:\Users\kshit\.nuget\packages and -p:NuGetAudit=false for that invocation only. The machine-specific source is not committed as NuGet.Config. Dependency vulnerability scanning still needs online access.

## Remaining Phase 2 acceptance
Category/Product, shipping snapshots and history metadata are now implemented and tested. Establish accessible SQL Server; restore mutually compatible EF Core SQL Server/Design/tool packages; add DbContext/configurations, constraints, rowversion, generated migrations and development seeder. Prove migrations and SQL persistence with integration tests. No migration is hand-fabricated, and no alternative provider substitutes for SQL Server.

Stock movement ledger, multi-line atomic reservations and application orchestration follow alongside checkout. Payments/refunds, Identity, notifications/outbox and cart tables arrive with their owning use cases; the full proposed ERD is not an implementation inventory.

The SQL Server provider is required by Microsoft's provider setup instructions:
https://learn.microsoft.com/en-us/ef/core/providers/sql-server/
The planned rowversion concurrency token follows:
https://learn.microsoft.com/en-us/ef/core/modeling/concurrency

## Interview questions
1. Why decimal instead of double? Decimal avoids binary floating-point representation errors for these two-decimal prices; explicit precision/range/currency policy still matters.
2. Why snapshot prices? The contract agreed at purchase must survive subsequent catalog changes.
3. Does a private setter make stock safe concurrently? No. Separate requests load independent objects; database atomicity/concurrency controls arbitrate them.
4. Why can a transition method not confirm payment correctness? It knows only lifecycle state; the use case coordinates authoritative payment and stock evidence.
5. Why avoid wall-clock calls inside entities? Explicit UTC timestamps make expiry boundaries and failure tests reproducible.
6. Why not declare SQL tests passed using EF InMemory? It does not reproduce SQL Server locking, transactions, constraints or rowversion behavior.


## Second domain increment
Category/Product now validate IDs, bounded names and lowercase ASCII slugs. Renaming preserves permalinks; soft deletion preserves identity. SQL must enforce slug/SKU uniqueness.

ShippingAddress is immutable to callers and copied into each order. Input lines are also copied, assigning per-order line IDs. OrderNumber is CF- plus the full uppercase GUID (35 characters); database uniqueness still needs enforcement.

OrderStatusChange now has its own ID, bounded actor and correlation ID. Initial actor is customer:<GUID>; default transition actor is system:ordering. Application use cases must provide trusted identity/request correlation, never arbitrary client-supplied labels. Invalid metadata is rejected before state/history changes. Order ID is a correlation fallback, not distributed tracing.

New/modified: Catalog/Category.cs, Product.cs, Common/Guard.cs; Ordering/ShippingAddress.cs, OrderStatusChange.cs, Order.cs, OrderItem.cs; UnitTests/CatalogAndOrderSnapshotTests.cs and existing order tests.

Current evidence supersedes the earlier count: full solution build passes with zero warnings/errors; 41 tests pass (39 unit, two HTTP integration), zero failed/skipped. Persistence drafts (.cs.txt) are uncompiled. Missing Microsoft.Extensions 10.0.7 dependencies also prevent EF Relational restore. No broken EF dependency remains.

LocalDB is installed (MSSQLLocalDB), correcting the earlier engine assessment. Its configuration registry is inaccessible and sqlcmd connection fails in this session. See scripts/prepare-phase2-prerequisites.ps1 for a normal-terminal prerequisite check; it has not succeeded here.

Additional interview Q&A:
- Why copy immutable objects for EF ownership? Separate aggregates need distinct ownership/persistence identity; sharing an owned instance or line ID can break tracking and foreign keys.
- Does an actor label enforce authorization? No. Authenticated use cases enforce permissions and supply audit metadata.
- Why leave mappings as drafts? Dependencies prevent compilation and SQL checks; runnable code must not depend on unverified persistence.



## Inventory ledger increment

Implemented inventory movements for OpeningBalance, Reserved, Captured, Released and Expired. Each entry has immutable caller-visible properties, signed available/reserved/sold deltas, UTC timestamp, stock ID and (where applicable) reservation/order IDs. An explicit stock creation timestamp replaces an implicit opening balance with no date.

InventoryItem applies a validated movement and updates counters in one domain method. Arithmetic uses checked operations and rejects negative results. Rejected input/deadlines/stock changes append nothing. Reservation capture/release/expiry append only on successful state change; repeated terminal requests add no entry. Reusing a reservation ID is rejected against the loaded ledger before another decrement.

This is a ledger alongside current state, NOT event sourcing. SQL must persist counter, reservation and movement changes atomically. A domain list is neither durable deduplication nor a concurrency mechanism.

Files: Domain/Inventory/InventoryMovement.cs, InventoryItem.cs, InventoryReservation.cs; UnitTests/InventoryLedgerTests.cs and existing stock fixtures. Draft mappings/seeder were updated for movement relationships and explicit timestamps but remain uncompiled .cs.txt files.

Verified: full solution build, zero warnings/errors; 56 tests passed (54 unit, two HTTP integration), zero failed/skipped. New tests cover opening balances, mixed reservation outcomes reconciled after every action, replay, failed mutations, maximum int stock and unrepresentable deadlines. They use long sums for ledger reconciliation so test arithmetic cannot overflow silently.

Loading policy before persistence: the current aggregate retains its full ledger; duplicate-reservation checks require the ledger to be loaded. Do not use partial ledger loading without revisiting this policy. At larger volume the transaction layer should append separate immutable movement rows and rely on database operation keys instead of hydrating unbounded history. No scale claim is made.

Interview Q&A:
- Why both counters and a ledger? Counters support current availability; deltas explain how it changed and allow reconciliation.
- Is this event sourcing? No. Current counters are stored state; the ledger is an accounting/audit record, not an event replay infrastructure.
- What makes updates atomic? Only a future SQL transaction can make them durable together; a domain method alone cannot.
- Why preserve separate Released and Expired kinds? Both restore stock, but the reason matters for diagnosis and reservation policy.


