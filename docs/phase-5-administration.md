# Phase 5 administration implementation

## What and why
This increment completes editable management workflows over the existing API. A dashboard becomes useful when an operator can correct stock, maintain offers, progress an order and investigate an action without bypassing the same business rules customers use. No frontend directly writes SQL.

## Design and C# concepts
MVC controllers bind explicit validated request records, await bounded HttpClient operations with cancellation and render DTOs. Razor encodes dynamic text and generates antiforgery inputs. Global unsafe-request validation and role attributes protect MVC; the API independently authorizes every operation. Dependency injection resolves explicit application ports, not generic repositories or controller-owned business logic.

EF rowversion bytes travel as Base64 versions, and Identity ConcurrencyStamp protects customer edits. Stale writes return conflict and require reload/review; the UI never silently replaces the original version. SQL SaveChanges transactions persist aggregate changes with audit/ledger records. Stock adjustments affect available units only and validate zero/underflow/total overflow before mutation.

IAdminCommerce is a separate authority boundary. Its implementation shares the existing cancellation/refund transaction rather than invoking the customer API with a forged customer identity. Order.CustomerId and Refund.CustomerId remain the owner. History/audit and captured-stock return movements record the administrator. Unpaid releases retain existing movement shape and OrderId; cancellation history/audit identify the operator. Receipt keys use admin-cancel/admin-refund and the authenticated actor, avoiding collisions with customer receipts. This preserves existing locking, uniqueness, replay and eligibility rules.

Customer enable/disable uses the existing scoped Identity DbContext and a transaction with the audit. UpdateSecurityStampAsync revokes prior JWTs; browser validation fails closed on the next request. Reactivation does not resurrect old credentials. Administrator/self targets cannot be mutated through customer support. There is no role-grant or password-reveal form.

Products/variants retire rather than deleting historical references. Categories are deleted only when unused, including no retired product references. SKU/slug identities remain stable. Product illustration keys are whitelisted locally and persisted through a separate optional ProductImages relation, preserving old records and upgrade inserts without inventing mandatory values. The product rowversion protects image edits. No arbitrary URL/file upload surface exists.

Dashboard captured/refunded/net amounts are simulated merchandise receipts, not accounting revenue. Orders link financial details and customer pages; activity links bounded safe metadata/correlation rather than exposing arbitrary audit JSON. System status checks real SQL connectivity and pending migrations.

## Important files
See [file map](phase-5-progress.md). Key entry points: Web/Controllers/AdminManageController.cs, API/Controllers/AdminEditingController.cs, Infrastructure/Administration/SqlManagement.cs, Identity/AdminCustomers.cs and Commerce/SqlCommerce.cs. Tests exercise rendered MVC commands, independent API authorization, real SQL transactions and real browser forms.

## Trade-offs
- Current monolith SQL transactions give strong local integrity; no artificial distributed transaction/Saga is introduced.
- Single-host session tickets trade restart continuity for a bounded simple secure local implementation. Shared protected storage is needed before horizontal hosting.
- Full pre-fulfillment refunds are supported; physical returns and partial financial adjustments require separate business evidence/rules.
- Curated original artwork gives legal offline assets and safe image management; it does not claim merchant upload support.
- Browser fixtures use real HTTPS and SQL; HTTP test drivers are useful targeted coverage but do not establish browser cookie behavior.

## Interview questions and answers
1. **Why secure both MVC and API?** MVC prevents inappropriate page access/CSRF, while independently callable APIs must authorize the real principal and resource themselves.
2. **How does a stale stock form behave?** The original rowversion is checked at save; the transaction rejects conflict, leaving counters/ledger unchanged. Reloading requires explicit operator review.
3. **Why a signed adjustment rather than a stock setter?** A delta with reason/actor preserves reconciliation and cannot rewrite reserved/sold history.
4. **Does idempotency mean exactly-once delivery?** No. Durable scoped receipts and unique constraints prevent duplicate local effects for replayed commands. Network responses can be lost; the same command identity must be retried.
5. **Why keep administrator identity separate from customer ownership?** Refund accounting still belongs to the purchaser; audit evidence must identify the person who authorized the action.
6. **How are old sessions revoked?** Identity security-stamp changes invalidate API tokens; Web validates through the API on each authenticated request. Reactivation does not restore the old stamp.
7. **Why not allow arbitrary order status editing?** Inventory/payment side effects require validated use cases. Fulfillment only exposes the next legal shipping step.
8. **How do tests prove integrity?** SQL tests assert persisted owner/state, unique refund/release, audit actor and ledger totals after real HTTP forms; existing contention/rollback tests remain. Only actually executed reports count as evidence.
9. **Why additive image storage?** An optional dependent table preserves existing product rows and old upgrade scenarios; restricted asset keys avoid untrusted remote-media handling.
10. **What remains unverified?** The complete Phase 5 SQL/browser suite passed the inspected final run. New Phase 6 reliability scenarios require their own final execution; see phase-6-progress.md.

## Verification
[Acceptance matrix](phase-5-acceptance.md) lists gates and the single final command. [ADR 0006](adr/0006-administrator-authority-and-product-artwork.md) records the decision. Phase 5 is verified complete; Phase 6 acceptance remains pending.
