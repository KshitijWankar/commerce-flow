# Database design

SQL Server with module schemas, GUID keys, UTC datetimeoffset, bounded strings, decimal(18,2) money, INR currency, restrictive historical deletes and optimistic rowversions. Actual migrations are preserved and additive.

| Migration | State |
|---|---|
| 20261125103358_InitialPersistence | Applied/verified Phase 2 |
| 20261125112119_IdentityAndAdministration | Applied/verified Phase 3 |
| 20261125113158_Phase3Completion | Applied/verified Phase 3, including existing-row upgrade |
| 20261125121601_Phase4Commerce | Applied/verified Phase 4, including existing-order/reservation/ledger upgrade |
| 20261125162629_Phase5Administration | Applied/verified Phase 5; signed available adjustment CHECK |
| 20261125170009_Phase5ProductImages | Applied/verified Phase 5; optional product artwork relation |

## Current model
```mermaid
erDiagram
    Users ||--o| ShoppingCarts : "logical owner"
    Users ||--o{ Orders : "logical customer"
    Categories ||--o{ Products : groups
    Products ||--o{ ProductVariants : offers
    Products ||--o| ProductImages : illustrates
    ProductVariants ||--o| InventoryItems : stocks
    ShoppingCarts ||--o{ CartItems : contains
    ProductVariants ||--o{ CartItems : references
    Orders ||--|{ OrderItems : snapshots
    Orders ||--|{ OrderStatusHistory : records
    Orders ||--o{ InventoryReservations : requests
    InventoryItems ||--o{ InventoryReservations : reserves
    InventoryItems ||--o{ InventoryMovements : records
    InventoryReservations ||--o{ InventoryMovements : links
    Orders ||--o| Payments : settles
    Payments ||--o| Refunds : refunds
    Orders ||--o{ CommerceOperations : receipts
```

Identity framework tables (Users, Roles, UserRoles, claims/logins/tokens) reside in identity. Administration.AuditLogs records actor/resource/action/time/correlation without credentials. Customer/actor IDs are logical cross-module references, preserving existing Phase 2 records; there is no Identity FK or automatic historic backfill. Account hard deletion is not exposed. Diagram logical ownership edges do not imply SQL FKs.

| Schema/table | Main constraints |
|---|---|
| catalog.Categories/Products/ProductVariants | Unique slugs/SKU; category/product FKs; nonnegative prices; soft retirement; rowversions |
| inventory.InventoryItems | Unique VariantId FK; nonnegative available/reserved/sold/threshold; rowversion |
| inventory.InventoryReservations | Order/stock FKs; unique (OrderId, InventoryItemId); positive quantity; Active/Captured/Released/Expired/Returned; deadline/status index and rowversion |
| inventory.InventoryMovements | Stock/reservation/order FKs; signed movement-shape checks; one opening balance; unique (stock,reservation,kind); actor/reason for receipt/return |
| ordering.Orders/OrderItems/OrderStatusHistory | Unique order number; owner/time index; versioned lifecycle; immutable SKU/name/price/quantity and owned address snapshot; actor/reason/correlation/time history |
| cart.ShoppingCarts | Unique logical CustomerId; rowversion; UTC/expiry check; one reusable cart per owner |
| cart.CartItems | Cart cascade FK, variant restrict FK; unique (CartId,VariantId); quantity 1..1000 |
| payments.Payments | Unique OrderId FK; amount >=0; INR; valid state/completion/UTC; rowversion |
| payments.Refunds | Unique PaymentId FK and OrderId FK; full nonnegative refund; reason/UTC |
| reliability.CommerceOperations | Unique (CustomerId,Operation,Key); case-sensitive key; request hash/original result/UTC; OrderId restrict FK |

Totals derive from immutable order lines, not the current catalog. Zero-total orders are supported. No tax/discount/shipping-fee calculation yet. Refund equality/cross-row ownership/eligibility are validated transactionally; SQL CHECK constraints cannot enforce arbitrary cross-table sums.

## Concurrency
Stock transactions acquire UPDLOCK stock rows in stable stock-ID order, reuse domain reservation/ledger logic and save rowversion-guarded changes once. Phase 4 adds transaction-owned cart/command/order application locks for missing-row creation, duplicate operations and lifecycle arbitration. CHECK/unique constraints defend shape and duplicates. Checkout freezes offer rows through shared HOLDLOCK reads and rechecks stock; cache is never authoritative.

