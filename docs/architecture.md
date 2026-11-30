# Architecture

**Phases 1-9 verified complete.** Phase 9 run 0bd4fee4d7e444b2a217a1e0dcce2674 passed 411 .NET and 15 browser acceptance cases, all previous identities, build/models/migrations/publication/security/telemetry/privacy/cleanup gates. See [completion and limits](phase9/completion.md). [Phase 10](phase-10-plan.md) is proposal-only and awaits approval.

## Layers and deployment ownership

The verified solution has 25 projects, including Gateway, the business-free ServiceDefaults leaf and a fixture-only TelemetryProbe. Domain owns encapsulated framework-independent rules; Application defines narrow use-case ports. Infrastructure implements Identity, EF queries and SQL orchestration; API composes dependencies, DTO validation and policies. Contracts contains transport records. Web references Contracts and keeps business rules in backend use cases. Messaging holds shared SQL delivery primitives; Transport.RabbitMQ supplies the broker adapter. Inventory and Payments each have their own Application/Infrastructure/API projects; Notifications retains its independently layered host. No generic repository duplicates DbContext.

```mermaid
flowchart LR
    Browser --> Web[MVC / protected server-side sessions]
    Client[JWT API clients] --> API[Commerce API / Ordering]
    Web --> API
    API --> Core[(Owned core SQL)]
    API <-->|Distributed outbox / inbox| MQ[RabbitMQ]
    MQ <--> Inventory[Inventory API]
    MQ <--> Payments[Payments API]
    Inventory --> Stock[(Owned Inventory SQL)]
    Payments --> Money[(Owned Payments SQL)]
    API -->|Remote reset / scoped HTTPS| Notifications[Notifications.Worker]
    Notifications --> Delivery[(Owned Notifications SQL)]
```

## Atomic and Distributed profiles

**Atomic remains the default.** One SQL transaction spans cart validation, immutable order/price/address snapshots, reservations/ledger, payment simulation, receipts and audit. It requires no broker or participant hosts. Order locks/version checks protect concurrent checkout, expiry, payment, cancellation, refund and fulfillment. See [Atomic ADR](adr/0005-atomic-commerce-and-simulated-payments.md).

**Distributed is explicitly opt-in against its own dataset.** Core retains Identity/catalog/cart/orders and the durable CheckoutProcess Saga. Inventory owns stock/reservations/ledger; Payments owns authorizations/captures/refunds. Each service commits only its own business records and messaging state. Cross-owner interaction uses versioned RabbitMQ contracts and scoped authenticated HTTPS for authoritative management/status/reconciliation. There are no cross-database joins/FKs/transactions or participant writes by Ordering. Core browse/report projections are revision-fenced and eventual, never reservation or financial authority.

The core context retains legacy mappings for Atomic compatibility; Distributed profile guards reject incompatible legacy datasets and mutation routes. No runtime flag migrates live inventory/payment history. Shared pure Domain rules are packaged independently without sharing persistence. Independent publication and model/security tests enforce these boundaries. See [implementation](phase8/implementation.md), [ADR 0009](adr/0009-distributed-commerce-saga.md) and [migration/local profiles](phase8/local-development.md).

## Transaction and recovery model

A Saga transition commits alongside its outbound command. A participant effect commits with ledger/financial receipts, inbox completion and result outbox. Mandatory confirmed publication precedes marking an outbox row sent; consumer success commits before ACK. Either gap can duplicate delivery. Message identity/hash and business identity constraints prevent duplicate effects; no distributed exactly-once delivery is claimed.

Authorization is not capture. Ordering confirms only with committed-stock and captured-payment evidence. Persisted deadlines, cancellation fences, bounded durable retries/quarantine/replay, compensation and owned HTTP reconciliation address delayed/reordered/uncertain results. Failed compensation remains visible rather than presenting a false terminal success. Source and runtime recovery tests passed, including real worker and broker process restart. See [failure recovery](failure-recovery.md).

## Identity, browser sessions and notifications

Identity remains in core Infrastructure. JWT validation checks signature/issuer/audience/lifetime, then current SQL account activity, stamp and roles for revocation. This trades authentication query cost/availability for immediate authoritative account validation. Resource owners derive from authenticated subjects. Participant machine tokens have separate audience/scope/key boundaries; a customer token cannot grant internal service access.

