# CommerceFlow

**Commerce and order management with transactional checkout, distributed workflows, and containerized local deployment.**

CommerceFlow is an end-to-end commerce platform built with C# and .NET 10. It combines a responsive customer storefront, an administrator dashboard, and independently hosted services for ordering, inventory, payments, and notifications.

The project focuses on the engineering behind reliable commerce: SQL-enforced inventory and financial rules, idempotent operations, durable messaging, dependency recovery, secure service communication, and repeatable deployment.

> Payments and email delivery are simulations for development and technical demonstrations. No real funds, card processing, or external email delivery is involved.

[Architecture](docs/phase10/architecture.md) | [Docker deployment](docs/phase10/deployment.md) | [Windows setup](docs/windows-local-development.md) | [API documentation](docs/phase10/api.md) | [Demonstration guide](docs/phase10/portfolio.md)

## Product features

### Customer storefront

- Account registration, sign-in, password recovery, and customer-owned order access.
- Searchable catalog with filtering, sorting, pagination, product illustrations, and selectable variants.
- Persistent carts with version checks and server-calculated prices.
- Shipping details, inventory reservation, checkout, and order tracking.
- Simulated successful, declined, and pending payments, including later settlement.
- Order cancellation and full refunds before fulfillment.
- Durable notifications and SignalR hints that refresh the UI from authoritative server state.
- Responsive layouts for desktop and mobile.

### Administrator dashboard

- Dashboard summaries derived from persisted orders and simulated transactions.
- Category, product, variant, and catalog management.
- Inventory adjustments, reservation visibility, and stock movement history.
- Order fulfillment, cancellation, and refund workflows.
- Customer activation controls and audit activity.
- Distributed workflow visibility and authorized message recovery/replay tools.

## Screenshots

### Administrator dashboard

![CommerceFlow administrator dashboard](docs/images/phase10-windows-admin.png)

### Mobile storefront

<img src="docs/images/phase10-windows-storefront-mobile.png" alt="CommerceFlow responsive customer storefront" width="320" />

These screenshots show the running application with synthetic demonstration data. Product illustrations are local SVG assets with recorded [provenance](src/CommerceFlow.Web/wwwroot/images/products/PROVENANCE.txt).

## Architecture

CommerceFlow follows Clean Architecture, keeping domain rules and application use cases separate from persistence, transport, and hosting concerns. The repository contains six application hosts:

| Service | Responsibility |
|---|---|
| **CommerceFlow API** | Identity, catalog, carts, orders, checkout coordination, and customer/administrator APIs |
| **CommerceFlow Web** | ASP.NET Core MVC storefront, administrator dashboard, secure browser sessions, and live refresh hints |
| **CommerceFlow Gateway** | HTTPS ingress and YARP routing to supported Web/API routes |
| **Inventory API** | Owned stock, reservations, movement ledger, and distributed inventory operations |
| **Payments API** | Owned simulated payment authorization, capture, settlement, and refund receipts |
| **Notifications Worker** | Durable notification delivery, private mail simulation, deduplication, and refresh hints |

```mermaid
flowchart LR
    Browser[Customer / Administrator] -->|HTTPS| Gateway[YARP Gateway]
    Gateway --> Web[MVC Web]
    Gateway --> API[Commerce API / Ordering]
    Web -->|HTTPS| API
    API --> CoreDB[(Core SQL)]
    API -. Read cache .-> Redis[Redis]
    API <-->|Durable messages| Broker[RabbitMQ]
    Broker <--> Inventory[Inventory API]
    Broker <--> Payments[Payments API]
    Inventory --> InventoryDB[(Inventory SQL)]
    Payments --> PaymentsDB[(Payments SQL)]
    API -->|Scoped HTTPS delivery| Notifications[Notifications Worker]
    Notifications --> NotificationsDB[(Notifications SQL)]
    Notifications -. Refresh hints .-> Web
```

The container deployment uses one SQL Server engine with separately owned databases and runtime principals. Cross-service references use contracts and durable identities; foreign keys remain within each owner's database. Redis is a disposable read cache, while SQL remains authoritative for stock, orders, and money.

### Two checkout models

| Profile | Processing model | Purpose |
|---|---|---|
| **Atomic** | Checkout and financial operations use local SQL transactions | Default development and compact demonstrations |
| **Distributed** | Ordering coordinates independent Inventory and Payments services through a Saga, transactional outbox/inbox, and compensation | Demonstrating asynchronous workflows and recovery across service boundaries |

Atomic and Distributed use separate datasets. The distributed flow retains operation identities through retries and uncertain responses, allowing duplicate deliveries to return the original result without repeating financial or inventory effects.

