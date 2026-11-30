# Phase 9 implementation

Status: **verified complete**. Phase 9 run 0bd4fee4d7e444b2a217a1e0dcce2674 passed 411 .NET cases and 15 browser journeys, preserving all 361/12 earlier identities. See [evidence and limits](completion.md).

## Boundaries and dependencies

Atomic remains default; Distributed remains opt-in. SQL Server owns cart writes, current prices, inventory, receipts, Saga transitions and notification facts. Redis contains disposable read projections. Gateway and SignalR do not make business decisions. Inventory, Payments and Notifications retain their independent stores; the gateway has no EF/database dependency.

New leaf project CommerceFlow.ServiceDefaults contains host telemetry and read transport policy, with no business/persistence references. CommerceFlow.Gateway contains the optional YARP ingress. tools/CommerceFlow.TelemetryProbe is an authenticated loopback verification receiver, not a production collector or additional business service. Existing architecture tests retain their dependency guards and permit the Web-to-ServiceDefaults edge only.

Package pins: EF/JWT/Redis provider 10.0.15, YARP 2.3.0, Serilog.AspNetCore 10.0.0, OpenTelemetry packages 1.21.0; browser SignalR 10.0.11. The accepted25-project transitive audit reports no known vulnerabilities; future restores/releases must audit again.

## SQL-authoritative cache

CommerceReadCache wraps catalog and cart reads. Keys include deployment/data-set/profile namespace, schema version, SQL catalog generation and a hash of the normalized query. Cart keys additionally include owner, persisted cart identity and SQL rowversion; cart expiration is checked against SQL. Checkout, money mutations and stock reservation never use cached state as authority.

CommerceFlowDbContext increments catalog.CacheRevision in the same transaction as relevant catalog/stock edits, for both synchronous and asynchronous SaveChanges. Rollback restores data and revision. A late fill uses its old generation, so subsequent reads cannot revive it. Raw ExecuteUpdate/SQL writers that change catalog availability must explicitly participate in this revision protocol; bypassing it is unsupported. Global invalidation favors correctness and simplicity over optimal hit rate.

Catalog TTL is 30 seconds and cart TTL 15 seconds. Fixed fill stripes bound memory. Each Redis operation has a 150 ms budget; failures open a five-second circuit and reads load authoritative SQL. Missing/malformed/oversized payloads cannot become fake successful responses. Redis errors do not swallow SQL errors or caller cancellation. The SQL version read deliberately remains on a hit; this is not a claim of eliminating database traffic.

## Durable notifications

Core creates minimal notification intents with committed order-history facts in the business transaction. Pending/accepted HTTP commands do not generate confirmation. Stable history IDs deduplicate replay. Atomic low-stock crossings create admin intents transactionally; independent Inventory emits a minimal low-stock outbox fact, which Ordering consumes through its existing Inbox and materializes by stable operation ID. Restocking above the threshold rearms the alert.

A leased SQL dispatcher submits each intent to Notifications over scoped HTTPS, using its stable identity. Six bounded attempts retain exhausted facts for version-checked, audited administrator replay. A lost response retries the same identity. Notifications checks a canonical fingerprint under a SQL business lock: equal facts deduplicate; conflicting reuse fails. It owns notice, independent reader marker and audit tables. Per-administrator read state does not mark other administrators' notices read. Owner filtering happens before reads and updates; foreign notices return hidden 404.

The mail worker commits its lease before private file I/O, writes one minimal stable-ID file by atomic rename, and conditionally commits completion plus audit. A lost completion acknowledgement reuses the file identity. It never writes real email or card data. Private commerce-file retention is separate from password-reset retention. The inbox exposes a 30-day window while SQL identity/audit tombstones remain; long-term database archival is a documented limitation, not an automatic destructive purge.

## Browser privacy and gateway

Web continues to use existing server-side session tickets and API tokens. Its notification controller fetches authoritative owner-filtered inbox data. CSRF-protected POST marks read; no bearer token is placed in browser storage. SignalR uses the authenticated cookie, server-selected owner/admin groups, origin checks, bounded connections and periodic current-account validation. Logout/password change disconnects local connections. The only client event is refresh with zero arguments; reconnection/manual refresh reload SQL state. Hints can be missed without losing notifications. Single Web instance and restart session invalidation are preserved.

YARP routes fixed HTTPS Web/API origins. Public catalog/auth routes still retain backend checks. Other API routes require gateway JWT validation and unchanged backend account/role/owner validation. API forwarding removes browser cookies; Web forwarding removes Authorization. Private internal/readiness/monitoring routes are blocked at public ingress. Spoofed forwarding/identity headers and unknown public hosts are rejected. Known proxy forwarding is explicit on backends; no certificate callback disables production TLS verification. No gateway retry can duplicate a mutation.

## Observability and recovery

Opt-in Serilog emits restricted JSON: safe identifiers, bounded categories, fixed templates and exception types; no rendered arbitrary message/body/exception text. OTel uses W3C HTTP and messaging context, persisted notification trace parents, safe export processing, parent-based sampling and low-cardinality metrics. Baggage is cleared at HTTP ingress. URL queries/credentials, SQL statements, tokens, user attributes and exception detail are excluded. IDs may be trace/log attributes, never metric dimensions. The fixture checks a secret query canary is absent from actual export and logs.

The protected capability endpoint distinguishes SQL acceptance from asynchronous completion, exposes pending age/quarantine counts and bounded Redis/notification dependency probes. A live TCP connection alone does not prove Saga progress; old outbox backlog is reported delayed. Public liveness contains no private capability data. Admin replay requires a reason and exact rowversion; no source identity is replaced.

SafeReadResilienceHandler retries GET/HEAD once for selected transport/408/502/503/504 failures, with one dependency-specific circuit and existing total client budget. It does not retry authorization/business rejection or unsafe verbs. Durable SQL/broker protocols retain responsibility for mutation replay. Cache, notification, broker and collector outages must not turn accepted commands into fabricated confirmations.

## Files and migrations

Main additions are under Infrastructure/{Caching,Notifications,Monitoring}, Web/Notifications, Contracts/{Notifications,Monitoring}, Gateway, ServiceDefaults, phase9 integration/unit/browser fixtures, infra/redis and scripts/verify-phase9*. Existing composition roots, catalog/cart decorators, messaging trace boundaries and model snapshots are adjusted. Business rules remain in backend layers.

Additive migrations: core 20261127083000_Phase9CacheAndNotificationIntents; Notifications 20261127080726_Phase9CommerceNotices. No existing migration, business row or service ownership is destructively changed. The core migration/target snapshot were authored while audited EF generation was blocked; pending-model, idempotent-script and actual SQL application checks passed in final acceptance. Both migrations are applied/verified in real SQL fixtures; no new sandbox migration execution is implied.