Web uses opaque protected HttpOnly cookies with bounded server-side API-token tickets, CSRF-protected forms and independent API authorization. No bearer token enters localStorage. Web restart ends sessions; API restart preserves SQL receipts/Sagas. Protected exact-body financial recovery retains original keys and never interprets an uncertain response as rollback. Pending asynchronous orders display actual Saga phases and retain bounded polling/manual refresh.

Phase 7 password-reset delivery remains Local by default, or Remote through Notifications.Worker with separately owned encrypted jobs, audit, leases, idempotent acceptance and private email simulation. Identity retains reset-token authority. Commerce in-app notifications/SignalR passed Phase 9 acceptance, alongside the existing verified reset behavior.

## Trade-offs and operational limits

Local transactions simplify correctness and debugging. Distributed extraction adds latency, eventual consistency, more recovery states and operational cost; Atomic is retained for compatibility and comparison. SQL Server LocalDB shares the developer's Windows identity, and one RabbitMQ node is not HA. Production deployment requires distinct least-privilege principals and real certificate/secret management. Payments are simulated; no live dataset cutover, production deployment, load benchmark or exhaustive-failure proof is claimed.

Verified infrastructure includes SQL plus optional RabbitMQ/Notifications/Redis according to profiles. Phase 9 implements Redis read caching while SQL remains authoritative, optional YARP ingress, durable commerce notifications/SignalR, Serilog/OpenTelemetry and health/resilience. It does not introduce new data owners for money/stock or change browser session durability. Phase 10 retains full deployment/CI and final portfolio preparation.

## Phase 9 verified optional composition

```mermaid
flowchart LR
    Browser --> Gateway[Optional HTTPS YARP]
    Gateway --> Web[Existing MVC sessions / SignalR hints]
    Gateway --> API[Ordering / backend authorization]
    Web --> API
    API --> SQL[(Authoritative core SQL / intents / revision)]
    API -. disposable read projections .-> Redis[(ACL Redis)]
    API -->|durable scoped HTTPS facts| Notices[Owned Notifications]
    Notices --> NSQL[(Owned inbox / audit / leases)]
    Notices -. empty private hints .-> Web
    API <-->|existing Saga / outbox / inbox| Broker[RabbitMQ]
    Broker <--> Inventory[Owned Inventory]
    Broker <--> Payments[Owned Payments]
    API -. safe traces / metrics .-> Collector[Optional private OTLP collector]
    Web -.-> Collector
    Notices -.-> Collector
    Inventory -.-> Collector
    Payments -.-> Collector
    Gateway -.-> Collector
```

SQL is the authority for cart versions, current prices/stock, money and notification facts. Cache generation increments atomically with source writes; gateway does not change ownership or backend policies. New durable notice delivery works in Atomic without RabbitMQ. Distributed low-stock alerts use existing owned messaging. SignalR does not distribute business state. Host telemetry has no persistence/business dependency; backend-owned HTTP writes are never automatically retried. Flags default off and schema rollback is not needed to disable features.

See [implementation](phase9/implementation.md), [configuration and reversible rollout](phase9/configuration.md), [ADR 0010](adr/0010-cache-gateway-and-operational-notifications.md) and [acceptance](phase9/acceptance.md). Migrations/model alignment, composed build and real dependency/browser behavior passed inspected ordinary-PowerShell acceptance. Local simulator guards, single-host tickets and deployment limitations remain explicit. Phase 10 packaging/CI is [proposed](phase-10-plan.md), not implemented.

## Phase 10 proposed delivery boundary

The next phase preserves this architecture and all 411/15 accepted identities. Proposed deployment uses six independent application images, an optional loopback HTTPS gateway, separately credentialed owned databases on one SQL container, real broker/Redis and optional small diagnostics. Existing Windows LocalDB remains a supported profile. Current Development-only payment/mail simulations remain local-demo constraints; public production hosting is not an implemented capability. See [proposal, migration/CI/security choices and acceptance](phase-10-plan.md). No runtime architecture change is made in this planning review.