```mermaid
sequenceDiagram
    participant Customer
    participant Ordering
    participant Broker as RabbitMQ
    participant Inventory
    participant Payments
    participant Notifications
    Customer->>Ordering: Checkout with cart version, quote, and operation key
    Ordering->>Ordering: Persist order, Saga, and outbox
    Ordering-->>Customer: Accepted order and tracking location
    Ordering->>Broker: Reserve inventory
    Broker->>Inventory: Apply reservation and persist receipt
    Inventory-->>Broker: Reservation outcome
    Broker->>Ordering: Advance durable Saga
    Customer->>Ordering: Choose simulated payment outcome
    Ordering->>Broker: Authorize, commit stock, and capture as Saga progresses
    Broker->>Payments: Apply financial operation once
    Payments-->>Broker: Durable financial outcome
    Broker->>Ordering: Reconcile order state
    Ordering->>Notifications: Persisted notification intent
    Notifications-->>Customer: Durable notice and UI refresh hint
```

See the [database overview](docs/database-design.md), [service ownership and deployment diagrams](docs/phase10/architecture.md), and [architecture decisions](docs/adr/).

## Technology stack

| Area | Technologies |
|---|---|
| Application | C#, .NET 10, ASP.NET Core APIs and MVC |
| Persistence | Entity Framework Core, SQL Server, Windows LocalDB |
| Identity | ASP.NET Core Identity, JWT bearer authentication, role/policy authorization |
| Messaging | RabbitMQ, durable quorum queues, transactional outbox/inbox |
| Caching and ingress | Redis, YARP reverse proxy |
| Live updates | SignalR |
| Observability | Structured JSON logging, OpenTelemetry tracing and metrics, distributed correlation |
| Delivery | Docker, Docker Compose, PowerShell deployment/operator tooling, GitHub Actions |
| Verification | xUnit, real SQL/broker/cache integration tests, Playwright browser acceptance |

## Docker implementation

Each application host has a multi-stage Dockerfile using pinned .NET 10 Linux images and a non-root application process. Build stages handle restore/publish and Web asset preparation; runtime stages contain the published application and managed health probe.

Docker Compose provides:

- Atomic and Distributed service profiles, plus development diagnostics and isolated testing overlays.
- SQL Server, Redis, and RabbitMQ with service health checks and startup dependencies.
- Private service networking and loopback-only HTTPS ingress.
- Persistent SQL, broker, Data Protection, certificate, and private notification storage.
- Per-service secret material, TLS certificates, and separately scoped database credentials.
- Explicit migration, schema/permission verification, backup, snapshot, and recovery operations.
- Resource limits and sequential application startup for a development PC.

### Run with Docker on Windows

Prerequisites: Docker Desktop in Linux container mode, Docker Compose v2, the .NET SDK specified in [global.json](global.json), Node.js 24 for asset/browser tooling, and PowerShell. Run one deployment profile at a time on a 16 GB development machine.

From the repository root, initialize the default Atomic demonstration:

```powershell
.\scripts\deploy-phase10.ps1 -Action Initialize
.\scripts\deploy-phase10.ps1 -Action ResolveSqlImage
.\scripts\deploy-phase10.ps1 -Action Build
.\scripts\deploy-phase10.ps1 -Action Prepare
.\scripts\deploy-phase10.ps1 -Action Migrate
.\scripts\deploy-phase10.ps1 -Action Seed
.\scripts\deploy-phase10.ps1 -Action ProvisionAdministrator
```

Initialization creates private deployment material once under `.local/phase10-demo`. SQL image selection records an immutable digest. Administrator provisioning prompts privately; there are no default administrator credentials.

Review and trust the generated **public CA certificate** for local browser access, then start the services:

```powershell
Import-Certificate -FilePath .local\phase10-demo\trust\ca.crt `
  -CertStoreLocation Cert:\CurrentUser\Root

.\scripts\deploy-phase10.ps1 -Action Up
.\scripts\deploy-phase10.ps1 -Action Verify
.\scripts\deploy-phase10.ps1 -Action Stats
```

Open **https://localhost:7443/**.

For the full service graph, pass `-Profile Distributed` on **every** deployment action. It selects the separate `commerceflow-demo-distributed` project and `.local/phase10-demo-distributed` state directory; use that directory's public CA certificate for browser trust.

Stop and resume the same deployment without deleting its data:

```powershell
.\scripts\deploy-phase10.ps1 -Action Stop
.\scripts\deploy-phase10.ps1 -Action Up
# For the Distributed deployment, add -Profile Distributed to both commands.
```

Keep `.local` deployment material and backups private. Shutdown retains databases, volumes, and keys. Web restart requires signing in again because browser tickets are held in memory.

The [deployment runbook](docs/phase10/deployment.md) covers image selection, profiles, certificates, credentials, resource settings, and exact operational commands.

## Native Windows development

Use Visual Studio or the .NET CLI with SQL Server LocalDB and Docker-hosted supporting dependencies. The Windows launcher manages the existing Atomic development workflow and privately prompts for administrator provisioning:

```powershell
.\scripts\local-development.ps1 -Action Setup -ProvisionAdministrator
.\scripts\local-development.ps1 -Action Start

