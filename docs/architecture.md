# Architecture

Current system: eight-project layered modular monolith. Phases 1–4 accepted. Phase 4 passed 156 tests, including 58 SQL Server cases; exact evidence is in phase-4-acceptance.md.

```mermaid
flowchart LR
    Browser --> Web["MVC shell; journeys in Phase 5"]
    Clients["JWT API clients"] --> API
    API --> Application
    API --> Infrastructure
    Infrastructure --> Application
    Application --> Domain
    Application --> Contracts
    API --> Contracts
    Web --> Contracts
    Infrastructure --> SQL["SQL Server: module schemas"]
```

Domain owns encapsulated framework-independent rules. Application defines narrow account/catalog/management/commerce ports. Infrastructure implements Identity stores, EF queries and SQL orchestration. API composes dependencies, validates DTOs, authenticates JWTs and enforces policies. Contracts contains wire records; Web references only Contracts. No generic repository duplicates DbContext.

Identity stays in Infrastructure. JwtBearer validates signature/issuer/audience/lifetime, then SQL verifies current account activity, stamp and roles for immediate revocation. This deliberately trades authentication availability/query cost for revocation. Private local reset mail is Development only; production needs a delivery adapter.

Customer commerce routes derive owner from authenticated subject, with Customer and Administrator fulfillment policies. SQL transactions join checkout/order/reservations/ledger/cart/receipts/audit, then simulated payment/capture or release/refund. See ADR 0005 and phase-4-commerce.md for lock order and idempotency.

Browser authentication/journeys are future Phase 5 work: prefer secure HttpOnly cookies and CSRF-protected forms with explicit API propagation; do not store bearer tokens in browser local storage. The MVC host currently remains a shell.

## Extraction gates
Notifications is a candidate for independent retries once real delivery exists. Extract inventory/payments only after invariants and failure recovery are proven. Ordering will own durable orchestration. Catalog extraction needs a deployment/scaling reason. Separate services own databases/credentials; external IDs replace cross-service joins/FKs. YARP becomes useful with multiple API hosts.

Later replace local atomic coordination with durable Saga/outbox/idempotent consumers. Delivery can duplicate; deduplication and effects commit together. External payments require provider idempotency and reconciliation. No distributed exactly-once guarantee is claimed.

## Trade-offs and resources
Shared database/process simplifies consistency/debugging and fits the initial API/Web/LocalDB setup, but couples releases and failures. Extraction adds latency, eventual consistency and recovery complexity. Redis/RabbitMQ/tracing backends remain later optional infrastructure, with no paid cloud dependency or unmeasured performance/memory claims.


