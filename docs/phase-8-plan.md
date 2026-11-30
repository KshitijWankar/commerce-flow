# Phase 8 implementation proposal

Status: **IMPLEMENTED AND VERIFIED COMPLETE**, 2026-11-27. This document preserves the approved proposal; [completion](phase8/completion.md) records the actual implementation and evidence.
Baseline: Phase 7 run ed606703aaec46809c7c87cf3dd93a20 verified 295 .NET cases and seven browser checks. All must remain passing with their identities intact. See phase-7-completion.md.

## 1. Roadmap scope and the necessary prerequisite
The original roadmap assigns RabbitMQ integration, durable checkout Saga orchestration, transactional outbox, compensating actions and reliable asynchronous recovery to Phase 8. Inbox deduplication, bounded retries, quarantine/dead-letter handling, persisted deadlines and failure tests make those mechanisms correct rather than decorative.

Current checkout is a single SqlCommerce transaction spanning order, cart, stock, payment, ledger, receipt and audit. Phase 7 extracted only password-reset delivery. Adding messages while all checkout effects remain in that same transaction would not demonstrate distributed business consistency. This proposal therefore includes the minimum prerequisite: independently owned Inventory and Payments services in an **opt-in Distributed commerce profile**, with the existing API owning orders and the durable coordinator. This additional extraction is explicitly part of the proposal to approve, not work already authorized or implemented.

Retain the verified Atomic profile and its behavior. Do not split Catalog/Identity/cart, introduce YARP/Redis/SignalR or expand customer notification features here. Those remain Phase 9. Broad packaging/CI/deployment polish remains Phase 10; a minimal RabbitMQ Compose fixture is necessary infrastructure for this phase. Existing Local/Remote password-reset profiles remain independent of the commerce processing profile.

## 2. Proposed ownership and deployment

| Owner | Authoritative data | Cross-boundary behavior |
|---|---|---|
| Commerce API / Ordering coordinator | Identity, catalog, cart, price/address snapshots, orders/history, command receipts, Saga, order-side outbox/inbox, admin read projections | Validates current user/ownership and offers; sends business commands; consumes results |
| Inventory service | Stock, reservations/deadlines, capture/release/return ledger, adjustment receipts, its own outbox/inbox | Authoritative reservation/capture/cancellation decisions; scoped internal management HTTP |
| Payments service | Simulated authorization/capture/settlement/cancel/refund records, financial receipts, its own outbox/inbox | One financial effect per operation; scoped internal management/status HTTP |
| Notifications service | Existing protected reset delivery jobs/audit | Phase 7 HTTPS contract retained; reset tokens never enter RabbitMQ |
| RabbitMQ | Routing and durable queued transport | No authority for balances, stock, order state or Saga deadlines |

Use separate CommerceFlowDistributed, CommerceFlowInventory and CommerceFlowPayments development databases on the existing SQL engine. Notifications retains its own database. No cross-service queries, joins, FKs, shared DbContext, credentials or transactions. Core read projections are explicitly eventual, with last-update metadata; checkout always asks Inventory through the protocol rather than trusting a projection.

Suggested additions: Inventory.Application/Infrastructure/API and Payments.Application/Infrastructure/API. Reuse the existing framework-free Inventory/Payment rules initially so Atomic and Distributed paths do not drift. This shares a versioned code library, not persistence ownership; independent deployment still packages its own copy. Model/dependency tests restrict each service's mapped entities. If changes to shared rules would force incompatible releases, isolate those specific types deliberately; do not copy the full SqlCommerce implementation or proliferate projects just to mirror names. Transport DTOs stay in Contracts, with no EF/domain entities serialized. Keep RabbitMQ-specific code in Infrastructure; a small shared transport adapter may remove demonstrated duplication, without becoming a generic workflow framework.

The Commerce API hosts the Saga consumer/SQL dispatcher initially; it does not need another Ordering host to establish a database boundary. Inventory and Payments are independently runnable hosts. API/Web plus those two services, the existing notification host when needed, one RabbitMQ container and LocalDB avoid a separate SQL container per service. Measure actual resource use during acceptance; no unmeasured 16-GB performance claim.

