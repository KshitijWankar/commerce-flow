# Order lifecycle

```mermaid
stateDiagram-v2
    [*] --> Pending
    Pending --> InventoryReserved
    Pending --> Failed
    Pending --> Cancelled
    InventoryReserved --> PaymentPending
    InventoryReserved --> Failed
    InventoryReserved --> Cancelled
    PaymentPending --> Confirmed
    PaymentPending --> Failed
    PaymentPending --> Cancelled
    Confirmed --> Processing
    Confirmed --> Refunded
    Processing --> Shipped
    Shipped --> Delivered
    Delivered --> Refunded
```

Order.CanTransition implements this pure graph. TransitionTo enforces monotonic UTC timestamps and appends history with actor/reason/correlation. The original full transition-pair unit matrix remains intact.

## Phase 4 application evidence
- Checkout reserves every line atomically before persisting InventoryReserved -> PaymentPending; Pending is a recorded initial history entry.
- Stock/price/cart validation failure rejects checkout entirely: no failed order/cart consumption is committed.
- Payment success requires all matching live reservations, captures stock and confirms in one SQL transaction.
- Payment decline or reservation expiry releases stock and records Failed. Expiry and money operations share the per-order SQL lock.
- Unpaid cancellation releases stock and becomes Cancelled. Confirmed cancellation performs a full refund, returns captured stock and becomes Refunded.
- Administrator fulfillment accepts only Process/Ship/Deliver transitions after confirmation.
- Cancelled/Failed/Refunded are terminal; exact command replay returns its original receipt.

The graph's Delivered -> Refunded edge is reserved for future accepted physical returns. Current application APIs reject all refunds/cancellations at Processing/Shipped/Delivered because no return evidence/workflow exists. A graph edge alone is not financial authorization.

Snapshots/history persisted in Phase 2 were SQL-verified. Phase 4 payment/ownership/financial preconditions and stock/cancellation/refund races passed the accepted normal-terminal SQL run; see phase-4-acceptance.md. Domain history ordering uses UTC then target state for tied timestamps; the current acyclic graph increases state ordinal on every allowed edge. A future graph permitting loops requires an explicit sequence.

Distributed Saga compensation/retries/outbox are later phases and do not replace the current local transaction.



## Administrator financial authority (Phase 5)
Administrator forms expose only existing permitted fulfillment/cancellation/refund use cases. They cannot set arbitrary payment states. Explicit admin scope bypasses only the customer-owner lookup, retaining locking, lifecycle/reservation checks, unique payment/refund constraints and durable replay. Order/refund ownership stays with the customer; history/audit and captured-stock return movements record the administrator. Unpaid release movements retain their original order/reservation linkage; cancellation history/audit identify the actor. New final SQL/browser assertions are pending; see phase-5-acceptance.md.
