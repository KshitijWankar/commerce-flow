# CommerceFlow

A portfolio e-commerce/order-management project focused on data integrity, business rules and gradual service extraction.

**Status:** Phases 1–4 complete; **172/172** tests passed in the accepted Phase 5 accounts/reports milestone. Remaining Phase 5 source is implemented and awaiting consolidated SQL/browser acceptance. Phase 5 is **not complete**. [Current checkpoint](docs/phase-5-progress.md), [project status](PROJECT_STATUS.md).

## Implemented behavior
- Identity registration/login, signed JWTs, account ownership, role/policy authorization, lockout and secure password recovery.
- Catalog search/filter/sort/pagination and protected versioned category/product/variant/inventory management.
- Inventory reservations, ledger history, optimistic concurrency and SQL locking.
- Persistent versioned carts, server-side price/stock checks and atomic multi-line checkout.
- Snapshot orders/lifecycle/history, idempotent simulated payments, pending settlement, failure/expiry release and pre-fulfillment full refunds.
- Customer order ownership and administrator fulfillment.

The responsive MVC storefront connects account, cart, shipping, checkout, simulated payment and order workflows to the API. Administrator editors cover products/categories/variants, inventory, fulfillment/refunds, customer activation and audit activity. Dashboard aggregates use persisted transactions. Product illustrations are original local SVGs with persisted selection and [provenance](src/CommerceFlow.Web/wwwroot/images/products/PROVENANCE.txt). No real card data or funds are accepted. New SQL/browser assertions await the final acceptance run.

## Stack and architecture
C#/.NET 10, ASP.NET Core API/MVC, EF Core/Identity/JWT 10.0.15, SQL Server LocalDB and xUnit. Eight projects enforce dependency direction; module schemas and additive migrations preserve data. SQL transactions coordinate the current local payment simulator. No unnecessary service/infrastructure is running.

```mermaid
flowchart LR
    Client["JWT API client"] --> API
    Web["MVC / secure server-side sessions"] --> API
    API --> Application
    API --> Infrastructure
    Infrastructure --> Application
    Application --> Domain
    Application --> Contracts
    Infrastructure --> SQL["SQL Server / module schemas"]
```

```mermaid
sequenceDiagram
    participant C as Customer
    participant A as API / Commerce use case
    participant S as SQL Server
    C->>A: Checkout(cart version, quote, key, shipping)
    A->>S: Transaction: validate/lock offers + stock
    A->>S: Order snapshots + reservations + ledger + receipt; clear cart
    S-->>A: Commit
    A-->>C: Order awaiting payment
    C->>A: Simulated payment(outcome, key)
    A->>S: Transaction: order lock + receipt check
    alt success before deadline
        A->>S: Capture stock; confirm order; persist receipt
    else decline or expiry
        A->>S: Release stock; fail payment/order; persist receipt
    end
    S-->>A: Commit
    A-->>C: Original operation result
```

[Database ERD](docs/database-design.md), [architecture](docs/architecture.md), [trade-offs/ADR](docs/adr/0005-atomic-commerce-and-simulated-payments.md).

## Run and verify
Windows: Visual Studio 2026 with ASP.NET workload, SDK 10.0.403 and running (localdb)\MSSQLLocalDB. Open CommerceFlow.sln in Visual Studio. Use Windows Integrated Authentication; no committed password/signing key/default administrator. Final browser acceptance requires Node.js 20+ (24.18.1 inspected); it uses installed Microsoft Edge, or downloads isolated Chromium when Edge is absent.

From ordinary PowerShell in the repository root:

```powershell
& .\scripts\verify-phase5.ps1
```

This uses shared .local/packages and .local/npm caches, audits both dependency graphs, builds all projects, checks/applies additive migrations, seeds catalog/roles, executes the entire C# suite and checks both hosts. It preserves every accepted 172-case test identity and requires at least 208 passing C# cases, zero failures/skips and real HTTPS desktop/mobile browser acceptance. The browser fixture provisions its own random administrator/database and cleans up only generated fixture resources. Fresh TRX, audit, browser reports and actual screenshots are written under artifacts/phase5. Phase5Complete becomes true only if every gate succeeds. No migration-creation flag or separate browser command is required.

For normal development:

```powershell
dotnet dev-certs https --trust
dotnet run --project src/CommerceFlow.API --launch-profile https
# Second terminal:
dotnet run --project src/CommerceFlow.Web --launch-profile https
```

Configure Jwt:SigningKey through User Secrets/environment (Base64 of at least 32 cryptographically random bytes). Use printed HTTPS URLs. The verification script's temporary key is not retained as application configuration. Public routes: /health/live and /api/v1/catalog. [API contracts](docs/api-contracts.md) list authenticated commerce/management routes.

