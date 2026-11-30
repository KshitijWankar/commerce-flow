# Phase 9 architecture and implementation proposal

Status: **COMPLETE**, verified 411 .NET/15 browser cases in run 0bd4fee4d7e444b2a217a1e0dcce2674. See [completion](phase9/completion.md); this retains the approved design. Prepared 2026-11-27 from the original roadmap, inspected source and Phase 8 acceptance.

## 1. Starting point and scope

Phase 8 run **6d3868b99c724528a8fcfecb88378cc4** passed **361 .NET tests and 12 browser acceptance cases**, with zero failures/skips. All 295 earlier .NET identities remain. Four owned SQL models/migrations, independent publication, audits, real RabbitMQ recovery and cleanup passed. See [completion evidence](phase8/completion.md).

The roadmap assigns **Redis, API Gateway, notifications, observability and fault tolerance** to Phase 9. docs/roadmap.md also explicitly names SignalR, Serilog and OpenTelemetry. Therefore the scope includes catalog/cart caching, YARP ingress, durable commerce notifications and real-time hints, distributed tracing/logs/metrics, health monitoring and selective resilience. Adding only Redis and a proxy would leave this phase incomplete.

Preserve Atomic as the default locally transactional profile, Distributed as opt-in, and the independent Local/Remote password-reset delivery profiles. Preserve .NET 10, Visual Studio/Windows/LocalDB, Clean Architecture, API contracts, original command identities, owned SQL, CSRF, current account validation/revocation, and the existing Web restart/session behavior. No live commerce dataset conversion, new business service extraction, real payment/email provider, Kubernetes, cloud dependency, distributed session store, SignalR scale-out backplane or full deployment/CI overhaul. General packaging/CI and final portfolio evaluation remain Phase 10. Necessary Redis/gateway/telemetry local fixtures belong to this phase.

## 2. Architecture and ownership

```mermaid
flowchart LR
    Browser --> Gateway[YARP: optional public HTTPS entry]
    ApiClient[JWT client] --> Gateway
    Gateway --> Web[MVC + cookie-authenticated SignalR]
    Gateway --> API[Commerce API / Ordering]
    Web -->|server-side API client| API
    API --> Core[(Core SQL + cache revisions + notification intents)]
    API --> Cache[(Redis: disposable read cache)]
    API <-->|existing outbox/inbox| MQ[RabbitMQ]
    MQ <--> Inventory[Inventory owner / SQL]
    MQ <--> Payments[Payments owner / SQL]
    API -->|durable scoped HTTPS delivery| Notifications[Notifications.Worker / owned SQL]
    Notifications -.->|scoped internal refresh hint| Web
    Gateway -.-> Telemetry[Optional local OTLP dashboard]
    API -.-> Telemetry
    Web -.-> Telemetry
    Inventory -.-> Telemetry
    Payments -.-> Telemetry
    Notifications -.-> Telemetry
```

| Component | Ownership and change |
|---|---|
| Domain/Application | Existing rules remain independent of Redis/YARP/telemetry. Add narrow cache/notification ports only where a use case needs them; no generic repository or bus framework. |
| Core API/Infrastructure | Own catalog revisions, SQL carts, authenticated cached reads, notification intents from committed transitions, public notification facade and administrator health aggregation. |
| Inventory/Payments | Continue owning all stock/money decisions. Add instrumentation and minimal versioned notification facts where necessary; no foreign SQL reads. |
| Notifications layers/host | Retain reset delivery unchanged; add separate durable commerce notification/in-app/email-simulation records and protected owner-filtered contracts. |
| Web | Retain server tickets and backend tokens; add notification inbox/badge, reconnect/recovery UI, cookie-authenticated hub and protected internal hint receiver. |
| New CommerceFlow.Gateway | YARP route/configuration/security/health composition only; no database, service-machine credentials or business orchestration. |
| Redis/OTLP backend | Optional disposable cache/diagnostic infrastructure. Neither is a source of business truth. |

