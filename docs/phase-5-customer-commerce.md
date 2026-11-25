# Phase 5 customer commerce milestone
Phase 5 remains in progress. This increment completes the customer-flow test coverage before administrator write workflows are expanded.

## What changed and why
Existing StoreController/cart/checkout/order views already called real backend endpoints. This increment verifies their composition across MVC, authentication, HTTP and SQL and improves the user-visible completion/error states.

Checkout now handles malformed successful responses by returning the original form, just as it handles a lost response. The original idempotency key/version/quote remain intact. This matters because an upstream request may have committed even when its response is unreadable. A retry must recover the original order, not consume the cart twice.

Shipping labels use clear names. Products with no available variant cannot submit Add to cart. Order details now show explicit confirmation/failure/cancellation/refund messages based on authoritative backend status. No monetary or lifecycle rules moved into Web.

## New tests
CheckoutRetryHttpTests (three locally executed cases) drives real MVC forms with an injected HTTP transport fault: timeout, malformed JSON, conflict. It checks exact request preservation and that overposted client totals do not reach the API command. The transport fixture is test-only; application code always uses the configured API.

CustomerCommerceMvcSqlTests (four cases awaiting successful LocalDB execution) hosts the real API and Web against a generated SQL database. Its scenarios include:
- Actual browser-form registration/login with Identity, antiforgery and server-side sessions.
- Catalog variant selection, cart add/quantity/remove and persistent SQL verification.
- Shipping validation without an order write, preserved checkout key and exact checkout replay creating one order.
- Client owner/price overposting rejection, historical prices after catalog updates and another customer's order access/cancellation denial.
- Success followed by full refund, decline, pending then failed settlement, and unpaid cancellation.
- Duplicate payment submission, order history/detail rendering, payment/refund counts, stock restoration and ledger sums.

CommerceBrowser is an HTTP form driver, not browser-engine automation. It uses real hidden form fields and manually replays cookies only because test hosts use HTTP while application cookies remain Secure. Test-only ephemeral Data Protection avoids private profile writes; production/development application key behavior is unchanged. SQL is never replaced with EF in-memory or SQLite.

## Relevant concepts
Async MVC/cancellation, record model binding and validation, Razor encoding, antiforgery, cookie ticket storage, typed DTOs, backend ownership, transactional idempotency, relational fixtures and deterministic assertions. Existing business invariants remain in the application/domain/SQL layers.

## Files
Web/Controllers/StoreController.cs; Web/Views/Catalog/Details.cshtml; Web/Views/Store/Checkout.cshtml and Order.cshtml.
Tests/CommerceBrowser.cs, CheckoutRetryHttpTests.cs and CustomerCommerceMvcSqlTests.cs.
scripts/verify-phase5.ps1; PROJECT_STATUS.md; phase-5-progress.md.

## Interview questions
- Why retry the same checkout key after a timeout? The server may already have committed. The persisted receipt recovers its order.
- Why test both MVC and API? A tested API does not prove form binding, antiforgery, cookies, hidden key preservation or redirects work.
- Why query SQL at the end? A rendered success message alone cannot prove one payment, correct snapshots, returned inventory or a consistent ledger.
- Why retain API validation after frontend validation? Clients can bypass forms, and prices/stock can change between requests.
- Why isn't this browser E2E verification? HTTP tests execute MVC rendering and requests but do not prove CSS layout, focus, browser cookie transport or JavaScript behavior. Browser QA remains a final Phase 5 gate.

