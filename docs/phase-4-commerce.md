# Phase 4: carts, checkout, orders and simulated payments

Phase 4 accepted from inspected normal-terminal evidence: 156/156 executed/passed, zero failures/skips, including all 29 SQL commerce scenarios and the real Identity/HTTP/SQL journey. Build/migration/model/seed/smokes passed and the saved online transitive audit is clean across all eight projects. See phase-4-acceptance.md. Phase 5 awaits approval.

## What and why
Customers maintain a durable cart, review a server-calculated quote, create an order that reserves every line, then simulate payment. Failure/expiry releases stock; pre-fulfillment cancellation either releases unpaid reservations or refunds captured amounts and returns stock. This provides a reviewable business workflow beyond CRUD.

Concepts: encapsulated C# aggregates, immutable record DTOs, decimal money, async/cancellation, TimeProvider, dependency injection, EF backing-field mappings and shadow rowversions, SQL transactions, locks, unique/check constraints and idempotent command receipts.

## Files and responsibilities
- Domain/Cart/ShoppingCart.cs: bounded quantities/lines, merge/remove, UTC expiration.
- Domain/Payments/Payment.cs: pending/terminal payment and full captured refund rules.
- Domain/Inventory: append-only Returned movement and Captured -> Returned reservation; existing release/capture rules preserved.
- Contracts/Commerce: validated commands and wire DTOs with no client owner/amount/state fields.
- Application/Commerce/ICommerce.cs: narrow commerce use-case port.
- Infrastructure/Commerce/SqlCommerce.cs: SQL orchestration, ownership, atomic receipts/audit and deadlines.
- Infrastructure/Commerce/ReservationExpiryWorker.cs: bounded expiry scan every 30 seconds.
- Infrastructure/Persistence/Configurations/CommerceMappings.cs, DbContext and Phase4Commerce migration: actual schema/constraints.
- API/Controllers/CommerceControllers.cs, ApiHost and ApiExceptionHandler: authenticated routes, policies and Problem Details.
- CommerceRuleTests, Phase4CommerceSqlTests, Phase4CommerceHttpSqlTests and Phase4AuthorizationHttpTests.
- scripts/verify-phase4.ps1: one ordinary-PowerShell verification entry point.

## Cart and quote
One SQL cart per logical customer, up to 100 distinct variants, quantity 1..1000. Adding/updating sets the total line quantity. Edits use an eight-byte SQL rowversion encoded as Base64. A transaction-owned customer cart lock also serializes creation when no row exists. A fresh read or mutation clears an expired cart (30 days from last edit); an expired checkout conflicts. Expiry is lazy and does not delete historic orders.

Cart prices are current catalog prices. SHA-256 fingerprints the ordered lines, quantities, price, names/SKUs, active flags and INR. Checkout rejects a changed quote until the customer reviews it again. This hash detects stale offers; it is not a signed price authorization. Checkout derives every amount from SQL, regardless of submitted fields. Available stock is advisory in a cart and rechecked during checkout.

## Checkout transaction
1. Lock cart, then scoped command key; replay an already committed receipt before inspecting the consumed cart.
2. Validate cart version, non-empty/live cart and active offers.
3. Hold shared product/variant locks in stable order so administration cannot change price/retirement mid-checkout.
4. Lock stock rows with UPDLOCK in stable stock-ID order. Recheck every line and apply the existing domain reservation logic.
5. Insert immutable order lines/address, reservations, ledger movements and Pending -> InventoryReserved -> PaymentPending history.
6. Clear cart and write receipt/audit, then commit once.

Any rejected line/database fault rolls back the entire transaction, including the cart and receipt. A failed request is not cached as success; it can retry with the same key after the cause is corrected. Stock rowversions and database constraints remain defensive checks. No process-only lock is relied on.

## Payment and idempotency
POST payment accepts only a simulator outcome (Success/Failure/Pending) and key. No card fields or real funds exist. The API defaults the simulator on only in Development; Commerce:EnableSimulatedPayments can explicitly disable/enable it for demonstrations. Never expose it as a real payment provider.

Transaction-owned per-order locks serialize payment, cancellation, refund, expiry and fulfillment. An operation key is scoped by customer and operation, case-sensitive (binary SQL collation), 8..80 ASCII letters/digits/_.:-. A canonical request hash binds the order and payload. Same key/same request returns the original committed DTO; a changed payload conflicts. The receipt and all effects commit together. Unique Payment.OrderId and Refund.PaymentId/OrderId constraints stop a second charge/refund under a different key.

