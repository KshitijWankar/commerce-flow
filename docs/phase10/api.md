# API usage and authorization

Core, Inventory, Payments and Notifications generate OpenAPI from actual endpoint/DTO metadata using Microsoft.AspNetCore.OpenApi 10.0.15. Request schemas retain validation constraints; operations describe bearer authentication, named authorization policies and common errors. The documents themselves are protected and blocked by the public Gateway. They are not an anonymous administration API or a public Swagger endpoint. [ASP.NET Core transformer documentation](https://learn.microsoft.com/aspnet/core/fundamentals/openapi/customize-openapi?view=aspnetcore-10.0) describes the generator used here.

| Host | Private document | Required authorization |
|---|---|---|
| Core API | `/openapi/v1.json` | `FulfillOrders` (current Administrator account) |
| Inventory | `/openapi/v1.json` | `read` (inventory machine scope) |
| Payments | `/openapi/v1.json` | `read` (payments machine scope) |
| Notifications | `/openapi/v1.json` | `ReadDelivery` (delivery read scope) |

Use the explicit loopback diagnostics override or an authorized internal client for Core documentation. Authenticate through the normal API with an existing administrator; retain the token only in memory and do not publish it or paste it into screenshots. There is no bundled CDN viewer. Inventory/Payments/Notifications documents remain internal and require their separately scoped service credentials. Generated documentation authorization and schema generation have a focused real HTTP/JWT test; packaged TLS delivery remains pending live verification.

## Supported public operations

Anonymous catalog reads use `/api/v1/catalog/categories`, `/api/v1/catalog/products` and `/api/v1/catalog/products/{id}`. Registration and login use `/api/v1/auth/register` and `/api/v1/auth/login`; bodies are `{ "email": "synthetic@example.test", "password": "<privately supplied>" }`. Registration returns an AccountDto with id/email/roles; login returns AccessTokenDto with accessToken/expiresAtUtc/tokenType. Do not use example passwords as defaults. Lockout, length/complexity constraints and a 20-per-minute authentication limiter remain enforced.

```powershell
# After the generated CA is explicitly trusted and the lab is running:
Invoke-RestMethod 'https://localhost:7443/api/v1/catalog/products'
# $loginBody must come from private operator input, never a committed file.
$session=Invoke-RestMethod 'https://localhost:7443/api/v1/auth/login' `
  -Method Post -ContentType application/json -Body $loginBody
$headers=@{Authorization='Bearer '+$session.accessToken}
Invoke-RestMethod 'https://localhost:7443/api/v1/accounts/me' -Headers $headers
```

In **Atomic**, Customer-role JWTs access `/api/v1/cart` and `/api/v1/orders`; administrators use protected `/api/v1/admin/...` operations. Tokens are signed, issuer/audience/expiry validated and checked against the live account/security stamp and roles. A customer cannot obtain another customer's order by guessing an identifier; hidden resources return 404. Administrator status alone does not give a customer role or disable ownership rules.

Get the cart first. A cart response contains `id`, `version` (base64 row version), `quote` (64-character uppercase digest), `expiresAtUtc`, `items`, `total` and `currency`. Set an item with `PUT /api/v1/cart/items/{variantId}` and `{ "quantity": 1, "version": "<current cart version>" }`. The returned cart supplies the next version/quote. Checkout uses `POST /api/v1/cart/checkout`:

```json
{
  "idempotencyKey": "synthetic-checkout-operation-001",
  "cartVersion": "<version from the last cart response>",
  "quote": "<quote from the last cart response>",
  "shipping": {
    "recipient": "Demonstration customer",
    "line1": "42 Test Road",
    "line2": null,
    "city": "Pune",
    "region": "MH",
    "postalCode": "411001",
    "countryCode": "IN"
  }
}
```

Placeholders deliberately are not valid payload values; obtain actual versions and quotes from the API. CheckoutDto returns orderId/orderNumber/status/total/reservationExpiresAtUtc/currency. Pay the resulting order at `POST /api/v1/orders/{id}/payment` with `{ "idempotencyKey": "synthetic-payment-operation-001", "outcome": "Success" }`. Outcomes are `Success`, `Failure`, or `Pending`, all simulated. Never provide card/bank details. Reuse the **same identity and payload** for uncertain retries. Changing the idempotency key can create a different business operation; HTTP receipt alone is not proof of final financial success.

In **Distributed**, use `/api/v2/commerce/...` and the protected `/api/v2/commerce/admin/...` family on its distinct dataset. Accepted commands return 202 and an operation location; poll the existing operation/order resource until its durable terminal state is known. Core ordering cannot directly update Inventory or Payments tables. Calling a commerce route for the wrong profile returns 409. See generated operation schemas and [the interaction diagram](architecture.md).

MVC uses server-side tickets in Secure/HttpOnly host cookies; every state-changing form requires an antiforgery token. Bearer API clients do not receive a CSRF exemption for MVC forms. Gateway strips cookies on API forwarding and Authorization on Web forwarding. Web restart requires login again. Internal notification hints carry empty refresh signals, not tokens or order/payment payloads.

## Common errors

| Status | Meaning and response |
|---|---|
| 400 | Validation/antiforgery failure; fix the request, retain intentional operation identity |
| 401 | Missing, expired, revoked or otherwise invalid authentication |
| 403 | Role or machine scope insufficient |
| 404 | Missing or hidden resource; do not infer another customer's ownership |
| 409 | Stale version, conflicting payload, contention or wrong profile; reload authoritative state |
| 429 | Rate-limited; avoid automatic mutation replay |
| 500/503 | Unexpected/dependency failure; retain the original operation identity and reconcile |

Core business errors use Problem Details with safe code/retryable/traceId extensions where applicable; framework validation uses ValidationProblemDetails. Not every 401/403/404 framework response has a JSON body. Application source remains authoritative for route-specific response semantics. Generated error descriptions do not change server behavior or claim every status can occur on every endpoint.