```mermaid
flowchart LR
    Browser --> Web --> API[Commerce API / Ordering Saga]
    API --> Core[(Distributed commerce SQL)]
    API <-->|outbox / commands / results| MQ[RabbitMQ]
    MQ <--> Inventory[Inventory service]
    Inventory --> Stock[(Owned inventory SQL)]
    MQ <--> Payments[Payments service]
    Payments --> Money[(Owned payments SQL)]
    API -->|existing HTTPS reset delivery| Notifications
```

## 3. Messaging library decision
Recommend the **official RabbitMQ.Client**, an explicit C# Saga state machine and EF Core SQL outbox/inbox. This keeps the project free of a required paid license. MassTransit v9 is currently commercial and requires a license; do not silently add it or pin an older major without verifying maintenance/security. If the user prefers an eligible licensed MassTransit version, approve that alternative before implementation and use its EF transactional consumer/bus outbox consistently rather than layering two implementations.

The trade-off is real: direct-client code makes confirmations, acknowledgements and recovery visible for interviews, but creates more implementation/testing responsibility. Keep the adapter narrowly limited to these known commands/events; no reusable home-grown service bus. Reconsider the library choice if the required transport code becomes a framework. Pin a supported stable RabbitMQ broker/client patch and image digest after checking compatibility, security and license at implementation time; do not guess future package versions. Implementation preflight must inspect the installed SDK/Visual Studio, Docker engine/Linux-container availability and broker ports; Docker is not assumed to be running from the accepted Phase 7 evidence. A blocked engine/broker check must remain a required ordinary-PowerShell verification gate.

