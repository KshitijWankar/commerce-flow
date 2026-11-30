# Failure recovery

## Verified Phase 4 paths
Checkout/payment/cancellation/refund commit effects, stock ledger/history, audit and durable command receipt in one SQL transaction. Failure before commit rolls back all changes. A lost response after commit is recovered by sending the identical request/key; changed payload conflicts. Original receipts are immutable; current order state comes from GET.

Payment decline releases all active reservations and records a failed order/payment. Ten-minute deadlines live in SQL. The expiry worker scans bounded batches every 30 seconds, locks/rechecks each order and retries failed batches on the next interval. Payment independently checks the deadline, so a stopped worker cannot cause late capture. Replay does not release twice.

Pending payment can settle once before expiry. Unpaid cancellation releases reservations. Confirmed pre-fulfillment cancellation records one full refund and a distinct stock return. Processing/shipped/delivered refunds are blocked until physical return evidence exists. Order locks arbitrate payment/expiry/cancel/refund races. Lock timeout/deadlock maps to conflict; callers retain operation identity when retrying.

SQL scenarios inject receipt-write failures during checkout and capture, inspect rollback, then retry. Both scenarios executed and Passed against LocalDB in the accepted Phase 4 run; see phase-4-acceptance.md. No remote provider or external funds are involved.

## Distributed recovery principles (implemented in Phase 8)
Outbox publication can crash after send/before marking sent; duplicates are expected. Consumer deduplication and effects must commit together before acknowledgement. Exactly-once transport is not assumed. Real external payments need provider idempotency and reconciliation because SQL rollback cannot undo a charge.

Bound messaging retries with backoff/jitter; business rejection does not retry. Exhaustion reaches a visible error/dead-letter queue. Replay preserves MessageId and dedup retention exceeds replay horizon. Persist Saga deadlines and reconcile stuck reservations/outbox/Sagas after restart.

Redis catalog failure should fall back to SQL. Cart storage needs durable/versioned semantics before Redis adoption; never silently lose accepted writes. Cached stock is never checkout authority. Circuit breakers belong around suitable remote payment/email calls. The SQL/broker mechanisms are implemented and verified in Phase 8; Redis/cache/circuit-breaker expansion remains proposed Phase 9 work.



## Phase 5 browser recovery
Checkout retains the original request/key across timeout or malformed responses, so the customer can recover a committed order without duplicating it. Versioned admin edits require reload/review after conflicts or uncertain responses. Financial admin actions use durable actor-scoped receipts; UI button disabling is usability only, never duplicate-payment protection. API account validation fails closed and discards browser sessions on revocation or unavailable validation. The consolidated final verifier covers these paths; current acceptance status is recorded in phase-5-progress.md.

## Phase 6 local reliability hardening
Expiry errors are isolated to each selected order transaction and logged with order ID before processing other candidates; the returned count includes commits only. Cancellation propagates and the existing worker stops cleanly. Direct connection failures fail the batch and retry at the next existing timer tick. Persistent candidate failures stay visible/active for later retry and operator remediation; no durable work queue/fairness guarantee is introduced.

Customer/admin financial failures now retain the original validated command/key in an escaped antiforgery-protected recovery form. Success requires a coherent matching-order response; timeout/malformed/service failure is uncertain, not proof of rollback. Inspect the current order or explicitly resend the same command. No automatic retry/new key or bearer token is stored in the browser. API restart recovery uses existing durable receipts; Web restart still requires login.

New tests hold actual SQL locks, synchronize contenders at the stock-command boundary, inject transactional receipt/movement faults and discard committed HTTP responses through test-only transport. These scenarios passed the full Phase 6 SQL/browser verification: 254 .NET cases, two focused variant checks and four real browser journeys, zero failures/skips. Evidence and limits are in phase-6-completion.md. This does not claim exhaustive interleaving, OS-crash or external-charge recovery.

## Verified extraction
Phase 7 extracted the existing password-reset delivery port into an independently owned notifications database/worker. Real SQL/HTTPS replay, restart, retry, expiry and browser recovery passed; core commerce retains its local transaction. See phase-7-completion.md.

## Phase 7 verified delivery recovery
Acceptance commits an encrypted owned job and safe audit before acknowledgement. A lost HTTP response replays the same ID/fingerprint. Worker claiming commits a lease before IO; completion must hold the current lease. Failed attempts schedule 5/10-second retries, at most three attempts, then clear credential payload. Original expiry is never extended. Cancelled/failed hosts leave leases for later reclaim; persisted private key rings are required to decrypt after restart.

Local simulation writes one stable job filename via atomic rename and verifies matching content on replay. A crash after file write/before SQL completion can therefore recover without another simulation file. This is not a real external email exactly-once guarantee. Terminal payloads are erased, and expired simulation files are removed on worker sweeps. A stopped worker cannot purge until resumed; Identity independently enforces token expiry/stamp validity.

Main commerce transactions do not enlist the new database. Remote delivery outage preserves generic forgot responses; the Local adapter remains a reversible configuration choice with no dual delivery. No broker, transactional outbox or Saga is introduced. See ADR 0008 and phase-7-implementation.md for tested boundaries/limits.

Phase 7 private-file recovery also removes crash-left temporary credential files: writes use exact delivery-GUID/random-GUID names, and the sweep removes only those older than sixteen minutes. Active and unrecognized files are preserved. Final local retention tests passed; full service/SQL/browser acceptance passed in run ed606703aaec46809c7c87cf3dd93a20.

Phase 8 recovery is implemented and verified: per-owner SQL outbox/inbox, uncertain payment reconciliation, cancellation fences, durable retries/quarantine and process-restart acceptance. See phase8/completion.md. Distributed cannot fall back to Atomic writes for accepted distributed orders.


## Phase 8 distributed recovery
Phase 8 is **verified complete**: 361 .NET tests and 12 browser acceptance cases passed, including real SQL/RabbitMQ/restart gates. Atomic remains the default. See [completion evidence](phase8/completion.md), [implementation](phase8/implementation.md), [ADR 0009](adr/0009-distributed-commerce-saga.md), [owned migration/local profiles](phase8/local-development.md) and [acceptance](phase8/acceptance.md). [Phase 9](phase9/completion.md) is also verified complete.

## Phase 9 verified recovery additions

Redis failure bypasses read cache under a bounded budget; SQL checkout remains authoritative. Revision/rowversion keys make old fills unreachable after committed edits. Never fall back from a Distributed order to Atomic authority.

Committed notification intents survive dependency outages and retry their original IDs. The owned store deduplicates identical facts and rejects changed payloads. Leases are committed before network/file I/O; conditional completion and stable files permit replay after a lost response or restart. Six exhausted attempts remain visible for protected reasoned/versioned replay. Hints and telemetry are best-effort; inbox data and commerce commits never depend on them. A connected broker with old unpublished work is delayed, not proof of healthy processing.

Configuration rollback disables new producers/cache/ingress/export without deleting financial records or existing intents. See [implementation](phase9/implementation.md), [rollout](phase9/configuration.md) and [required actual restart/failure evidence](phase9/acceptance.md). Phase 9 final run 0bd4fee4d7e444b2a217a1e0dcce2674 passed these tested restart/outage/replay/privacy scenarios; [completion and limits](phase9/completion.md). Quiesced packaged backup/restore and image rollback are Phase 10 proposal work and are not yet verified.
