# API contracts

Implemented routes use explicit Contracts DTOs, async SQL operations/cancellation and Problem Details. Entity models are never returned directly. Generated Swagger/OpenAPI tooling is still pending.

## Public and Identity routes
- GET /health/live: process liveness only, not database readiness.
- GET /api/v1/catalog/products and /products/{id}, /categories: active catalog reads. Parameters: page 1..10000, pageSize 1..100, search <=100 chars, categoryId, sort=name|price-asc|price-desc.
- POST /api/v1/auth/register: Customer registration (201); login: short-lived JWT.
- /api/v1/accounts: authenticated account/self-service operations.
- POST /api/v1/auth/password/forgot: generic 202; /password/reset: validated reset, 204. Production recovery requires a delivery adapter.
See phase-3-identity.md and phase-3-completion.md for all Identity/admin DTOs. Phase 3 final evidence is 110/110 passed.

## Protected management
/api/v1/admin categories/products/variants/inventory require Administrator policies. DTOs include Base64 rowversions for edits. Category removal is unused-only; catalog retirement preserves references. Stock receipts/threshold changes and audits are transactional.

## Customer commerce (Phase 4 verified)
All routes require authenticated Customer role, derive owner from sub, and return no-store personal responses. An administrator without Customer role cannot shop.

| Method/path | Body / result |
|---|---|
| GET /api/v1/cart | CartDto: id, version, quote, expiresAtUtc, items, total, currency |
| PUT /api/v1/cart/items/{variantId} | quantity (1..1000), version; sets total line quantity |
| DELETE /api/v1/cart/items/{variantId} | JSON {version}; returns current cart |
| DELETE /api/v1/cart | JSON {version}; clear and return cart |
| POST /api/v1/cart/checkout | idempotencyKey, cartVersion, quote, shipping; CheckoutDto with orderId/number/status/total/deadline |
| GET /api/v1/orders | page/pageSize; owner-filtered OrderPageDto |
| GET /api/v1/orders/{id} | OrderDto with immutable lines/address/history, current payment/refund |
| POST /api/v1/orders/{id}/payment | idempotencyKey, outcome=Success/Failure/Pending |
| POST /api/v1/orders/{id}/payment/settle | idempotencyKey, outcome=Success/Failure; requires existing pending payment |
| POST /api/v1/orders/{id}/cancel | idempotencyKey, reason (1..256); unpaid release or paid pre-fulfillment refund |
| POST /api/v1/orders/{id}/refund | idempotencyKey, reason; full Confirmed pre-fulfillment refund only |

Shipping fields: recipient/line1/optional line2/city/region/postalCode/countryCode (uppercase ISO two-letter format). Cart line fields include variantId, sku, name, quantity, current unitPrice, available and availableForSale. Currency INR; totals are server-computed merchandise subtotals.

Cart version is Base64 of eight SQL rowversion bytes. Quote is a 64-character uppercase SHA-256 fingerprint supplied by cart GET/edit; it detects changed offers and never authorizes a client price. Checkout atomically reserves every line and consumes the cart. This command returns 200 plus Location pointing to the order, consistently for committed replays.

Keys: 8..80 ASCII letters/digits/_.:-, first character alphanumeric, case-sensitive, scoped by customer/operation. Same exact request/key replays original result; changed payload or another order under that key conflicts. Replay can contain an original Pending state; GET order returns current state. Only one payment and full refund per order is supported.

Payment responses contain id/orderId/amount/state/orderStatus/reason. Cancellation/refund responses contain orderId/status/refundId/refundedAmount. Simulator is enabled by default only in Development; when disabled, payment/settlement return 503. No card information or real payment provider is accepted.

## Administrator fulfillment
POST /api/v1/admin/orders/{id}/fulfillment requires Administrator policy; body {action: Process|Ship|Deliver}. Only Confirmed -> Processing -> Shipped -> Delivered is allowed, 204 on success. It cannot set payment/financial states. Processing/shipped/delivered refunds require a future physical-return workflow.

## Errors and replay
Validation 400; missing/invalid credentials 401; insufficient role 403; missing/invisible owned resource 404; stale version/quote, stock, lifecycle or idempotency conflict 409. SQL deadlock/application-lock timeout is a retryable conflict with the same operation identity. Unexpected database failures return generic 500 without SQL/secret details and roll back the local transaction. Ownership is checked before receipt lookup.

Later integration contracts will use versioned message ID/time/correlation/causation envelopes and immutable fact payloads. No RabbitMQ/event endpoint, outbox or exactly-once delivery guarantee is implemented in this phase.



## Phase 5 administrator editing and activity
All routes below require Administrator and return no-store responses. Body versions remain original concurrency tokens; stale writes return 409. API authorization is independent of MVC navigation/antiforgery.

| Method/path under /api/v1/admin | Body / behavior |
|---|---|
| PUT products/{productId}/variants/{variantId} | name, price, version; SKU unchanged; 204 |
| POST inventory/{id}/adjustments | delta (nonzero signed int), reason, version; available stock only; 204 |
| GET customers/{id} | id/email/active/version/editable; version is ConcurrencyStamp, never SecurityStamp |
| PUT customers/{id}/state | active, version, reason; revokes old sessions; rejects self/administrator targets; 204 |
| GET orders/{id} | order/payment/refund/history and CustomerId; administrator scope |
| POST orders/{id}/cancel | idempotencyKey, reason; unpaid release or full pre-fulfillment refund |
| POST orders/{id}/refund | idempotencyKey, reason; confirmed pre-fulfillment only |
| GET reports/products, reports/categories | bounded deterministic pages, including retired product references |
| GET reports/resources/{id}/audit | resource-scoped safe audit metadata and correlation |
| GET reports/health | actual SQL connectivity and pending-migration state |

Existing category/product create/update/retire, variant add/retire, inventory receive/threshold and fulfillment routes remain. CreateProductRequest/EditProductRequest accept optional imageKey from product|keyboard|hub|headphones. Omission preserves existing selection; arbitrary URLs/file paths are rejected. Catalog DTOs project the stored key; local fallback handles legacy missing images. Product mutations guard the image change with the product rowversion. OrderDto.CustomerId is the actual owner, not the admin actor.

Admin command receipt scope is authenticated actor + admin-cancel/admin-refund + key. Financial ownership and customer routes are unchanged. Read current order after a replay to obtain its latest lifecycle. Forms do not expose arbitrary status transitions or partial/late refunds.
