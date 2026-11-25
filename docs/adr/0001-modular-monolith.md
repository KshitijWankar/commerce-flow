# ADR 0001: Modular monolith first
Status: Accepted.
Context: learn/prove reliable checkout on a 16 GB Windows machine.
Decision: inward layer references, explicit module ownership, one SQL database/context initially, API-client MVC frontend. Direct use cases and narrowly scoped ports; no generic repository or mediator package without need.
Consequence: simple transactions/debugging, shared release/failure boundary. Extract Notifications first when useful; extract Inventory/Payments only with stable contracts, tests, outbox, idempotency and ownership. Technology count is not portfolio quality.