Return is distinct from release: captured quantity moves Sold -> Available and reservation becomes Returned. Old rows/enums/migrations are preserved; the Phase 4 migration expands CHECK constraints and creates five new tables. Do not downgrade a populated return model to older checks; no automatic destructive downgrade is part of verification.

catalog.ProductImages has ProductId PK/restrict FK and a bounded AssetKey CHECK whitelist (product/keyboard/hub/headphones). Missing legacy rows use local fallback artwork. Edits participate in the product's rowversion-guarded save; no mandatory new product columns alter old upgrade inserts.

Adjusted movement kind is appended as value 7; existing values remain unchanged. Its delta must be nonzero available-only, no reservation/order, with actor and bounded reason. Counter nonnegativity and domain overflow checks still apply. Admin receipts use the existing CommerceOperations.CustomerId principal column for the authenticated actor and admin-prefixed operation namespaces; Order/Refund ownership stays with the purchaser. This column name is historical, not an Identity FK.

Saved account addresses, notifications and outbox/processed-message tables are future work. CommerceOperations is a synchronous command receipt, not a messaging outbox. See phase-4-commerce.md and phase-5-administration.md.



Phase 6 adds no schema/package change. Existing deadlines, rowversions, ledger constraints and operation uniqueness support the new failure/concurrency scenarios. Final verification still checks model alignment and existing-data migrations.

## Phase 7 verified service-owned database
NotificationDbContext owns the separate CommerceFlowNotifications database on the same local SQL engine. It contains notifications.DeliveryJobs and DeliveryAudit plus its own migrations history. No Identity/commerce entity or cross-database FK is referenced. NotificationDatabase.Validate rejects a commerce database name; architecture/DI/publication tests enforce project/runtime ownership. Local development shares a Windows identity; deployment needs distinct principals.

Migration 20261126030733_NotificationDelivery is additive to the new database only. DeliveryJobs has a GUID key, client owner, canonical SHA-256 fingerprint, encrypted nullable credential payload, correlation, UTC deadline/schedule, bounded state/attempt counters, lease ID/until, safe error code and required rowversion. State/lease/payload/UTC CHECKs and due/lease/expiry indexes defend shape and claiming. DeliveryAudit has a restrictive FK to its own job and safe event/attempt/UTC only. Terminal job states erase payload; safe metadata remains for replay/history. No commerce migration/model change.

```mermaid
erDiagram
    DeliveryJobs ||--o{ DeliveryAudit : records
    DeliveryJobs {
        guid Id PK
        string ClientId
        string Fingerprint
        string ProtectedPayload
        int State
        int Attempts
        datetimeoffset ExpiresAtUtc
        datetimeoffset NextAttemptAtUtc
        guid LeaseId
        datetimeoffset LeaseUntilUtc
        binary RowVersion
    }
```


## Phase 8 owned persistence
Phase 8 is **verified complete**: 361 .NET tests and 12 browser acceptance cases passed, including real SQL/RabbitMQ/restart gates. Atomic remains the default. See [completion evidence](phase8/completion.md), [implementation](phase8/implementation.md), [ADR 0009](adr/0009-distributed-commerce-saga.md), [owned migration/local profiles](phase8/local-development.md) and [acceptance](phase8/acceptance.md). [Phase 9](phase-9-plan.md) awaits approval; no cache/gateway/expanded telemetry implementation is claimed.

## Phase 9 verified additions

Final Phase 9 run 0bd4fee4d7e444b2a217a1e0dcce2674 passed four owner EF model-alignment/idempotent-script gates and real SQL application. Core migration 20261127083000_Phase9CacheAndNotificationIntents adds the transactionally maintained catalog generation and source notice intents; Notifications migration 20261127080726_Phase9CommerceNotices adds owned notices/read markers/audit. [Tables/contracts](phase9/database-and-contracts.md), [evidence](phase9/completion.md). No cross-owner FK/direct write is introduced. Phase 10 proposes separate runtime SQL principals and packaged migration jobs on new container datasets; no new schema migration or live data cutover has been executed.
