# Phase 4 acceptance checklist

Phase 4 COMPLETE. Inspected the successful normal-terminal verification completed 2026-11-25T12:34:49.7402193Z: artifacts/phase4/verification.json, vulnerabilities.json and both TRX reports in commerce-tests-ca2f9150eb974e4789f2ffd25e482e07. 156/156 passed, zero failures/skips. Phase 5 has not started and awaits approval.

## Requirements to scenarios
All SQL names below are in Phase4CommerceSqlTests unless another class is stated. All 29 SQL commerce cases and the real Identity/HTTP/SQL journey below executed and Passed in the accepted run.

| Requirement | Implemented proof scenario |
|---|---|
| Persistent carts, quantity/merge/remove/clear and lazy expiry | Cart_persists_merges_edits_removes_and_expires_without_reserving_stock |
| Cart creation race and stale writes | Concurrent_cart_creation_and_stale_edits_preserve_one_cart |
| Atomic checkout, history, historical prices/address | Checkout_is_atomic_replayable_and_preserves_price_address_and_history_snapshots |
| Changed quote/retired product protection | Changed_price_or_retired_offer_rejects_stale_checkout_without_side_effects (two cases) |
| Empty/stale/forged checkout and unavailable quantity | Empty_stale_or_invalid_checkout_and_unavailable_cart_quantity_create_no_order |
| All-line rollback on shortage; retry failed request | Insufficient_multi_line_checkout_rolls_back_and_same_key_can_retry_after_restock |
| Two buyers/one unit; no overselling; ledger reconciliation | Concurrent_checkout_of_last_unit_has_one_winner_and_no_overselling |
| Repeated concurrent checkout | Concurrent_identical_checkout_replays_one_committed_order |
| Successful payment, duplicate replay/payload/order/key checks | Successful_payment_replays_concurrently_without_duplicate_charge_or_capture |
| Duplicate payment with different keys | Different_concurrent_payment_keys_still_create_only_one_payment |
| Failed payment releases all stock once | Failed_payment_releases_every_line_once_and_cannot_be_refunded |
| Pending payment/settlement and frozen receipts | Pending_payment_settlement_is_idempotent_and_original_response_remains_frozen |
| Failed pending settlement | Failed_pending_payment_settlement_releases_stock_and_rejects_later_success |
| Expiry/deadline/pending failure and repeatable batch | Reservation_expiry_at_exact_deadline_restores_inventory_and_fails_pending_payment (two cases) |
| Expiry/payment race | Expiry_racing_payment_never_captures_expired_reservations |
| Unpaid cancellation and pending-payment cancellation | Unpaid_cancellation_restores_stock_and_replays_without_double_release (two cases) |
| Full paid cancellation/refund and single stock return | Captured_pre_fulfillment_cancellation_or_refund_returns_full_amount_and_stock_once (two cases) |
| Concurrent refund protection | Concurrent_refunds_with_different_keys_do_not_over_refund_or_restock_twice |
| Capture/cancel race | Payment_racing_cancellation_finishes_cancelled_or_refunded_with_all_stock_restored |
| Lifecycle/fulfillment and no unsupported late refund | Fulfillment_enforces_transitions_and_rejects_refunds_without_physical_return_evidence |
| Order ownership/detail/history/financial operations | Ownership_filters_details_history_payment_and_cancellation |
| Checkout database failure/rollback/recovery | Receipt_database_failure_rolls_back_checkout_cart_stock_order_and_ledger_then_retry_recovers |
| Capture database failure/rollback/recovery | Receipt_failure_during_payment_rolls_back_capture_and_retry_succeeds |
| Free orders/zero-value records | Zero_total_checkout_payment_and_refund_remain_valid_auditable_operations |
| Upgrade preserves prior orders/reservations/ledger | Additive_commerce_migration_preserves_existing_orders_reservations_and_ledger |
| Real Identity + HTTP workflow, ownership, overposting and administrator policy | Phase4CommerceHttpSqlTests.Real_identity_checkout_payment_refund_and_http_ownership_rules |
| Missing credentials/role separation/invalid bodies/simulator disabled | Phase4AuthorizationHttpTests (four Passed cases in the full run) |
| Pure cart/payment/refund/return invariants | CommerceRuleTests (12 Passed cases in the full run) |

Stock scenarios reconcile signed ledger sums against available/reserved/sold counters. The original SQL persistence tests remain intact. The original complete order transition matrix remains in the domain suite.

## Earlier executed local checks
- [x] Eight-project build, zero warnings/errors.
- [x] Generated/reviewed additive Phase4Commerce migration and idempotent SQL.
- [x] EF pending-model check: no changes.
- [x] Selected tests: 98 passed (75 unit, 23 HTTP), zero selected failures/skips; artifacts/phase4/local-review.
- [x] API/Web smoke checks: HTTP 200.
- [x] Discovery: 156 cases; all 110 Phase 3 cases retained.
- [x] verify-phase4.ps1 syntax checked; fresh run paths, baseline and critical-scenario gates implemented.
- [x] No new packages, audit suppressions, infrastructure or unrelated refactors.

## Accepted execution gates
- [x] Online restore/audit across all eight projects: no known direct/transitive vulnerabilities or audit failures.
- [x] Apply 20261125121601_Phase4Commerce on Windows-authenticated LocalDB without losing existing records.
- [x] Full suite: all 156 current cases executed/passed, zero failed/skipped, including 58 SQL Server cases.
- [x] All original 110 cases explicitly matched as Passed.
- [x] Full commerce SQL migration/race/ledger/recovery/ownership assertions passed.
- [x] API/Web smoke checks passed in the same verification workflow.
- [x] Inspect new verification.json, vulnerabilities.json and unique TRX reports; then mark Phase 4 COMPLETE.

To repeat verification from ordinary PowerShell:

    & .\scripts\verify-phase4.ps1

The script writes a success summary only after gates pass. No migration-generation flag is needed. If a stage fails, retain its reports/error and fix it before rerunning. Earlier sandbox SQL fixture failures (50/0x89c50118) and audit socket errors remain historical artifacts. Acceptance uses the successful ordinary-PowerShell reports, not those failed attempts.

Recruiter demonstrations can repeat the named SQL scenarios for success, last-unit contention, decline release, duplicate requests and injected failure/recovery. Browser journeys, notifications and analytics are later phases and are not claimed.



