# Phase 7 proposal — first justified service extraction
Status: **APPROVED by the user on 2026-11-26. Implemented and verified COMPLETE; see phase-7-completion.md.** See phase-7-progress.md and phase-7-acceptance.md.
Baseline: Phase 6 verified complete; 254 .NET cases, two focused selector tests and four commerce browser cases passed.

## Exact roadmap scope
docs/roadmap.md defines Phase 7: **extract justified modules with independent data ownership**. The original master prompt requires incremental extraction, an explanation of why/when, and no direct access to another service's database. It lists possible Catalog/Inventory/Ordering/Payments APIs and Notifications.Worker; it does not require all of them to be extracted in this phase.

Existing architecture/ADR 0001 identifies notification delivery as a first candidate once a concrete delivery capability exists. Inventory/payment extraction requires stable contracts, compensation/outbox/idempotency guarantees. RabbitMQ/durable Saga/outbox/inbox belong to Phase 8; Redis/YARP/order/in-app notifications/SignalR/expanded telemetry belong to Phase 9.

## Recommended approved increment
Extract the **existing password-reset delivery capability** behind IPasswordResetDelivery into a separately running Notifications.Worker with a small private HTTP acceptance surface and its own SQL database. The worker performs the same private local email simulation, now through its own persisted delivery jobs.

This is a concrete extraction recommendation, not an extra roadmap mandate. The port already exists; it does not need a new commerce notification feature to justify a service. Benefits are independent delivery failure/restart handling, explicit data ownership and a small real service boundary without splitting checkout's current atomic transaction.

Catalog, inventory, ordering and payments remain in the current API. Checkout currently holds catalog offer locks while reserving stock; changing catalog ownership requires a separately approved price/offer consistency protocol. Inventory/payment extraction will use the durable coordination scheduled for Phase 8. Broader order notifications remain Phase 9.

## Proposed architecture
```mermaid
flowchart LR
    Browser --> Web
    Web --> API[CommerceFlow.API]
    API --> CommerceDB[(CommerceFlow database)]
    API -->|private authenticated HTTPS delivery request| Notifications[Notifications.Worker / internal API]
    Notifications --> NotificationDB[(CommerceFlowNotifications database)]
    Notifications --> Mail[Private local email simulation]
```

Identity remains the only authority for accounts, reset-token creation/validation, password changes, roles and security stamps. Notifications receives a bounded delivery envelope; it cannot query Identity/order/catalog tables or change credentials. Web uses existing APIs/session tickets and never receives service credentials or a new public delivery endpoint.

Suggested projects: Notifications.Domain, Notifications.Application, Notifications.Infrastructure and Notifications.Worker. The Worker host uses ASP.NET Core for private endpoints plus BackgroundService for delivery. Small versioned HTTP DTOs live in a Notifications.V1 section of the existing transport Contracts project; no EF/domain entities cross the boundary. Tests add explicit dependency/ownership guards. No generic repository, broker, gateway or new orchestration framework is proposed.

## Contracts, persistence and security
- Internal POST /internal/v1/deliveries accepts delivery ID, supported purpose, bounded recipient/protected-token content, original UTC expiry and correlation. Acknowledgement occurs only after the service-owned SQL job commits.
- Same ID/same content returns the existing acceptance; same ID/changed content conflicts. Private status reads return safe metadata only, never recipient/token/payload. Public process liveness is separate from protected readiness/status.
- Service authenticates callers with established framework authentication, a separate audience and least-privilege submit policy. No browser token is repurposed as a service credential; no shared default key or unauthenticated loopback bypass.
- NotificationDbContext/migrations own DeliveryJobs: unique delivery ID, request fingerprint, encrypted payload, original expiry, state, attempts, next attempt/lease deadline, concurrency token and safe timestamps/error codes.
- Atomic job claiming with bounded concurrency/lease recovery, bounded retries and an explicit terminal failed/expired state; restart must not lose accepted jobs. No claim of exactly-once external email delivery.
- Treat reset envelopes as credentials: HTTPS, encrypted persisted payload using protected/environment-scoped keys, no request-body/recipient/token logging, private local files, bounded payload/lifetime, safe retention/purge policy for expired sensitive content.
- Notifications cannot validate/reset passwords. Identity token expiry/security stamps stay authoritative; the worker cannot extend validity. No tokens in HTTP status responses, screenshots or audit details.
- Remote adapter translates delivery transport failures into the existing generic forgot-password behavior. Existing disabled/unknown accounts, lockout, token single-use, account binding and session revocation remain covered. Production recovery remains explicitly unconfigured without a real production mail adapter.
- Service configured availability is separate from transient health; an outage must not make known-account requests expose different statuses/details from unknown-account requests. Constant-time behavior is not claimed.

