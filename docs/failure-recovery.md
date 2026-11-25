# Failure recovery

## Verified Phase 4 paths
Checkout/payment/cancellation/refund commit effects, stock ledger/history, audit and durable command receipt in one SQL transaction. Failure before commit rolls back all changes. A lost response after commit is recovered by sending the identical request/key; changed payload conflicts. Original receipts are immutable; current order state comes from GET.

Payment decline releases all active reservations and records a failed order/payment. Ten-minute deadlines live in SQL. The expiry worker scans bounded batches every 30 seconds, locks/rechecks each order and retries failed batches on the next interval. Payment independently checks the deadline, so a stopped worker cannot cause late capture. Replay does not release twice.

Pending payment can settle once before expiry. Unpaid cancellation releases reservations. Confirmed pre-fulfillment cancellation records one full refund and a distinct stock return. Processing/shipped/delivered refunds are blocked until physical return evidence exists. Order locks arbitrate payment/expiry/cancel/refund races. Lock timeout/deadlock maps to conflict; callers retain operation identity when retrying.

SQL scenarios inject receipt-write failures during checkout and capture, inspect rollback, then retry. Both scenarios executed and Passed against LocalDB in the accepted Phase 4 run; see phase-4-acceptance.md. No remote provider or external funds are involved.

## Later distributed work
Outbox publication can crash after send/before marking sent; duplicates are expected. Consumer deduplication and effects must commit together before acknowledgement. Exactly-once transport is not assumed. Real external payments need provider idempotency and reconciliation because SQL rollback cannot undo a charge.

Bound messaging retries with backoff/jitter; business rejection does not retry. Exhaustion reaches a visible error/dead-letter queue. Replay preserves MessageId and dedup retention exceeds replay horizon. Persist Saga deadlines and reconcile stuck reservations/outbox/Sagas after restart.

Redis catalog failure should fall back to SQL. Cart storage needs durable/versioned semantics before Redis adoption; never silently lose accepted writes. Cached stock is never checkout authority. Circuit breakers belong around suitable remote payment/email calls. These distributed/cache mechanisms are planned, not implemented.



## Phase 5 browser recovery
Checkout retains the original request/key across timeout or malformed responses, so the customer can recover a committed order without duplicating it. Versioned admin edits require reload/review after conflicts or uncertain responses. Financial admin actions use durable actor-scoped receipts; UI button disabling is usability only, never duplicate-payment protection. API account validation fails closed and discards browser sessions on revocation or unavailable validation. The consolidated final verifier covers these paths; current acceptance status is recorded in phase-5-progress.md.