# In another terminal:
.\scripts\local-development.ps1 -Action Status
.\scripts\local-development.ps1 -Action Stop
```

Open **https://localhost:7350/** after startup reports ready. The launcher retains existing development databases and configuration. See [Windows local development](docs/windows-local-development.md) for prerequisites, service configuration, and troubleshooting.

## Security and observability

- JWT authentication, role/policy authorization, customer ownership checks, and identity lockout.
- CSRF-protected browser mutations and secure cookie settings.
- HTTPS between containerized services with certificate chain and hostname validation.
- Distinct signing keys and owner-scoped credentials supplied through private files, environment configuration, or .NET User Secrets.
- Persistent certificate-protected ASP.NET Core Data Protection keys.
- Restricted runtime SQL permissions, with schema changes reserved for the explicit migration operator.
- Rate limiting, trusted-proxy forwarding rules, and protected internal endpoints.
- Structured logs, correlation identifiers, OpenTelemetry traces/metrics, and privacy filtering.
- Protected OpenAPI documents with authentication requirements, request/response schemas, error responses, and usage examples in the [API guide](docs/phase10/api.md).

No credentials are embedded in images or supplied as default passwords. Private simulation files remain outside the web root and public APIs.

## Reliability and recovery

CommerceFlow uses database constraints, optimistic concurrency, SQL locking, immutable order snapshots, operation receipts, and durable messaging to protect business invariants.

Recovery tooling supports explicit EF migrations, schema compatibility checks, quiesced SQL backups, cold-volume archives, restoration into new projects, exact row-content HMAC comparisons, and compatible image rollback. SQL receipts, messaging state, and encryption material are retained together.

Verified local scenarios include:

- Broker interruption followed by durable order progression.
- Redis interruption with SQL-authoritative read fallback.
- Notification and participant restart recovery.
- Exact checkout, payment, and refund request replay.
- Republished original messages without duplicate captures, refunds, stock movements, or notices.
- Four-owner cold recovery and API image rollback with retained data.

Read the [migration, backup, restore, and rollback runbook](docs/phase10/recovery.md) and [operational verification record](docs/phase10/operational-verification.md).

## Automated verification and CI

| Verification | Recorded result |
|---|---|
| Windows .NET regression | **422/422 tests passed** |
| Windows browser acceptance | **15/15 cases passed** |
| Additional container-hosted Distributed browser workflows | **5/5 cases passed** |
| Additional HTTP interruption/recovery checks | **14 checks passed** |
| Forced message replay | **81 original messages** replayed before and after cold recovery |
| Distributed recovery | **20 volumes**, **four owned databases**, **58 tables** with matching row-content HMACs |
| Compatible API image rollback | Distinct **A -> B -> A** images, authenticated access, **12 authorization/CSRF route checks**, and unchanged SQL HMACs |
| Deployment safety contracts | **17 Windows and 17 Linux checks passed** |

The [GitHub Actions workflow](.github/workflows/phase10.yml) is configured for restore/build, unit and integration tests, browser acceptance, Docker builds, dependency audits, image vulnerability scanning, SBOM generation, and deployment configuration validation. It uses pinned actions, minimal permissions, isolated fixtures, and an explicit artifact allowlist. Workflow semantics are checked with pinned actionlint tooling; Compose overlays and Linux deployment guards have dedicated validation commands.

Run the focused or Windows acceptance entry points from ordinary PowerShell:

```powershell
.\scripts\verify-phase10.ps1 -Layer Focused
.\scripts\verify-phase10.ps1 -Layer WindowsRegression
```

SQL, broker, cache, and browser scenarios use real dependencies. Test evidence is recorded under `artifacts/phase10/`; detailed platform, scope, and provenance are documented in the [verification record](docs/phase10/verification.md).

## Demonstration walkthrough

1. Browse the catalog, select a variant, and add it to a persistent cart.
2. Register a Customer account and check out using server-priced order details.
3. Choose simulated Success, Failure, or Pending and inspect the resulting order lifecycle.
4. Show cancellation or a full pre-fulfillment refund and the associated stock reconciliation.
5. Sign in as an Administrator to inspect dashboard aggregates, inventory history, and fulfillment controls.
6. Use the Distributed profile to demonstrate asynchronous progress, durable messages, interruption recovery, and idempotent replay.

[Interview scenarios and technical tradeoffs](docs/phase10/portfolio.md) explain SQL ownership, Atomic versus Distributed processing, cache authority, durable notifications, session behavior, and recovery design.

## Repository guide

| Location | Contents |
|---|---|
| `src/` | Domain, application, infrastructure, contracts, transport, and six application hosts |
| `tests/` | Unit, SQL/HTTP integration, broker, browser, and deployment safety tests |
| `tools/` | Deployment/database operator, health probe, broker setup, and telemetry verification tools |
| `infra/` | Compose profiles, dependency configuration, image recipes, and isolated verification utilities |
| `scripts/` | Development launchers, deployment, migration, recovery, audits, and acceptance tooling |
| `docs/` | Architecture, database design, API contracts, decisions, runbooks, and demonstration guides |

CommerceFlow is designed for local development, technical interviews, and demonstrations of commerce correctness and distributed systems engineering. Monetary examples use INR merchandise totals; payments and notifications remain explicitly simulated.