No cross-service SQL transaction is used. This HTTP delivery seam does not move order creation/payment effects across databases or introduce Phase 8 broker/outbox guarantees.

## Data migration and rollout
1. Record an ADR and contract/ownership tests; establish the accepted 254-case/browser baseline.
2. Create the independent service/context and additive migrations for its new database. Leave all commerce/Identity tables and existing migrations unchanged; existing private mail files are not migrated.
3. Implement protected service acceptance, encrypted jobs and local simulated delivery; prove restart/replay/expiry/failure behavior against real SQL.
4. Add a remote IPasswordResetDelivery adapter with bounded request time/retries preserving a single delivery ID across uncertain acceptance responses.
5. Keep existing direct local delivery as the default compatibility profile. Enable remote delivery only through explicit configuration; select one provider, never dual-deliver automatically.
6. Verify existing 254 cases and browser journeys in compatibility mode, plus new service/profile tests and an end-to-end recovery journey through the remote delivery service.
7. Document Visual Studio multi-startup configuration and a consolidated verify-phase7.ps1 using current caches and isolated generated test databases/processes.

Rollback: choose the original local adapter, stop new remote submissions, and retain/expire previously accepted service jobs safely. Do not delete databases, tables, records or cryptographic keys as rollback. Any destructive operation needs separate approval.

Development uses two databases on the same SQL Server LocalDB engine, fitting the resource constraint without another database server. Both local processes may run as the same Windows user; this provides code/config ownership boundaries, not a claim of physically separate database privileges. Deployment documentation must specify separate least-privilege service principals.

## Risks and controls
| Risk | Required control |
|---|---|
| Sensitive reset data crosses a new boundary | Private authenticated HTTPS, protected payload/key storage, expiry and log/file privacy tests |
| Service accepts a job but response is lost | Durable request ID/fingerprint and replay tests; no regenerated ID during that retry |
| Delivery outage leaks account existence | Preserve generic forgot responses for eligible/unknown/disabled accounts; safe adapter exception handling |
| Worker crashes or two workers compete | SQL claim/lease/concurrency rules, restart/replay tests and bounded attempts |
| Email succeeds before completion is recorded | Explicit at-least-once effects limitation; idempotent local simulation and future provider deduplication where supported |
| New service accesses commerce data | Separate context/connection/project references and architecture/configuration tests |
| Existing demos need extra infrastructure | Preserve local profile; remote profile uses one extra .NET host and existing LocalDB |
| Extraction grows into distributed checkout | Keep current commerce transaction boundary; separately approve future ownership/coordination changes |

## Proposed acceptance criteria
- All **254 existing .NET identities**, both focused selector cases and all four commerce browser identities retained and passing; zero failures/skips.
- New service builds/runs independently; owns only its database/context/migrations and cannot use commerce persistence through application code.
- Delivery endpoint rejects anonymous, wrong-audience and insufficient-scope callers; payload/expiry validation and no credential leakage.
- Same request ID replay is safe; changed payload conflicts. Lost acknowledgement, concurrent workers, delivery failures, expiration and restart recovery produce correct persisted job states/counts.
- Real SQL migration/upgrade/transaction tests; no in-memory substitute. No destructive data movement.
- Existing Identity token/account/stamp/lockout/security behavior is unchanged in both delivery profiles. Failure/unavailability retains generic responses.
- Real browser password recovery through the remote delivery profile succeeds; existing customer/admin workflows remain operational.
- Offline/failed notification delivery does not change checkout/payment/order state or bypass current ownership checks.
- Fresh NuGet/npm audits cover every project/dependency in the expanded solution; warnings-as-errors remain. No fixed eight-project audit gate is silently reused for a larger solution.
- One final verification command produces fresh .NET/browser/security/service/migration evidence. Focused checks during implementation; no routine milestone approval stops after scope approval.
- README, status, ADR, database/API/architecture/recovery documentation and actual screenshots/results updated accurately.

The user approved this first extraction and acceptance scope. Current implementation/actual checks are in phase-7-progress.md. Full acceptance is verified in run ed606703aaec46809c7c87cf3dd93a20. Phase 8/9 functionality remains outside this increment.
