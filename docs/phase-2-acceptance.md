# Phase 2 acceptance — verified complete

Accepted 2026-11-25 after inspecting saved execution evidence produced in ordinary Windows PowerShell. Phase 3 was explicitly authorized by the user after acceptance.

## Evidence inspected
- artifacts/phase2/verification.json: completed at 2026-11-25T10:34:39.7969577Z, build passed, migration generated/applied, host smoke passed, 66 tests passed, zero failed.
- TRX directory: artifacts/phase2/tests-a52c7bebbf0840f7a3a6173a08715a7c.
- Unit TRX: phase2_net10.0_20261125160428.trx: 54 total/executed/passed, zero failed/notExecuted.
- Integration TRX: phase2_net10.0_20261125160437.trx: 12 total/executed/passed, zero failed/notExecuted (ten SQL Server cases plus two HTTP cases).
- Migration source/designer/snapshot: 20261125103358_InitialPersistence.
- artifacts/phase2/vulnerabilities.json: NuGet.org source, all eight projects, no vulnerable direct/transitive packages reported.
- Resolved assets for Infrastructure/API/IntegrationTests: EF SqlServer 10.0.15, SqlClient 6.1.7, Pkcs 10.0.13.

The agent reviewed external execution evidence; it did not independently connect to the user's LocalDB or execute SQL tests inside the restricted session.

## Confirmed SQL Server cases — all Passed
| Test | Evidence |
|---|---|
| Concurrent_last_unit_requests_have_exactly_one_winner | Two independent context requests released together; one reservation succeeds; Available=0/Reserved=1/Sold=0; one reservation, two ledger entries |
| Stale_inventory_snapshot_rolls_back_reservation_and_ledger_inserts | Two preloaded snapshots; losing save throws concurrency exception; no losing reservation/movement persisted |
| Terminal_action_round_trips_and_replay_preserves_ledger: capture | Captured stock persists; replay does not add another movement |
| Terminal_action_round_trips_and_replay_preserves_ledger: release | Stock restored once; replay leaves ledger unchanged |
| Terminal_action_round_trips_and_replay_preserves_ledger: expire | Expiry restores stock once; replay leaves ledger unchanged |
| Failed_foreign_key_write_rolls_back_stock_and_ledger | Invalid order reference rolls back reservation, counter and movement writes |
| Database_constraint_rejects_negative_stock | SQL CHECK rejects negative availability and preserves ledger consistency |
| Shipping_lines_and_history_round_trip_without_following_price_changes | Historical price/address and transition history survive SQL round-trip and catalog price edit |
| Migrations_apply_and_can_be_applied_again | Real database connectivity, migration applied and repeated application has no pending migration |
| Seed_rerun_preserves_modified_prices_and_records_one_opening_balance | Seed reruns preserve edited price and avoid duplicate opening entries |

Ledger reconciliation in these tests sums signed available/reserved/sold deltas and compares them with persisted counters. This verifies the tested single-stock scenarios. It does not claim full multi-line checkout, distributed deduplication, exhaustive race coverage or load/performance guarantees.

## Migration and implementation review
The initial migration creates catalog, inventory and ordering schemas and nine tables. It contains restrictive foreign keys, unique slugs/SKU/order numbers, order/variant line uniqueness, reservation uniqueness, filtered ledger action/opening indexes, decimal(18,2), UTC/status/quantity/delta constraints and rowversion concurrency columns. Shipping values are owned columns on Orders; line prices/names/SKUs are immutable snapshots. Down removes child tables before principals.

Reservation persistence begins a local transaction and reads stock with parameterized UPDLOCK/ROWLOCK SQL, including the ledger required by current domain rules. Domain Reserve changes counters and appends its movement. EF tracks the reservation, inserts and update in the same transaction. rowversion provides stale-write detection. ROWLOCK is only a hint; it is not the correctness guarantee.

Full ledger loading and single-stock operation are explicit current limits. Later checkout must acquire multiple stock rows in consistent order and commit all lines together. Payment/ownership evidence is not inferred from an order state transition.

## Security closure and audit limits
The former Pkcs 9.0.4 dependency is absent from the inspected resolved graph. All three affected projects resolve Pkcs 10.0.13, listed as patched for both reported advisories. The saved full transitive audit reports no known vulnerabilities. Warnings-as-errors and NuGetAudit true/all/low remain enabled, without suppression.

A new audit was attempted during acceptance review but failed because the session forbids NuGet sockets. Therefore the clean-audit claim is tied to the saved normal-terminal run, not a new live scan. Repeat the online audit as part of subsequent verification; no audit is a guarantee against future advisories.

## Interview preparation
1. Why use both update locks and rowversion? Update locks serialize reserve decisions for a stock row; rowversion also catches stale tracked edits through other paths.
2. Why a ledger as well as counters? Counters answer current availability; signed movements explain it and support reconciliation. This is not event sourcing.
3. Why preserve price/address snapshots? Current catalog/account changes must not rewrite the purchase agreement.
4. Why no generic repository? EF already provides tracking/unit-of-work; a narrow reservation service owns the transaction behavior that matters.
5. Why real SQL Server tests? In-memory providers cannot prove SQL Server locking, rowversion, CHECK/FK constraints or transaction rollback.
6. Do these tests prove exactly-once delivery? No. They prove selected local persistence/replay scenarios; durable message/request deduplication and distributed recovery remain later work.

