# Deployment and database architecture

Six independently published hosts retain the Phase 9 business architecture. One SQL Server process reduces memory use; separate databases and runtime principals enforce ownership. Atomic and Distributed Core datasets are separate. Packaging is single-node and does not claim high availability or horizontal session support.

```mermaid
flowchart LR
    Browser -->|loopback HTTPS 7443| Gateway[YARP Gateway]
    Gateway -->|HTTPS| Web[MVC Web]
    Gateway -->|HTTPS JWT API routes| Core[Core API / Ordering]
    Web -->|HTTPS scoped user requests| Core
    Core --> CoreDB[(Core owned SQL)]
    Core -. SQL-fenced reads only .-> Redis[Redis TLS / cf ACL]
    Core <-->|AMQPS outbox / inbox| Rabbit[RabbitMQ durable quorum queues]
    Rabbit <--> Inventory[Inventory API]
    Rabbit <--> Payments[Simulated Payments API]
    Inventory --> InventoryDB[(Inventory SQL)]
    Payments --> PaymentDB[(Payments SQL)]
    Core -->|HTTPS scoped delivery| Notices[Simulated Notifications Worker]
    Notices --> NoticeDB[(Notifications SQL)]
    Notices -. HTTPS empty refresh hints .-> Web
    Web -. SignalR refresh hint .-> Browser
```

The four database boxes use one SQL engine in the demonstration. Atomic omits Inventory/Payments/RabbitMQ and uses its existing local transaction rules. Redis is disposable and cannot authorize stock or money changes. SQL, broker, Data Protection, TLS/secrets and private simulation files are durable volumes. Optional OTLP exporters remain supported with the existing endpoint/privacy validation; there is no mandatory telemetry backend or shipped fixture collector in this deployment.

```mermaid
sequenceDiagram
    participant Browser
    participant Web
    participant Ordering
    participant Broker
    participant Inventory
    participant Payments
    participant Notifications
    Browser->>Web: CSRF-protected checkout with retained operation identity
    Web->>Ordering: Customer JWT, cart version and quote
    Ordering->>Ordering: Persist order/Saga/outbox in SQL transaction
    Ordering-->>Web: 202 accepted + operation location (Distributed)
    Ordering->>Broker: Confirmed durable reserve/authorize commands
    Broker->>Inventory: Reserve once, persist receipt and reply
    Broker->>Payments: Simulated authorization, persist receipt and reply
    Inventory-->>Broker: Durable outcome
    Payments-->>Broker: Durable outcome
    Broker->>Ordering: Inbox deduplication and Saga progress
    Ordering->>Ordering: Commit outcome and notice intent
    Ordering->>Notifications: Scoped idempotent delivery
    Notifications->>Notifications: Persist job and private simulated mail
    Notifications-->>Web: Empty refresh hint
    Browser->>Web: Read durable status
```

This sequence summarizes several existing operations; it does not imply payment capture can occur before the Saga authorizes it. Timeout/uncertain completion retains durable identities. Failure drives explicit compensation and reconciliation, not a distributed SQL transaction or a new idempotency identity.

## SQL ownership

| Runtime principal | Demo database | Owned data |
|---|---|---|
| cf_atomic | CommerceFlowDemoAtomic | Identity/roles, catalog, carts, orders/snapshots/history, atomic inventory/payments/refunds, receipts/audit, notice intents |
| cf_ordering | CommerceFlowDistributedDemo | Identity/catalog/carts/orders, ordering Sagas/facts/projections, operation receipts, outbox/inbox, notice intents |
| cf_inventory | CommerceFlowInventoryDemo | inventory.Stock, Reservations, Movements, ReservationFences and its messaging receipts |
| cf_payments | CommerceFlowPaymentsDemo | payments.Processes, Payments, Refunds and its messaging receipts |
| cf_notifications | CommerceFlowNotificationsDemo | notifications.DeliveryJobs/DeliveryAudit, durable commerce notices/read state/audit |

Foreign keys apply inside an owner's database; cross-service IDs are contracts and receipts, not cross-database foreign keys. SQL check constraints, unique identities, row versions and locking enforce local invariants. Runtime DML is confined to the owned database; DDL and migration-history mutation require the explicit operator. No business schema change is introduced by Phase 10.

```mermaid
erDiagram
    CUSTOMER ||--o{ ORDER : owns
    ORDER ||--|{ ORDER_LINE_SNAPSHOT : contains
    ORDER ||--o{ ORDER_HISTORY : records
    ORDER ||--o| CHECKOUT_SAGA : coordinates
    CHECKOUT_SAGA ||--o{ OPERATION_RECEIPT : retains
    STOCK ||--o{ INVENTORY_RESERVATION : reserves
    STOCK ||--o{ INVENTORY_MOVEMENT : reconciles
    PAYMENT_PROCESS ||--o| CAPTURE_RECEIPT : captures
    CAPTURE_RECEIPT ||--o| REFUND_RECEIPT : refunds
    NOTIFICATION_JOB ||--o{ NOTIFICATION_AUDIT : records
```

The ER diagram is a logical domain overview, not a claim of foreign keys across services. See EF configurations/migrations for exact physical tables and constraints.

Tradeoffs: one SQL process and one broker node fit a local PC but share failure domains; quorum queues on one node provide durable local behavior, not HA. Persisted Data Protection keys preserve encrypted work but do not persist the in-memory Web ticket store. Generated local CA material simplifies correct DNS/TLS in a lab but is not a managed production PKI. Runtime DML covers the whole owned database rather than per-table procedures; service boundaries remain independently enforced. Real payment/mail adapters, public hosting, a persistent session store and capacity testing remain outside this accepted local-demo boundary.
