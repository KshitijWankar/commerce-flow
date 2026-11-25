# ADR 0005: atomic commerce in the modular monolith
Date: 2026-11-25
Status: Accepted and verified in Phase 4 (156/156 passed; inspected normal-terminal evidence).

## Context
Cart checkout crosses catalog, ordering, inventory and payments. These capabilities share a SQL database and the payment gateway is a local simulator. Introducing RabbitMQ/Sagas now would add recovery paths before local invariants are demonstrated.

## Decision
Keep a narrow ICommerce application port and SQL-specific orchestration in Infrastructure. Use one local transaction per checkout/payment/cancel/refund, stable stock update-lock order, rowversions and database constraints. Transaction-owned SQL application locks arbitrate missing carts, command keys and order lifecycle operations. Store durable command receipts alongside effects. Keep domain rules independent of EF.

Persist carts in SQL with optimistic client versions and server-validated quote/stock. Snapshot order prices/address. Allow one payment and one full pre-fulfillment refund per order; failed orders require new checkout. Pending simulator payments use a separate settlement command. Preserve captured stock history through a Returned movement. Permit free orders with explicit zero payment/refund records.

## Consequences
Atomicity is understandable, testable and resource efficient, but uses SQL Server-specific locking and shared deployment/data boundaries. Command receipts need retention policy; loading complete stock ledger histories will need measured optimization. Account references remain logical to preserve existing Phase 2 records. Production simulator is off by default.

Later extraction replaces cross-module SQL atomicity with durable outbox/Saga/idempotent consumers; external charges require provider idempotency and reconciliation. This ADR does not claim distributed exactly-once processing.

## Validation
The full suite passed through verify-phase4.ps1: 75 unit, 58 SQL Server and 23 HTTP cases. This includes concurrency/duplicate requests, ledger consistency, fault rollback/recovery, ownership and existing-data migration upgrade. Build, migration/model checks, smokes and saved online audit passed. See phase-4-acceptance.md for exact artifacts and the evidence checklist.


