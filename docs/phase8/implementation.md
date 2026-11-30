# Phase 8 implementation and reliability

Status: **COMPLETE**, verified ordinary-PowerShell run 6d3868b99c724528a8fcfecb88378cc4: 361 .NET cases and 12 browser acceptance cases passed. See [completion evidence and limits](completion.md). No production deployment is claimed.

## Projects and ownership
The solution now contains 22 projects. Messaging holds the shared SQL delivery primitives and depends on Contracts. Transport.RabbitMQ contains only the concrete broker adapter/hosted worker. Inventory and Payments each have Application, Infrastructure and API projects. BrokerTests runs real owned SQL databases and a real RabbitMQ fixture; BrokerSetup provisions topology with an explicit setup credential.

```mermaid
flowchart LR
  Browser --> MVC[Web: protected browser session]
  MVC --> API[Commerce API: catalog, cart, orders, SQL Saga]
  API --> Core[(Distributed core database)]
  API <-->|outbox / inbox| Rabbit[RabbitMQ quorum queues]
  Rabbit <--> Inventory[Inventory API and consumer]
  Rabbit <--> Payments[Payments API and consumer]
  Inventory --> Stock[(Inventory database)]
  Payments --> Money[(Payments database)]
  API -->|scoped HTTPS: status, management, reconciliation| Inventory
  API -->|scoped HTTPS: status, replay, reconciliation| Payments
```

The core context retains Atomic mappings for compatibility, but Distributed guards refuse legacy stock/payment rows and its mutation routes never use those mappings. Participant models map only their own business schema and local messaging schema. Product creation adds a provisioning outbox command; only Inventory creates stock. Availability and revenue in core are projections with revision fences, never checkout authority.

## Durable checkout sequence
```mermaid
sequenceDiagram
  participant C as Customer/MVC
  participant O as Ordering + owned SQL
  participant Q as RabbitMQ
  participant I as Inventory + owned SQL
  participant P as Payments + owned SQL
  C->>O: Checkout(key, cart version, quote, shipping)
  O->>O: Snapshot + Saga + receipt + reserve outbox; consume cart; COMMIT
  O-->>C: 202 Accepted + stable order location
  O->>Q: ReserveInventory (mandatory, confirmed)
  Q->>I: Reserve all lines atomically
  I->>I: Ledger + receipt + inbox + result outbox; COMMIT
  I->>Q: InventoryReserved
  Q->>O: AwaitingPayment
  C->>O: Explicit simulated payment intent(key)
  O->>Q: AuthorizePayment / SettlePayment
  Q->>P: Persist authorization (no charge)
  P->>Q: PaymentAuthorized
  Q->>O: Request CommitInventory
  O->>Q: CommitInventory
  Q->>I: Capture live reservation
  I->>Q: InventoryCommitted
  Q->>O: Request CapturePayment
  O->>Q: CapturePayment
  Q->>P: One capture + immutable payment
  P->>Q: PaymentCompleted + versioned financial evidence
  Q->>O: Confirm order + committed OrderConfirmed fact
  O-->>C: Owner-scoped status becomes Confirmed
```

OrderCreated, OrderConfirmed, OrderCancelled, OrderFailed and OrderRefunded have an actual order-fact consumer/projection. PaymentCancelled carries the authoritative captured/refunded totals; refunded terminal state requires both equal the order amount. These names intentionally combine the simulator's cancellation/refund outcome in one financial result rather than claiming a separate unimplemented RefundCompleted consumer.

Internal phases: Reserving -> AwaitingPayment -> Authorizing -> PaymentPending (optional explicit settlement) -> CommittingStock -> Capturing -> Confirmed. Failure/deadline/cancel/refund enters Compensating; only both durable participant acknowledgements produce Failed/Cancelled/Refunded. Confirmed -> Processing -> Shipped -> Delivered is administrator-only. Refund is full and only before fulfillment. Public order history uses the existing validated Order transitions; Saga phases do not bypass it.