Reuse established project patterns. A shared hosting/telemetry project is justified only if repeated wiring across hosts merits it; otherwise small composition extensions suffice. Domain remains package-free and framework-independent. Do not introduce a shared services DbContext or expose Inventory/Payments/Notifications private APIs through the gateway.

## 3. Redis catalog and cart caching

Use the supported Redis provider for IDistributedCache behind narrow read decorators; use a dedicated singleton connection only where typed Redis operations are necessary. Choose and pin stable .NET 10-compatible packages, an explicitly reviewed Redis image/license and an actual image digest after approval. No floating tags or assumed package versions. HybridCache is an alternative if required functionality justifies its additional L1 coherence rules; it is not necessary for the initial single-instance design.

**Catalog:** cache public categories, product details and bounded search/filter/sort/page results. Keys contain application/environment, Atomic/Distributed dataset namespace, schema version, SQL revision and canonical validated query. Never place secrets/raw arbitrary search text in logs or keys; hash normalized query components. Preserve existing DTOs, deterministic sorting, availability meaning and profile separation. Invalid requests bypass cache and retain existing validation errors. Do not cache management endpoints or authorization/account results.

**Invalidation:** add a core SQL catalog revision advanced in the same transaction as category/product/variant/image updates, Atomic availability changes and application of Distributed inventory projections. Read the small authoritative revision before selecting a cache entry; a global revision is intentionally simpler than per-product dependency graphs. A fill racing a mutation writes only its old generation, which future reads no longer select. A Redis flush/restart cannot roll back the revision because SQL owns it. Do not rely solely on best-effort DEL/INCR after commit or Redis Pub/Sub. Distributed availability remains eventual until its existing revision-fenced SQL projection commits. Old keys expire without wildcard deletion/SCAN on the request path.

Proposed configurable starting TTLs: categories 5 minutes, product/list results 30 seconds with bounded jitter; negative product lookups at most 5 seconds. These are design defaults, not performance claims. Limit key/value size and accepted page sizes; coalesce concurrent fills within each API instance with cancellation-safe bounded coordination. Multi-instance SQL-generation checks preserve correctness; they do not claim cross-process stampede elimination. Do not use a Redis lock as a stock or financial lock.

**Cart decision requiring approval with this plan:** introduce Redis-backed **cart read caching**, retaining the existing SQL cart as the sole durable write/checkout authority. On each authenticated read, obtain current cart rowversion/expiry and relevant catalog revision from SQL; cache only the reconstructible cart view under owner + profile + rowversion + revision, with a short TTL (proposed 15 seconds). Availability is advisory and bounded by its revision/TTL. Expired/missing carts run through existing SQL renewal rules before any view is cached. Mutations keep existing SQL locks, optimistic version checks and response semantics; invalidate only after commit, and never return an acknowledged Redis-only write. Checkout always uses SQL/cart version, current server prices and authoritative Inventory processing. Do not cache addresses, bearer tokens, account state or payment data. Owner comes from the authenticated subject, never a client-supplied cache key.

This deliberately interprets Redis-backed carts as accelerated reads of persistent carts. Moving the only cart copy to Redis would require a separate durability/eviction/conflict migration and conflicts with the established accepted-write guarantees; it is outside this proposal. The small SQL revision/version lookup remains a deliberate cost: Redis removes expensive joins/serialization work, not all database access.

**Outage:** short bounded cache IO and circuit isolation; connection/timeout errors fall back to the normal SQL query, preserving cancellation and validation. Malformed/version-mismatched cache data is evicted/bypassed. No unbounded connection creation, stale payment authority or 500 solely because Redis is down. Log safe hit/miss/bypass/fill-failure events and low-cardinality metrics, with no cart contents or customer IDs as metric tags.

## 4. Optional YARP gateway

