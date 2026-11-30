# ADR 0009: Optional distributed commerce with owned SQL and explicit coordination

Status: accepted 2026-11-26; **runtime acceptance verified 2026-11-27**. See [Phase 8 completion](../phase8/completion.md).

## Context and decision
Atomic checkout is a verified SQL transaction. Independent inventory and payment processes cannot share that transaction without losing their ownership boundary. Keep Atomic as the default, and introduce Distributed against a separately named, fresh dataset. Identity/catalog/cart/order snapshots and the Saga remain in the Commerce API. Inventory owns stock, reservations and movements; Payments owns authorizations, captures and refunds. Each owns its migrations, SQL messaging tables and deployment output. Shared Domain code is packaged independently; it does not grant shared database access.

Use RabbitMQ.Client 7.3.0 with a small explicit transport and the framework-free CheckoutProcess. Persist the Saga and commands in the same core transaction. Participant effects, business receipts, inbox completion and result outbox commit in that participant's transaction. There is no cross-service SQL transaction, table access, join or foreign key. The existing notification HTTPS profile is independent and unchanged.

Authorization precedes stock commit; capture follows successful stock commit. This removes the normal need to charge before learning whether a reservation can commit. A failure still requires compensation: cancel/release/return inventory and cancel/refund money, then acknowledge both before declaring a terminal failed/cancelled/refunded order. External real payment-provider guarantees are outside this simulator.

## Consequences
- Delivery is at least once. A publisher confirmation does not mean a consumer committed. SQL success before broker acknowledgement, or confirmation before local publication recording, causes legitimate duplicates.
- Transport identity and business identity are separate. Persist both; immutable ownership/agreement hashes and unique financial/reservation constraints prevent a new message ID creating another effect.
- Out-of-order results cannot advance a different Saga operation. Versioned stock and money projections ignore older revisions. Cancellation fences prevent delayed commands resurrecting work.
- Compensation is durable work, not a rollback across databases. A Compensating order can remain visible during outages. Owned authenticated HTTP evidence permits reconciliation when result consumption is broken.
- Two application paths create maintenance cost. Existing Atomic tests remain unchanged in intent; the optional path adds its own tests and API version.
- A direct client makes recovery logic inspectable, but requires us to maintain it. No generic bus framework, commercial MassTransit dependency, Redis, YARP or new notification platform is introduced here.

## Authority and security
Service-scoped, short-lived JWTs use separate audiences/scopes and machine keys. Browser JWTs are not forwarded to participant APIs. Fixed HTTPS targets retain certificate validation. RabbitMQ users write only their own producer exchange and consume only their own work queue. Setup credentials administer topology and never belong to runtime hosts. Messages contain opaque IDs, quantities, agreement totals and trace context; no addresses, reset tokens, passwords, browser JWTs or card details.

LocalDB integrated authentication shares one Windows principal: logical ownership/dependency guards are implemented, but production database-principal isolation is not claimed. Production deployment must grant each process access only to its database, provision broker TLS and durable key storage, and replace Development simulated payments.

## Migration and rollback
All forward Phase 8 migrations are additive. The Payments WorkflowAuthority migration intentionally has an empty Up: it records moving the pure authorization type into Domain while retaining its existing table mapping. Down methods are not a production rollback strategy and are never run by verification. No live stock/payment history is copied or deleted. A live cutover requires a separate approved maintenance/export/reconciliation plan. Do not switch accepted Distributed orders to Atomic or discard their queues/receipts to recover.

References: [official .NET client guide](https://www.rabbitmq.com/client-libraries/dotnet-api-guide), [confirms and acknowledgements](https://www.rabbitmq.com/docs/confirms), [quorum queues](https://www.rabbitmq.com/docs/quorum-queues). The verification workflow resolves the selected broker patch image to an actual registry digest and records it; no digest or successful audit is invented.
