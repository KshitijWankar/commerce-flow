# Phase 8 verified completion

Status: **COMPLETE**, reviewed 2026-11-27. Phase 9 is proposed only and requires user approval.

The ordinary-PowerShell run **6d3868b99c724528a8fcfecb88378cc4** completed at **2026-11-27T07:17:10.6418874+00:00**. The root verification report and its matching run report both record Phase8Complete=true. This review inspected saved evidence; it did not rerun the suite or claim sandbox SQL/Docker execution.

## Acceptance evidence

| Gate | Inspected result |
|---|---|
| .NET TRX | **361 passed, zero failed/skipped**: 109 unit, 230 integration, 18 real SQL/RabbitMQ and four broker-fixture contracts |
| Identity preservation | Each of the **295** accepted Phase 7 identities and all **357** pre-restart-fix identities appears exactly once and passes |
| Required distributed classes | 13 participant SQL, 18 broker/SQL, seven service-security, five model/ownership, three MVC and four fixture-contract cases present and passed |
| Baseline browsers | Two selectors + four commerce + one Remote password recovery = **7 passed** |
| Distributed browsers | Confirmation/refund/CSRF/ownership; decline/pending settlement; broker outage/admin fulfillment; last-unit contention/cancel; persisted pending expiry = **5 passed** |
| Supplemental browser contracts | Three ownership-denial transport and three bounded polling checks passed; these are additional checks, not part of the 12 acceptance-case baseline |
| Build and models | Report records all 22 projects built and four EF models aligned; four nonempty idempotent owner migration scripts retained |
| Publication | Inventory, Payments and Notifications entrypoints present; no foreign core implementation or other participant persistence assembly in inspected publication boundaries |
| Dependency auditing | Saved NuGet transitive report covers **22 projects**, no reported vulnerability entries or errors; npm metadata reports **zero vulnerabilities at every severity** |
| API/Web smoke | Passed in final report |
| Broker/recovery | All 18 real broker/SQL scenarios passed, including routing/ACLs, publish-confirm gap, commit-before-ACK, durable retry/quarantine/replay, compensation/reconciliation and real worker/broker restart |
| Cleanup | cleanup.json Passed=true for this run's generated Compose owner; running container correctly required no unpause; no cleanup events/errors reported |

Evidence paths relative to the repository:

- artifacts/phase8/verification.json
- artifacts/phase8/acceptance-6d3868b99c724528a8fcfecb88378cc4/verification.json
- Same acceptance directory: test-results/*.trx, vulnerabilities.json, cleanup.json, four *-migrations.sql scripts, independent publication directories, broker fixture/resource/log and worker logs.
- artifacts/phase8/browser-0725e4d94ee440eba1b4ef290befdc13: baseline browser reports, variant TAP and npm-audit.json.
- artifacts/phase8/distributed-browser-1828fb49b21e40e09bb0c2962955555d: representative 1/1 then remaining 4/4 TAP/reports, combined five-case report, startup readiness, transport/polling checks and private traces/screenshots.

Raw traces and worker artifacts can contain fixture data or credentials and remain ignored local evidence. Do not publish them wholesale. Historical failed runs are retained; this successful final run supersedes their incomplete status.

## Verified architecture and important limits

Atomic remains the default, with one local SQL commerce transaction and no RabbitMQ requirement. Distributed is opt-in against a separate dataset. Commerce owns Identity/catalog/cart/orders and the SQL Saga. Inventory and Payments own separate databases, local effects, ledger/financial receipts and messaging records. Notifications retains its separately owned password-reset delivery database/HTTPS contract.

Each distributed transaction commits business effects and SQL outbox/inbox state locally. Publisher confirms do not mean business completion. A crash between publication and local recording or between consumer commit and broker acknowledgement can duplicate delivery; transport and business identities prevent duplicate simulated financial effects. Durable cancellation fences, deadlines, compensation and authenticated owned-state reconciliation handle uncertainty instead of cross-database rollback. The UI distinguishes acceptance, intermediate Saga phases and terminal outcomes.

Verified migrations include the additive DistributedCheckout, ReliableRecovery, WorkflowAuthority mapping and DistributedReceiptOperationLength updates in core; InventoryOwnership/ReliableRecovery in Inventory; PaymentsOwnership/ReliableRecovery/WorkflowAuthority in Payments; and the retained NotificationDelivery migration. Existing migration files, operation names, identities and SQL history were preserved. No live Atomic-to-Distributed dataset cutover was performed.

The broker image is recorded by registry digest in the run report. Single-node RabbitMQ, shared-user LocalDB, simulator-only funds, single-host browser tickets and bounded local fixtures do not establish production HA, production principal isolation, performance benchmarks or external-payment exactly-once processing. Web restart still requires login. API/worker restarts recover committed business work. Redis, YARP, expanded notifications/SignalR and telemetry remain unimplemented Phase 9 proposals.

See [implementation](implementation.md), [acceptance](acceptance.md), [failure investigations](progress.md), [interview explanations](interview.md) and [Phase 9 proposal](../phase-9-plan.md).

## Accurate portfolio statements

- Implemented an opt-in distributed .NET 10 checkout with independently owned SQL Server Inventory and Payments services, RabbitMQ messaging and an explicit durable SQL Saga.
- Verified outbox/inbox replay, compensation, reconciliation, concurrency and real process/broker restart recovery with 361 passing .NET tests and 12 passing browser acceptance cases.
- Preserved the Atomic checkout profile, all 295 prior .NET test identities and seven existing browser cases while adding distributed workflows.

These describe local verified behavior, not a production deployment, measured throughput or real payment processing.