Add a separately publishable Gateway project with a fixed operator-configured destination allowlist. Retain current direct-host development and regression entrypoints; add a gateway profile for the complete demonstration. Browser routes/assets and the hub go to Web, public /api/v1 and /api/v2 routes to the core API. Keep upstream paths/contracts intact. No wildcard forward to arbitrary hosts, public internal participant routes, notification hint ingress, metrics detail or machine-token endpoints.

Gateway has no Web cookie decryption/ticket store and does not mint customer identity. Web continues validating its session and API continues signature/lifetime/current-account/role/ownership validation. Forward bearer credentials only to the intended API destination and cookies only to the intended Web destination; no identity headers may substitute for backend authentication. Explicit route policies distinguish public catalog/auth routes from JWT routes; UI authorization remains in Web. Gateway checks are defense in depth, never a reason to remove owner checks downstream. YARP authentication must be explicitly configured; it is not automatic ([official guidance](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/yarp/authn-authz?view=aspnetcore-10.0)).

Use HTTPS, normal backend certificate validation, host allowlists and trusted forwarded-header configuration restricted to known proxies. Strip untrusted incoming forwarding/identity headers, then construct trustworthy values; preserve original scheme/host for redirects, Secure cookies and HTTPS links. Reject malicious Host/X-Forwarded-* input and unknown routes. Preserve CSRF/Origin checks and avoid credentialed wildcard CORS. Per-client rate limits must use validated proxy information, not attacker-controlled headers; existing account limits remain in force. Request size/time limits are explicit, and WebSocket upgrade/connection lifetime is configured for SignalR.

Never automatically replay checkout/payment/refund POSTs in YARP. Use backend liveness/routability for proxy destination selection, not a blanket RabbitMQ-dependent readiness failure: Ordering may still durably accept work into SQL while the broker is unavailable. Detailed capability health separately reports that processing is delayed. Test this distinction through the gateway. Web-to-API server traffic stays on an explicitly configured internal endpoint to avoid proxy loops and changing existing session behavior.

## 5. Durable notifications and SignalR

Expand the existing Notifications capability with customer order confirmation, payment success/failure/pending resolution, meaningful order/fulfillment/cancellation/refund updates and administrator low-stock alerts. Use committed source facts only. Never announce successful charge/order completion on HTTP 202 acceptance or payment authorization alone. Low-stock events come from the authoritative stock owner on a threshold crossing, deduplicated until stock recovers and crosses again; Atomic uses its local stock transaction, Distributed uses a versioned Inventory fact consumed by Ordering.

**Durable boundary:** both commerce profiles write a small notification-delivery intent in their own core SQL transaction with the source transition/history identity, opaque recipient, template kind and minimal allowed facts. Distributed creates the intent while committing the relevant Saga/result; Atomic creates it while committing the local business change. Rollback leaves no intent. A narrow leased dispatcher retries the same stable delivery identity over the already established scoped HTTPS Notifications boundary. This reuses Phase 7 transport and keeps Atomic broker-free; it does not add a second financial Saga or repurpose the existing RabbitMQ protocol. The notification intent is an application outbox for HTTP delivery, with bounded persisted attempts and audited retry. Its failure never rolls back an already completed payment or changes a financial state.

Notifications owns the durable in-app notification, recipient/read state, email simulation and delivery audit. Acceptance atomically deduplicates source event + recipient + kind, rejects changed-payload reuse, and commits before acknowledging. Crash after acceptance/before source completion safely replays. Default recipient email/address details stay out of broker contracts; any necessary local email destination is scoped, minimized and protected at rest, separately from reset tokens. No card details or password-reset payload enters a commerce notification. Bound notification/body retention independently from source-identity tombstones: deleting an old display/email payload must not enable duplicate delivery within the supported replay horizon. Document that horizon and test cleanup/replay together. Existing reset routes, cryptography, expiry, fingerprinting and restart tests stay unchanged.