Primary references checked 2026-11-26: [RabbitMQ .NET API and license](https://www.rabbitmq.com/client-libraries/dotnet-api-guide), [publisher confirms and acknowledgements](https://www.rabbitmq.com/docs/confirms), [quorum queue/dead-letter guarantees](https://www.rabbitmq.com/docs/quorum-queues), [MassTransit license configuration](https://masstransit.massient.com/configuration/license). The vendor documents v9's commercial licensing; this recommendation does not assume a free portfolio exemption.

## 4. Contracts and ordering
Use versioned, bounded, allowlisted JSON contracts. Envelope: MessageId, contract/version, producer, CorrelationId/OrderId, CausationId, operation ID, checkout generation, UTC occurrence and trace context. Payloads contain opaque customer/product IDs, quantities, immutable amount/currency and necessary deadline facts. Never send JWTs, reset tokens, passwords, addresses or card data through business queues/error reports.

Commands have one owner: ReserveInventory, CommitInventory, CancelInventory, AuthorizePayment, CapturePayment, SettlePayment, CancelOrRefundPayment. Results include InventoryReserved/ReservationFailed/Committed/Released/Returned, PaymentAuthorized/Pending/Completed/Failed, RefundCompleted and operation-specific rejection. Ordering records OrderCreated/Confirmed/Cancelled facts. Assign a real consumer/projection to every published route; publisher success alone must not hide an unroutable command.

Message ID deduplicates one transport delivery; operation ID and unique business constraints protect the same effect arriving under a different message ID. Reusing an ID with changed payload is a conflict/quarantine, not a successful replay. Customer owner, currency and amount must match the existing operation; message correlation alone is not authorization. Do not assume FIFO across queues or producers. Persist expected operation/generation and handle duplicate, stale, future and contradictory results explicitly.

## 5. Checkout Saga and business guarantees
Maintain existing customer payment choice: checkout does not automatically charge the customer. Distributed checkout first validates/locks catalog offers, cart version, shipping and quote in the order owner's transaction, snapshots prices, creates a Pending order/Saga plus reserve command/outbox, consumes the cart once and commits a durable receipt. Insufficient stock discovered asynchronously becomes a visible failure; request acceptance is not order confirmation.

1. Inventory atomically reserves all lines or none using owned SQL locking/constraints and records ledger plus result outbox. Reserved capacity includes the existing ten-minute deadline.
2. Ordering consumes InventoryReserved, advances legal public states and allows payment. Its internal Saga phase is separate from public OrderStatus.
3. Customer payment intent is authorized by Payments; a Pending simulator outcome waits for explicit settlement. Authorization is not a charge. Record a separate authorization state in the new payment service, without reinterpreting Atomic PaymentState values.
4. On successful authorization, commit reserved stock first. Inventory is authoritative: an expired/released reservation cannot commit.
5. Only after InventoryCommitted does Ordering request capture. Capture success plus committed stock permits Confirmed. Then existing fulfillment rules apply. Zero-price orders still record explicit simulated financial operations.
6. Authorization/capture failure or cancellation requires idempotent inventory release/return as appropriate; a captured charge requires a refund. Do not confuse releasing a reservation with returning captured stock.

This authorization-before-capture staging deliberately adds messages to avoid treating authorization as money movement or confirming before stock evidence exists. If capture fails after stock commit, return captured stock and fail only after compensation is durable. During compensation, expose pending cleanup and block fulfillment; do not show a terminal success/failure while money/stock reconciliation is unresolved.

A timeout is uncertain, not proof of payment failure. Retry/query the original operation identity, persist cancellation intent and reconcile. Late success after cancellation triggers compensation; it must never resurrect a cancelled order. Inventory and Payments retain cancellation tombstones/fences even if cancellation arrives before the original command. This prevents late Reserve/Capture messages creating new effects. Generation/operation IDs bind all compensation to the correct checkout.

Serialize Saga changes and user/admin cancellation/fulfillment on the order owner using SQL rowversion and per-order locking. Retain current cancellation/refund eligibility: no post-fulfillment refund without physical-return evidence, no newly invented partial refunds or shipment workflows. Confirmed cancellation takes a durable cancellation-intent lock before refund/stock-return commands; competing fulfillment is rejected. Customer/admin duplicate actions reuse actor-scoped durable receipts. The public state can remain Confirmed while a separately exposed operation is Cancelling/Refunding; fulfillment checks both.

## 6. Local transactions, outbox and inbox
Each service has its own transaction boundary. Business effect, ledger/history, audit, inbox success record, Saga update where applicable and outbound messages commit together. There is no TransactionScope spanning services or broker.

Outbox rows include stable message/operation IDs, contract/version, routing target, payload, created/not-before timestamps, publish lease, attempt count and last safe error. Claim bounded batches with SQL locks/leases. Publish persistent messages with mandatory routing and publisher confirms. Mark published only after a confirmed, routable send. A crash after publish/before marking sent causes redelivery and is tested. Broker reconnect alone does not replay an application outbox.

Consumer success inserts unique (ConsumerName, MessageId) plus payload hash and commits effects/output before acknowledging. A duplicate with the same hash becomes a safe no-op; business uniqueness additionally guards new IDs for the same operation. Processing and Saga row locks prevent two deliveries applying concurrent transitions. Unknown versions/invalid amounts/owners are not business-success messages.

Transport is at-least-once within configured retention/storage assumptions. Publisher confirm means broker acceptance, not business completion. Neither outbox nor deduplication provides global exactly-once external side effects. The simulator can commit effects locally; a future external provider will require its own idempotency/reconciliation protocol.

## 7. Retry, quarantine and recovery
Separate expected business rejection (publish a result, no retry) from transient SQL/network failure and poison input. Proposed baseline: one initial attempt plus two short transient attempts; durable redelivery after 5, 30 and 120 seconds, then quarantine. Configure/test these finite policies centrally. Time values are operational defaults, not sleeps in tests.

For the direct-client implementation, failure rollback is followed by a separate durable RetryWork transaction keyed by consumer/message and attempt generation. Store original identity/hash, due time, lease and safe failure category before acknowledging the failed delivery. A SQL retry dispatcher republishes through a confirm-backed outbox with the original message ID and target consumer. Duplicate deliveries cannot reset/increment the same attempt generation twice. Acknowledgement is allowed after successful business commit OR a durable retry/quarantine handoff; if neither commits, leave the delivery unacknowledged. Persist failure work so broker/worker restart does not reset the retry budget. Retry scheduler crash points require real SQL/broker tests.

Use durable quorum work/error queues on one development RabbitMQ node, bounded prefetch/concurrency and explicit capacity behavior. Single-node quorum is not HA. Retain SQL retry/quarantine records as the recoverable source for diagnostic/error publications; do not rely on lossy dead-letter routing. If broker DLX is used, explicitly configure and verify at-least-once dead-letter transfer and its prerequisites. Unsupported schemas go directly to quarantine. Do not tight-loop requeue or hold locks/channels during long delays.

Quarantine records retain restricted, bounded business payloads and safe diagnostics. Operator replay is administrator-only, audited and preserves the original message/operation identity after the cause is fixed; changes require a new explicitly linked command. Define deduplication/replay retention together (proposed 30 days for retry/replay metadata; financial operation identities retained with financial records). Expired business work cannot be revived by replay.

Persist Saga deadlines in SQL. A bounded restart-safe scanner issues deterministic timeout commands; delivery TTL is not the authority for reservation expiry. Reconcile overdue Sagas and ambiguous payments through owned status contracts. Compensation failure remains visible and retryable, not falsely marked complete. Stop an original process and start a new process against the same data for acceptance; host-object restart tests alone are insufficient for the new crash-recovery claims.

## 8. APIs, frontend, management and security
Keep existing Atomic v1 behavior/tests. Add explicit versioned asynchronous Distributed routes rather than silently changing existing 200/201 semantics: 202 plus operation ID/Location after durable acceptance; authenticated GET returns current phase, safe failure, original result and whether customer action is required. Distributed hosts reject Atomic command routes and never fall back to legacy local stock/payment writers; profile ownership is a startup and integration-test invariant. Ownership is checked for operations as well as orders. Uncertain retries reuse the exact command key/body; changed payload conflicts.

Web selects one commerce profile at host configuration, shows Pending/Compensating/Retryable states and uses bounded polling with a manual refresh/recover action. Do not display Confirmed on 202. No SignalR or client-held bearer tokens. Inventory administration delegates to its authoritative service; order/revenue dashboards use durable projections with visible update time and reconciliation. Preserve existing product/category/variant, stock version, refund, session and CSRF safeguards.

Use distinct service credentials, scoped authenticated HTTPS management/status, least-privilege RabbitMQ users/vhost/queue permissions and separate SQL principals in deployment guidance. Loopback development port bindings are not authentication. Do not use the default guest account or commit credentials. Use TLS/certificate validation for service/broker profiles intended beyond isolated loopback development. Validate trusted producers, allowed message contracts, size, IDs and business ownership. No arbitrary type-name deserialization, anonymous replay endpoint or sensitive request-body logging.

Add safe order/message/correlation logs, queue/outbox/Saga backlog health and recovery age diagnostics necessary to troubleshoot this phase. Full Serilog/OpenTelemetry backends remain Phase 9. Liveness is distinct from readiness: broker outage can allow durable acceptance while SQL/capacity policy permits; fail clearly if safe durable admission is unavailable.

## 9. Data migration and rollback
1. Preserve the accepted Atomic database and all existing migrations. Add service schemas/migrations and explicit processing-profile/ownership metadata; no destructive table move/drop.
2. Phase 8 initially provisions a fresh, isolated Distributed dataset with stable product/variant references, seeded stock/ledger and its own Identity/order data. This is a separate demo environment, not a copy of live balances that both profiles may mutate. Startup rejects mismatched profile ownership; use distinct auth/session configuration between environments.
3. Catalog variant creation emits a durable provisioning event; Inventory creates an idempotent zero-stock record before stock can be adjusted/reserved. Foreign IDs are logical references. Read-model events must tolerate duplication/order changes and show provisioning lag.
4. Test additive upgrades against representative populated owned databases and repeat migration/seed runs. Document source-of-truth ownership and export/reconciliation reports.
5. Moving an existing live dataset between owners is **not automatic Phase 8 behavior**. A future approved cutover needs maintenance mode, drained/terminal Sagas/reservations, consistent exports, stable IDs/ledger/payment/receipt history, reconciliation, a single-writer authority switch and separately approved destructive cleanup. Do not dual-write inventory/payment effects.
6. Atomic remains independently runnable for its own dataset. Once Distributed commands are accepted, switching back to Atomic is not rollback for those orders. Stop new distributed admissions and resume/reconcile the existing Saga; retain databases, message IDs and keys. No database deletion is a rollback strategy.

## 10. Testing and final acceptance
Preserve every **295 existing .NET identity and seven browser identities**, zero skips, in their supported profiles. Add focused domain, state-machine, schema/model/contract/security, real SQL and real RabbitMQ tests; an in-memory bus/EF provider is not evidence of transport/locking recovery.

Required scenarios include:

- Concurrent last-unit/multi-line reservations, administrative stock races, ledger conservation and compensation with real persisted invariants.
- Same-key/different-payload conflicts; duplicate transport IDs and new message IDs for the same business operation; wrong customer/currency/amount rejected.
- SQL fault before commit, outbox crash before/after confirmed publish, unroutable publish, consumer crash before/after commit and before ack, retry/quarantine handoff failure.
- Duplicate/out-of-order results; cancellation before reserve/authorization; expiry versus stock commit; capture/settlement versus cancellation/refund; late success after timeout. One charge/refund/stock effect only.
- Broker down while durable admissions occur, service down with work queued, broker restart with named volume, genuine process stop/restart and SQL reconnection. Compensation outage remains pending until reconciled.
- Retry budget survives restart; poison work reaches visible quarantine; protected audited replay recovers once; incompatible schema is never executed.
- Existing auth/roles/stamp revocation, CSRF, resource privacy, scoped service/broker access and secret-free logs/error reports.
- Real Distributed browser checkout/payment success, decline/stock restoration, pending settlement/expiry, cancellation/refund, last-unit contention and service outage recovery. All seven baseline checks still run separately with isolated rate budgets.

Use deterministic barriers, transactional fault hooks, controlled TimeProvider and observable durable-state conditions, not arbitrary sleeps. Assert actual database rows/balances/ledger and durable message identities after quiescence. Production crash hooks are unavailable outside tests. Reconcile every seeded stock/financial/order total across owners at the end.

A proposed scripts/verify-phase8.ps1 will validate tooling/config, pin/start only its generated RabbitMQ fixture, audit all expanded .NET/npm dependencies, build, check models/migrations/ownership, run all regression and new real SQL/broker/HTTP tests, process-restart scenarios, browser suites and reconciliation. Capture fresh reports, topology, safe correlation timelines and migration evidence. Preserve operator databases/volumes; cleanup only guarded generated fixtures. Every required gate must pass; blocked sandbox stages require ordinary PowerShell, never skipped checks. Final count is discovered and all baseline identities are checked, not a fabricated coverage target.

## 11. Work breakdown, risks and approval
This is a substantial distributed-commerce increment, larger than Phase 7's delivery seam. Proposed sequence: (1) contracts/profile/ownership and design ADR; (2) owned Inventory/Payments persistence and management; (3) confirmed transport/outbox/inbox/retry recovery; (4) durable Saga plus financial/stock compensation; (5) asynchronous API/MVC/projections; (6) deterministic concurrency/failure/security tests; (7) real broker/process/browser acceptance; (8) documentation, recruiter demos and final evidence. Focused checks accompany each step; only one consolidated final verification, with no routine milestone approval stops after scope approval.

Main trade-offs: more message states and eventual consistency in exchange for independent ownership/recovery; authorization/capture staging in exchange for safer financial compensation; maintained local compatibility in exchange for two application paths; shared pure rules in exchange for some release coupling; direct-client transparency in exchange for reliability code ownership. Main risks are late-message resurrection, double money/stock effects, unbounded retry, projection drift and unsafe dual ownership. Each has an explicit invariant and required failure test above. No benchmark, completion date, HA or external-provider guarantee is promised.

Approval requested for the whole proposed scope, particularly **Inventory/Payments ownership extraction**, **the separate opt-in Distributed dataset/profile**, **explicit RabbitMQ.Client/SQL Saga instead of a required commercial MassTransit dependency**, and **eventual asynchronous payment/cancellation UI semantics**. Live data cutover, real payment providers, expanded customer notifications and Phase 9/10 infrastructure are outside this approval.
