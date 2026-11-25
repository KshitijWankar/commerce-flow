# Database design

SQL Server with module schemas, GUID keys, UTC datetimeoffset, bounded strings, decimal(18,2) money, INR currency, restrictive historical deletes and optimistic rowversions. Actual migrations are preserved and additive.

| Migration | State |
|---|---|
| 20261125103358_InitialPersistence | Applied/verified Phase 2 |
| 20261125112119_IdentityAndAdministration | Applied/verified Phase 3 |
| 20261125113158_Phase3Completion | Applied/verified Phase 3, including existing-row upgrade |
| 20261125121601_Phase4Commerce | Applied/verified Phase 4, including existing-order/reservation/ledger upgrade |
| 20261125162629_Phase5Administration | Generated/reviewed; expands movement CHECK for signed available adjustments; final application pending |
| 20261125170009_Phase5ProductImages | Generated/reviewed; optional product artwork relation; final application pending |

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