Proposed public core facade: paginated GET /api/v1/notifications, unread count, idempotent owner-only POST /api/v1/notifications/{id}/read. It validates the customer then calls Notifications through a distinct read scope, never grants the browser a machine token. Administrators get their authorized low-stock feed and safe failed-intent/history views; no reset bodies/credentials. Return consistent Problem Details on unavailability without inventing empty success data. Add an inbox page, badge, read actions, empty/loading/unavailable states and links that reauthorize the linked order.

**SignalR:** host /hubs/notifications in Web, using the existing cookie/session identity. Server chooses user/admin groups from validated claims; no client method can join an arbitrary customer group. A protected internal HTTPS hint receiver accepts only a separate narrowly scoped notification-machine credential; gateway never routes it publicly. After durable notification creation, Notifications sends a minimal refresh hint through this receiver to IHubContext. Hint delivery is best effort and bounded; the SQL inbox is the recovery source. Browser reconnect/login refresh always re-reads authorized notifications, so missed/duplicate hints cannot lose or duplicate a durable notification. Sending a hint is not proof of delivery/read and cannot change an order.

Use same-origin negotiation, explicit WebSocket Origin validation, bounded message size/rate, generic hub errors, connection expiry and current-account revalidation/disconnection. No JWT in browser storage/query strings and no notification bodies in hints. CSRF remains mandatory for MVC mark-read actions; the hub exposes no business mutations. Retain bounded order polling/manual refresh as recovery when the hub is disconnected. Web restart invalidates sessions exactly as before; neither Redis sessions nor a SignalR Redis backplane is introduced. Group routing is not a substitute for resource authorization ([SignalR security guidance](https://learn.microsoft.com/en-us/aspnet/core/signalr/security?view=aspnetcore-10.0)).

## 6. Structured logging, traces and metrics

Use Serilog through existing ILogger ports at host composition, with structured JSON console output, safe rolling local files where useful, bounded retention and TraceId/SpanId/service/environment/correlation enrichment. Keep durable audit records distinct from diagnostic logs. Redact query strings, access/reset tokens, Authorization/Cookie headers, shipping/email and connection credentials. Do not enable EF sensitive-data logging or log message bodies; log safe error categories and allowlisted identifiers. The admin interface must not become a raw log/token browser.

Add stable ActivitySource/Meter instrumentation plus ASP.NET Core/HttpClient/runtime/OpenTelemetry exporters. Trace Web -> Gateway where present -> Ordering -> outbox publish -> RabbitMQ consume -> Inventory/Payments -> results -> compensation/reconciliation -> notification acceptance/hint. Instrument the existing W3C TraceParent field rather than changing operation identity. Validate remote context, restrict propagated baggage and preserve causal links for retries/reconciliation; a restart/replay may create a linked trace instead of promising one indefinitely long span. OrderId/MessageId/operation ID are searchable safe trace/log attributes, never high-cardinality metric labels.

Metrics: HTTP request duration/errors by route template, cache hit/miss/fallback, active worker health, outbox oldest pending age, retry/quarantine count, Saga phase counts and time-to-terminal, compensation backlog, reservations expired, notification lag/retries and hub connection failures. Query aggregates in bounded workers, not per-customer scans per request. Record order-processing duration from persisted UTC boundaries for restart consistency; in-process timers alone miss restarts. Use monotonic timers for request duration and TimeProvider for deterministic business tests. No claimed p95/throughput without measurement.

Use bounded nonblocking export; telemetry backend loss must not stall checkout, SQL acknowledgement or compensation. Opt-in authenticated loopback OTLP dashboard for development; standalone Aspire dashboard is a candidate receiver/viewer, **not** an Aspire AppHost/orchestration migration. One local backend suffices; no mandatory Grafana/Prometheus/Jaeger/Elasticsearch stack. Verify actual exported spans/metrics/log correlation in acceptance with a test receiver. Select stable pinned SDK/exporter packages after compatibility/audit review, without preview SQL instrumentation or duplicate ILogger exporters. See [OpenTelemetry .NET](https://opentelemetry.io/docs/languages/dotnet/) and [standalone dashboard](https://aspire.dev/dashboard/standalone/).

## 7. Health, resilience and configuration

Keep public liveness minimal and free of dependency IO. Add bounded private/authenticated readiness and capability details: SQL/migrations, worker heartbeat, broker connection, oldest outstanding work, notification delivery and cache/exporter degradation. Preserve existing scoped health routes/status semantics used by baseline tests. Missing optional Redis/OTLP must not make the commerce owner unusable. SQL failure is critical; broker loss delays Distributed processing while durable acceptance may still be possible. Health should describe capabilities rather than promise that every operation succeeds. Admin monitoring shows last checked time, safe error category, degraded dependencies and backlog; no connection strings or broker management credentials.

Use one explicit resilience pipeline per appropriate outgoing HTTP client. Read-only participant status/health/reconciliation can use bounded transient retry plus circuit breaker within the existing overall deadline; honor cancellation. Do not retry 400/401/403/404/business 409 as transient, cache account revocation decisions, or stack HTTP retries on durable broker attempts. Existing password-reset/notification delivery may retry only the same idempotent delivery identity. Financial mutation clients and YARP have no automatic retry/hedging. A timeout remains uncertain: retain the original protected command/key. SQL transaction retries must not rerun external IO. Validate budgets against existing three/eight-second callers before enabling policies ([HTTP resilience guidance](https://learn.microsoft.com/en-us/dotnet/core/resilience/http-resilience)).

Proposed settings: Cache:Mode/KeyNamespace/TTLs/operation budgets, ConnectionStrings:Redis, Gateway routes/trusted proxies, Notifications:CommerceEnabled/retention/delivery and hint credentials, Observability:Enabled/ServiceName/OTLP endpoint/sampling, and explicit resilience settings. Bind/validate options at startup; feature modes must not change Commerce:ProcessingProfile. Required secret absence fails closed; an optional runtime dependency outage degrades only its feature. Use User Secrets/env for keys, never tracked credentials. Redis is private with ACL-scoped keys/commands, TLS for non-loopback deployment and no public management port. OTLP UI/ingestion and operational endpoints are restricted. No TLS bypass outside the existing isolated browser fixtures.

Local target: retain LocalDB and one broker; add one Redis container (initial proposed cap 128-256 MiB) and optionally one bounded diagnostic receiver (initial proposed cap 512 MiB). These are configuration budgets to measure, not verified footprint. Bind ports to loopback, avoid polling floods, retain bounded batches and use sequential browser stages. Full footprint on the 16 GB machine is an acceptance observation. No paid service or production HA claim.

## 8. Additive persistence and rollout

Proposed owner-local migrations, finalized against actual entities after approval:

- Core: monotonic catalog cache revision and notification intent with stable source key, recipient ID, template/version, minimal payload/fingerprint, UTC due/created/expiry, status/attempts, rowversion, lease and due/unique indexes. Cart rowversion/expiry stay intact; no new cart authority.
- Notifications: commerce notification/read state, source identity/hash, delivery attempt/audit and optional protected email simulation payload. Unique source-recipient-kind key, UTC constraints and bounded indexes. Never cross-database FK to Identity/orders.
- Inventory: only additive durable notification fact/threshold-cycle metadata if required; reuse existing owned outbox and authoritative transaction. Payments needs no new financial schema merely for telemetry/cache.
- Gateway/Redis/telemetry/hub have no business database. No migration edits, table drops, receipt renames, ownership transfer or historical data backfill by default.

Deploy additive schema/consumers first with features off; producers and notification dispatchers next; turn on notifications, then cache, then gateway profile/telemetry separately. Additive contracts must not reinterpret existing V1 enums/receipts. Publish new facts only after their consumers understand them; keep unknown-schema quarantine assertions. Do not replay old orders into customer notifications without an explicit bounded backfill decision. Stable current identities survive restart/rollback.

Rollback disables the new flags and routes browser traffic to the existing direct hosts. SQL carts and existing orders remain usable; expiring the isolated cache namespace is sufficient. Already accepted notification intents remain durable for later resumption; never purge existing commerce queues/outbox/inbox or downgrade database migrations. Restore the same keys/owned databases for retained work. No routine destructive operation is required.

## 9. Coordinated implementation and files

| Work package | Likely files/projects and focused exit check |
|---|---|
| 1. Baseline/options | Capture all 361 test names and 12 browser identities from accepted artifacts; docs/phase9/acceptance.md, baseline manifest, source/options/package review. No replacement or weakened baseline tests. |
| 2. Telemetry foundations | Host-specific logging/ActivitySource/Meter/propagation extensions in API/Web/owned hosts/Messaging/transport; focused redaction, propagation and exporter-loss tests. |
| 3. Cache correctness | Application cache ports where needed, Infrastructure catalog/cart decorators and revision hooks, core migration/options; real SQL/Redis invalidation/race/outage tests. |
| 4. Durable notifications | Core intent/dispatcher, owned Notifications contracts/storage/migration/controllers and threshold facts; HTTP/SQL replay/rollback/restart/ownership tests before UI. |
| 5. Browser notifications | Web notification facade/controllers/views/hub/internal hint receiver and self-hosted JS; HTTP security, reconnect and real browser workflows. |
| 6. Gateway/health/resilience | New Gateway project, routes/proxy security, private aggregation/admin monitoring, selective client pipelines; real proxy HTTP/WebSocket and dependency-failure scenarios. |
| 7. Acceptance/docs | Minimal infra/redis and optional observability fixtures; scripts/verify-phase9.ps1; docs/phase9/*, new accepted ADRs after approval, README/PROJECT_STATUS and interview/demo evidence. |

This is a substantial phase with seven coordinated work packages; exact duration depends on package compatibility and real SQL/Redis/browser behavior. Notifications/revocation/proxy correctness are the largest efforts. Use focused tests/builds per package and save checkpoints; no intermediate full-solution run after every edit. One final comprehensive workflow follows implementation. These paths are planned, not existing completed features.

## 10. Tests and final acceptance gates

Preserve every **361 existing .NET identity** exactly once/passing, including all 18 real RabbitMQ cases, and all **12 acceptance browser identities**. Preserve the supplemental selector/polling/denial contracts as well. Capture the Phase 9 baseline from the inspected Phase 8 evidence; checking only a total is insufficient. New test totals are discovered after implementation, never fabricated in this plan.

| Gate | Required proof |
|---|---|
| Regression/security | Full suite with zero failures/skips; baseline identity comparison; unchanged Atomic/Distributed/profile routes, role/ownership/CSRF/revocation and financial invariants |
| Redis/SQL | Real cache miss/hit/expiry; update/delete/category/variant/availability invalidation; held fill vs committed revision; two API instances; key/profile/owner isolation; cart concurrent edits/replay/expiry; Redis stop/restart/flush/corrupt data; SQL fallback and checkout revalidation |
| Gateway | Real YARP-host HTTP: direct/gateway parity, auth redirects, JWT roles/revocation/ownership, Host/forwarded-header spoof rejection, hidden internal routes, CSRF, rate limits, HTTPS and normal certificate validation; WebSocket negotiation/upgrade/reconnect; no replay of uncertain POST |
| Notifications | Real owner SQL and HTTP: commit/rollback source intents, concurrent duplicates/changed-payload conflicts, read ownership, threshold crossing/rearm, pending vs terminal truth, acceptance lost ACK, lease expiry/restart, bounded retries and audited recovery, private email simulation and no reset regression |
| SignalR/browser | Anonymous/foreign/admin group access, revoked/expired session, malicious Origin, no client-controlled group/hint publish; duplicate/missed hint reconnect recovery; inbox/read/badge; fallback when disconnected. No mocked business APIs in acceptance |
| Traces/metrics/logs | Export actual cross-owner HTTP/RabbitMQ trace/link evidence for one successful order and one compensated failure; preserve order correlation across real restart; persisted duration accounting; bounded metric labels; seeded secret/PII redaction; exporter outage cannot alter committed results |
| Health/resilience | SQL vs Redis vs broker vs receiver outage distinction; live remains process-only, detailed health private; bounded read retry/circuit-open/half-open recovery with controlled clock/transport; durable checkout still accepted during broker outage through gateway; no duplicate charge/refund/replay |
| Migration/deployment | Additive owner SQL migrations and model alignment; old migrations untouched; independent service/Gateway publications exclude foreign implementation; disabled-new-feature profile still runs; no live dataset conversion |
| Audits/resources/cleanup | Current transitive NuGet/npm audits with warnings as errors and no suppression; actual pinned image digests/license review; measured resource observation; safe uniquely owned Redis/broker/database/container/volume cleanup preserving original failure |

Concurrency tests use rendezvous and persisted SQL/cache/broker evidence, not arbitrary sleeps. Use real SQL Server/Redis/RabbitMQ for storage/network guarantees, controlled handlers only for narrowly scoped transport-policy tests. Browser waits are bounded observed conditions; retain exact terminal/financial/ownership assertions and existing local HTTPS isolation. Verify failed dependency recovery by stopping/restarting the actual fixture process/container where applicable.

Planned **scripts/verify-phase9.ps1** will orchestrate audited restore/build, all model/migration/publication gates, full .NET tests, all 12 baseline browsers, added gateway/notification/fault journeys, real export/recovery evidence and exact owned cleanup. It records phase completion only after every gate passes. If sandbox access is blocked, record the blocked gate and provide this one ordinary-PowerShell workflow when implemented; do not skip checks or claim success. The approved implementation now includes this verifier; see phase9/acceptance.md for its current evidence and limits.

## 11. Trade-offs, risks and interview explanations

| Decision/risk | Reason and mitigation |
|---|---|
| SQL-authoritative cart cache | Preserves durable writes and concurrency; costs a small SQL version read, but avoids Redis-loss data migration and hidden dual writes. |
| SQL generation invalidation | Global revision is easy to reason about and protects stale fills/restarts; high churn can reduce hit rate. Measure before finer-grained revisions. |
| Optional gateway | Demonstrates secure multi-host ingress; adds a failure hop. Keep direct recovery profile, backend authorization and strict forwarding tests. |
| HTTPS notification intent delivery | Reuses the verified owned service and works without a broker in Atomic; costs a dedicated durable dispatcher. Do not duplicate business effects or create a generic messaging framework. |
| SignalR hints | Responsive UX with no durable delivery promise; inbox queries recover missed hints and recheck authorization. Single Web instance preserves current sessions; scaling needs a separate future decision. |
| Telemetry | Makes async failures inspectable, but adds privacy/cardinality/overhead risks. Redaction, sampling, bounded export and low-cardinality metrics are mandatory. |
| Resilience | Selective reads recover transient failures; generic retries amplify outages and duplicate commands. Keep one budget/pipeline and durable mutation identities. |
| Extra local processes | Redis/diagnostic viewer add memory demand. Explicit caps, optional viewer and observed full-profile footprint protect the 16 GB target. |

Interview questions to document against the actual implementation: Why is a cache miss safe but a missing SQL receipt not? How does generation invalidation prevent a stale fill after a committed edit? Why retain SQL carts? Why does an outbox retry need a stable notification identity? Why is SignalR not durable messaging? How does a gateway preserve CSRF and owner checks? How are lost responses distinguished from failure? Why must broker degradation not block SQL-backed acceptance? How do trace links represent replay after restart without high-cardinality metric labels?

**Approval received:** the user approved this scope. Source implementation and the consolidated verifier are saved; see [progress](phase9/progress.md), [implementation](phase9/implementation.md) and [acceptance](phase9/acceptance.md). All Phase 9 gates passed in final acceptance. Phase 10 is proposal-only and requires explicit approval.