## Delivery and recovery
- Every envelope is V1, size bounded, producer/route validated and allowlisted. Numeric enum values are append-only. MessageId identifies a transport envelope; order/operation/kind and immutable agreement hash identify a business effect.
- Consumer transaction takes an inbox identity lock and order lock, applies owned effects and result outbox, completes inbox, commits, then ACKs. SQL failure before a durable retry handoff closes the broker consumer connection, leaving unacknowledged delivery available for redelivery.
- Outbox claims use SQL leases; mandatory confirmed publications alone can mark PublishedAtUtc. A crash after confirmation replays the original envelope after lease expiry. Empty routes/nacks remain pending. There is no exactly-once delivery claim.
- Persisted consumer retry delays: 100 ms, 300 ms, 5 s, 30 s and 120 s; sixth failed attempt quarantines. Retry generation and failure count survive host restart. Dispatch lease and retry eligibility are separate, so claiming work does not make its delivery ineligible.
- Valid quarantined work is confirmed into the owner's bounded error queue. SQL remains the durable recovery authority even after diagnostic queue TTL (one day). Malformed/source-conflicting content retains a hash and safe error code, not an unsafe replay payload.
- An administrator supplies a reason through CSRF-protected MVC and authorized API. Replay increments a durable retry generation and retains the original message/business IDs. Repair first. A changed payload is not replay.
- Maintenance runs independently of broker connectivity. Each order gets its own transaction and failure isolation. Inventory expires live reservations locally. Ordering sends compensation for elapsed Saga deadlines and periodically reconciles Compensating orders using scoped owned HTTP evidence; network calls occur outside the core SQL transaction and operation generation is rechecked afterward.
- At 10,000 unpublished core outbox rows, new checkout/payment admissions fail explicitly; compensation remains available. Queues reject publications when full rather than silently dropping work. Outbox/retry leases are 30 seconds and can safely duplicate under slow operation.

Saga default deadline is ten minutes. Operators can configure Commerce:ReservationLifetime between thirty seconds and ten minutes; the deadline is persisted per order and clients cannot override it. Real browser expiry uses a two-minute fixture deadline, not a test-only production clock hook. Existing Atomic deadlines are unchanged.

## HTTP and MVC
Distributed routes use /api/v2/commerce. Accepted checkout/payment/cancellation/refund returns a stable 202 receipt and Location. Resending the same actor-scoped key/body replays the original receipt even after the cart is consumed. Changed content conflicts. GET is customer-owned; administrators use separate protected routes. Legacy Atomic mutation/report routes are fenced in Distributed; v2 routes are fenced in Atomic.

MVC encrypts uncertain financial/checkout commands with a user-specific Data Protection purpose and expiry. Recovery can resend only the original allowlisted typed request; CSRF is required. No browser token is placed in HTML/localStorage. Status polling is bounded and falls back to manual refresh; pending acceptance never renders as successful payment. Administrator stock edits go through the authoritative service with real version tokens and operation keys. Product/category/variant management stays with Catalog; its initial-stock operation becomes asynchronous provisioning.

Distributed browser cookies, antiforgery cookie and Data Protection application name are isolated from Atomic. Existing Atomic cookie names/session behavior are retained. Existing Local/Remote password recovery stays independent. Key persistence/session behavior is not redesigned in this phase.

## Operational boundaries
One RabbitMQ container, one SQL Server/LocalDB engine and independently owned databases avoid multiple SQL containers. Broker fixture limits are 1.5 CPU and 768 MiB, with two Erlang schedulers. Runtime users cannot create topology or publish as another owner. Protected readiness checks SQL migrations and the worker's current broker connection; liveness remains process-only. The final resource sample is an observation, not a peak-memory benchmark or HA claim.

The single-node local broker is not highly available. Payments is Development simulation only and never handles card data. Lists currently show the latest 100 orders/stock/movements/quarantined rows; scale testing, retention/archival policy, production principal provisioning, external gateways and full telemetry export remain explicit limitations. Do not prune inbox/receipts independently of replay guarantees.
