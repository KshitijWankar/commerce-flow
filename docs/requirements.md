# Requirements
CommerceFlow demonstrates correct commerce workflows and gradual service extraction. Actors: customer, administrator, background worker. Payments are simulated; never accept real card data.

| Capability | Required behavior (planned) |
|---|---|
| Identity | Registration/login, reset, account management, admin roles, policies and ownership |
| Catalog | Categories/products/variants/images, pricing, availability, filtering, sorting, pagination and soft deletion |
| Inventory | Available/reserved/sold stock, reservations/expiry, movements, low-stock alerts, concurrency and no overselling |
| Cart | Durable cart and expiry; validate price/stock at checkout; Redis later |
| Orders | Immutable price/address snapshots, unique number, lifecycle/history and cancellation |
| Payments | Pending/success/failure simulator, idempotency, duplicate prevention, refunds and history |
| Notifications | Simulated email, in-app alerts, retries, eventual SignalR |
| Administration | Order/stock/customer/payment management, revenue/trends, audit and system health |

Quality: transactional invariants, server-side authorization, validated DTOs, cancellation, Problem Details, UTC, correlation, secret-free repository and relational tests. SQL is stock authority. Infrastructure should fit a 16 GB Windows machine; no paid cloud dependency. No unmeasured throughput/coverage claims.

Later demo acceptance: successful checkout/confirmation; two buyers contend for one unit with one winner; failed payment releases stock once; replay has no duplicate effect; temporary outage recovers or exposes terminal failure; administrator inspects analytics and correlates an order.

## Phase 1 acceptance
Eight-project Visual Studio solution, explicit inward references, SDK pin, build and foundation tests executed successfully, API liveness, MVC shell, requirements/schema/ADRs/roadmap recorded. No business-feature claims. Domain entities, SQL mappings, migrations and seeds start in Phase 2.


## Acceptance status
Phase 2 is accepted from inspected normal-terminal evidence: all eight projects built, migration/seed/connectivity verified, 66 tests passed with no failures/skips, both smoke checks passed, transitive audit clean and Pkcs 10.0.13 resolved. See phase-2-acceptance.md for exact scope and limits. Phase 3 is now accepted from the final 110/110 reports, including Identity/admin/password recovery and category/variant lifecycle. Phase 4 is accepted from inspected 156/156 passing reports, an applied additive migration, successful build/smokes and clean saved transitive audit. Phase 5 is accepted from 208 passing .NET cases and two real browser cases with clean saved audits/build/smokes. Phase 6 is accepted from 254 passing .NET cases, two focused selector checks and four real browser journeys, with successful final audits/build/model/migrations/smokes. Phase 7 extraction is proposal-only and awaits approval. See phase-3-completion.md and phase-4-acceptance.md.


