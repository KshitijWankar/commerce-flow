# Phase 5 browser security and reports

## Browser session decisions
The Web host acts as an API client. Identity/password/financial rules stay in the API. Login obtains an API token, retrieves the current account and constructs a server-side cookie ticket. BrowserTickets serializes that ticket into a bounded in-process cache; the browser receives a Data Protection-protected opaque reference, never the JWT. Cookie is Secure, HttpOnly and SameSite Lax, with a fixed lifetime bounded by token expiry. Logout removes the stored ticket; replay cannot restore it.

Every authenticated request checks current account validity through the API. Stamp/role/activity revocation therefore takes effect without waiting for cookie expiry. An unavailable or malformed validation response fails closed and ends the browser session; this trades availability for immediate revocation. Registration/recovery/login are rate limited; unsafe MVC forms require antiforgery. Return URLs are local-only, with ModelState cleared when sanitizing GET binding.

The store is intentionally single-host for local development; restart/eviction signs users out. Multi-host deployment needs shared protected tickets, shared secured Data Protection keys and an explicit revocation/retention plan. No Redis is introduced just for this increment. Test hosts use ephemeral cryptographic keys to avoid private profile filesystem writes; application hosts use normal framework key persistence with environment-separated purposes.

## Reports and financial meaning
Application owns IAdministrationQueries; Infrastructure implements bounded SQL projections; API owns Administrator authorization. Web sends its server-held bearer token and renders explicit DTOs. The frontend never queries the database or calculates authoritative business totals.

Captured means successful Payment.Amount, including valid zero-value orders. Refunded means persisted Refund.Amount. Net simulated receipts = captured - refunded, not a claim of accounting revenue or real money. Monthly tables use completion/refund UTC dates, so a later refund appears in its processing month. Six-month missing buckets are real zero activity, not fabricated activity. Dashboard all-time totals/status/stock/customer counts are read in one serializable transaction; contention and growth should be measured before optimizing.

Lists use deterministic ordering, bounded pages and no entity exposure. Customers report only customer-role ID/email/activity. Audit reports omit free-form details and credentials. Stock reports include retirement and reservation/sold counters, with a separate movement history. Retired variants are excluded from the active low-stock headline but remain visible in inventory history.

## Teaching and interview questions
- Why keep JWTs server-side? It avoids exposing bearer credentials to browser storage or serializing them into the session cookie; a stolen reference still requires normal cookie protections and revocation.
- Why check the API account on each request? It enforces immediate session revocation, at the cost of an API dependency for authenticated pages.
- Why is client authorization insufficient? The API independently enforces Administrator role and ownership; hiding navigation cannot secure a route.
- Why use new query ports rather than generic repositories? Reports need explicit SQL projections/aggregates while existing mutation ports retain business rules.
- Why separate captures from refunds? Failed/pending payments are not receipts, and a refund must subtract once without deleting the successful payment history.
- Why test malformed responses and outages? A healthy build does not prove a frontend handles partial backend failure without leaking internals.
- What do current tests prove? The inspected normal-terminal accounts/reports milestone proves 172 executed cases, including SQL analytics. The current 139-case local selection proves unit/HTTP/session behavior only. New administration/commerce SQL and real browser assertions await final acceptance; see phase-5-progress.md.