One payment record per order is an intentional simulator rule: a failed order requires a new checkout. Pending payment is settled through the separate settle command; another first-payment request conflicts. A retried original Pending request remains Pending even after settlement; GET order provides current state.

Success captures all live reservations and confirms. Failure releases all, marks payment Failed and order Failed. At the exact ten-minute reservation deadline a requested success instead fails. Expiry worker scans at most 100 orders per batch, reacquires the order lock/rechecks state, expires/releases all lines and fails any pending payment. Restarts do not lose deadlines because they are in SQL. Worker errors are logged and retried on the next interval. Payment checks deadlines even when the worker is down.

## Cancellation, refunds and lifecycle
- Unpaid Pending/InventoryReserved/PaymentPending: release any active reservations, fail pending payment if present, Cancelled.
- Confirmed before processing: full refund equal to captured amount, one Returned movement per line (Available +qty, Sold -qty), Refunded.
- Processing/Shipped/Delivered: API rejects cancellation/refund until a physical-return workflow can establish eligibility.
- Failed/Cancelled/Refunded: terminal; exact command replay remains successful, another financial command conflicts.
- Administrator fulfillment allows only Confirmed -> Processing -> Shipped -> Delivered; it cannot set arbitrary payment states.
The pure domain graph retains Delivered -> Refunded for future accepted returns. The current application deliberately does not expose that transition without return evidence.

All money is INR decimal(18,2), merchandise subtotal only. Zero-price products/orders are explicitly supported with zero-valued payment/refund records. Taxes/shipping fees/discounts/partial refunds/multiple attempts are not implemented. Order SKU/name/price/quantity/address are snapshots, independent of later catalog changes.

## Ownership and security
Authenticated subject supplies customer identity; routes never accept a customer ID for carts/orders. Only Customer role can shop; only Administrator role can fulfill. Another customer's order is 404 for details and financial operations, and histories are owner-filtered. DTOs omit authoritative money, actor and status inputs. Personal responses are no-store. Existing JWT revocation and management policies remain in force. IDs are logical cross-module references, consistent with the existing order design; account hard deletion is not exposed. There is no new destructive backfill or Identity FK.

## Trade-offs and limitations
SQL Server application locks are database-scoped and release on transaction disposal. They simplify missing-cart/idempotency/per-order arbitration, while coupling orchestration to SQL Server. Stock row locks remain necessary for different orders competing for one SKU. Shared database/process keeps the simulator atomic. A real provider cannot join this transaction: later work needs provider idempotency, outbox, reconciliation and Saga compensation. No exactly-once distributed claim is made.

Transaction lock timeout is 10 seconds; contention/deadlock produces a conflict so a caller can retry with the same operation identity. No unbounded automatic retry or framework retry strategy wraps these explicit transactions. Full movement collections currently load with affected stocks, keeping ledger logic consistent but requiring optimization after measuring growth. Receipts are retained; pruning needs an explicit replay-retention policy.

## Interview questions
- Why does a cart not reserve stock? Abandoned carts should not remove inventory; checkout performs the authoritative reservation.
- Why both rowversions and SQL locks? Versions reject stale client/admin writes; locks coordinate multi-row/all-or-nothing checkout and serialize money operations.
- How is a lost checkout response recovered? Resend the exact request/key; the durable receipt returns its original order even though the cart is now empty.
- Why is a new key insufficient to charge twice? The order lifecycle, per-order lock and unique OrderId on payments enforce business identity beyond request identity.
- Why return stock instead of releasing a captured reservation? Release is legal only while reserved. A distinct return debits Sold and records an auditable reversal.
- What if payment and expiry race? Both acquire the same order lock; payment rechecks the stored deadline before capture.
- What if the receipt insert fails after capture changes? They share one SQL transaction; capture, payment, history and receipt all roll back.
- What changes with a remote gateway? SQL rollback cannot undo a remote charge. Provider idempotency/reconciliation and durable compensation become necessary.
- Why keep the original pending result on replay? Idempotency answers the original operation; current order state is obtained separately.
- What do the tests prove? Selected SQL races/rollback/business scenarios after actual execution; compilation and test discovery alone prove neither concurrency nor runtime SQL validity.