Development reset mail is private under LocalApplicationData/CommerceFlow/PasswordResetOutbox, outside Git/web root. Production reset needs a delivery adapter. Simulator payments are enabled by default only in Development; explicitly configured demonstrations must never be presented as real commerce.

To provision your own administrator, configure CommerceFlowAdmin:Email and CommerceFlowAdmin:Password in API User Secrets or environment, then run the API once with --environment Development --provision-admin=true. No default credentials exist. Adding --seed-demo=true also seeds catalog and produces an approved/declined demo through the real commerce use cases; it requires explicit provisioning credentials, replays existing demo receipts and refuses to replace a nonempty cart. Do not pass passwords as command-line arguments. Start both API and Web HTTPS launch profiles to use browser sessions; Web's CommerceApi:BaseUrl must match the API HTTPS URL.

## Evidence
- Phase 2: 66/66 passed, including ten real SQL Server persistence/concurrency cases.
- Phase 3 final: 110/110 passed, including all password recovery/lifecycle completion tests; clean saved all-project transitive audit, migrations and smoke checks.
- Phase 4 accepted: 156/156 passed (75 unit, 58 real SQL Server, 23 HTTP), zero failures/skips; every original 110 case passed again.
- Phase 4 migration/model/build/seed/smokes passed. Inspected full TRX and the all-eight-project online transitive audit: no known vulnerabilities reported. Evidence: artifacts/phase4/verification.json, completed 2026-11-25T12:34:49.7402193Z. Earlier sandbox attempts remain historical failures, superseded by successful normal-terminal execution.
- Accepted Phase 5 accounts/reports: 172/172 passed, zero failures/skips; build/smokes/audit passed (artifacts/phase5/verification.json, 2026-11-25T16:02:54.4159484Z).
- Current implementation: full build zero warnings/errors; 139 selected local tests passed (83 unit, 56 HTTP/session), model/script/JavaScript checks passed. 208 cases discovered with all 172 baseline identities retained. SQL/browser execution and fresh online audits remain pending; discovery is not execution.

Warnings-as-errors and NuGet security auditing remain enabled. Resolved Pkcs is patched 10.0.13. No coverage/performance/deployment figures are claimed.

## Guides and limitations
- [Phase 3 acceptance and Q&A](docs/phase-3-completion.md)
- [Phase 4 implementation, concepts, files and interview Q&A](docs/phase-4-commerce.md)
- [Phase 4 acceptance checklist](docs/phase-4-acceptance.md)
- [Phase 5 acceptance matrix](docs/phase-5-acceptance.md), [administration decisions and interview Q&A](docs/phase-5-administration.md), [browser security and reports](docs/phase-5-security-and-reports.md)
- [Order lifecycle](docs/order-state-machine.md), [failure recovery](docs/failure-recovery.md), [testing](docs/testing-strategy.md)
- [Phase 2 evidence](docs/phase-2-acceptance.md), [security remediation](docs/phase-2-security-remediation.md), [roadmap](docs/roadmap.md)

Current totals are merchandise subtotals in INR. Refunds are full and pre-fulfillment; no physical returns, tax/shipping calculation or remote gateway exists. Images use curated assets rather than arbitrary uploads; customer management cannot grant roles or reveal passwords. Browser tickets are single-host and restart invalidates sessions. Generated Swagger/OpenAPI, Redis/RabbitMQ/Saga/outbox/YARP, expanded telemetry and Docker/CI remain later roadmap work. Receipts need a retention policy and ledger loading needs measured scaling work. Phase 5 final acceptance is pending; Phase 6 has not started.

Screenshots are intentionally not fabricated: the final browser run captures admin-overview.png, customer-order.png and mobile-catalog.png in its unique artifacts/phase5/browser-* directory. Review those actual captures before selecting portfolio images. New browser tests exercise real APIs/SQL without mocked routes; the self-signed HTTPS exception applies only to the local test browser.






Phase 5 continuation: 113 selected non-SQL tests pass locally; 172 cases are discovered with the accepted 162 retained. New administration SQL analytics awaits ordinary-terminal execution through scripts/verify-phase5.ps1. [Current progress](docs/phase-5-progress.md) and [security/report decisions](docs/phase-5-security-and-reports.md). This is not final Phase 5 acceptance.

Latest Phase 5 accepted milestone: 172/172 passed in ordinary PowerShell, including SQL analytics, with clean audit and successful build/smokes. Current customer MVC/SQL journey increment: 116 selected non-SQL tests pass, 179 discovered, full new SQL verification pending. See [customer milestone](docs/phase-5-customer-commerce.md) and [current progress](docs/phase-5-progress.md). Phase 5 remains incomplete.
