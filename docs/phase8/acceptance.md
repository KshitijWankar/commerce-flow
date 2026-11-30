# Phase 8 acceptance and verification

Status: **ALL GATES PASSED** in run 6d3868b99c724528a8fcfecb88378cc4, reviewed 2026-11-27. See [verified completion](completion.md): 361 .NET cases and all 12 browser acceptance cases passed; no gate was waived.

Run from ordinary PowerShell with the verified .NET 10 SDK/LocalDB, Node.js 20+, a running Docker Linux-container engine, available loopback fixture ports and access to NuGet/npm/Docker registries:

```powershell
.\scripts\verify-phase8.ps1
```

The script preserves operator data. It applies forward commerce/notification migrations to the existing development databases; new service migrations and destructive failure scenarios run only against internally generated disposable databases. It never exports, deletes or converts an existing Atomic stock/payment dataset. Generated broker project/vhost/user/database cleanup checks exact prefixes and generated identifiers. Broker restart tests target only that run's container and named volume.

## Mandatory gates

| Gate | Evidence and pass condition |
|---|---|
| Build | All 22 solution projects, warnings as errors |
| Dependencies | Full transitive NuGet audit for every project and npm audit; no known vulnerability, warning suppression, failed source or unexamined error |
| Models/migrations | Four context model checks, idempotent SQL scripts, real owner migration/connectivity in SQL fixtures; Atomic compatibility migration/seed |
| Independent deployments | Inventory, Payments, Notifications publication excludes foreign commerce implementation assemblies |
| Regression identity | Every one of the accepted 295 .NET identities appears exactly once and passes; all seven browser identities pass |
| New domain/HTTP/MVC | Saga 9, financial authorization 6, financial evidence contract 1, scoped service security 7, ownership/model/contracts 5, protected async MVC 3 |
| Participant SQL | 13 cases: concurrent last unit, capture/refund duplicates, cancellation fences, owner/amount conflict, receipt rollback/recovery, authoritative expiry, stale admin adjustment, durable checkout replay, multi-line atomic rejection, capture/cancel race, changed transport identity and expiry batch isolation and non-replayable unknown retry authority |
| Real broker/SQL | 18 cases: complete checkout/refund, decline compensation, last-unit race, consumer commit-before-ACK redelivery, mandatory unroutable publish, persistent retry/dead-letter/replay, pause/recovery, independent worker PID restart, broker restart with volume, pending/reordered result, deadline compensation, owned HTTP reconciliation, ordering host restart, failed SQL handoff retaining broker delivery, publish-confirm/local-recording gap, producer ACL rejection, real customer HTTP role/ownership/token/profile separation and non-replayable missing/incompatible/malformed schema quarantine |
| Browser | Five additional journeys: confirm/refund/ownership/CSRF; decline/pending settlement; broker interruption/admin adjustment/fulfillment; concurrent last unit/cancel; persisted pending expiry |
| Recovery integrity | Persisted available/reserved/sold conservation, immutable prices, one capture/refund, exact receipts, ownership, cancellation/expiry fences and actual terminal compensation evidence |
| Operational evidence | Fresh safe topology/digest/resource observation, host logs, TRX/TAP, screenshots/traces and successful generated fixture cleanup |

The accepted run passed **361 .NET cases** (109 unit, 230 integration, 18 real broker and four fixture contracts). The verifier checks class coverage and the preserved identity manifest in addition to totals. No skipped cases are acceptable. Browser acceptance includes the two selector tests and five other previously accepted real-browser journeys, plus five new Distributed journeys.

## Determinism and privacy
Business time is controlled in SQL/broker fixtures, without changing JWT wall-clock validation. Concurrency rendezvous occur before the relevant owned lock. SQL triggers are scoped to generated fixture tables and removed in finally blocks; conditional failure injection uses non-rowversion audit/movement tables so SQL Server's OUTPUT/trigger restriction does not replace the intended failure. Independent worker restart uses a real child process and fixture-only pinned certificate; broker restart keeps its actual named volume. Observable persisted/broker conditions have bounded deadlines. Polling is conditional, not a guessed wait or increased timeout to conceal failure.

The browser expiry case waits on the actual server-persisted two-minute fixture deadline. It does not rewrite participant databases or introduce an externally accessible clock/fault endpoint. Trace artifacts are ignored local test output and may contain fixture session/shipping data; do not publish raw artifacts or secrets to GitHub. Protocol and application logs exclude raw bodies/tokens; final reports record safe generated topology and correlation IDs.

The verifier writes Phase8Complete=true only after every required gate succeeds. Failed attempts retain their failing stage and reports. The final verification.json, TRX, browser, audit and recovery evidence were inspected and PROJECT_STATUS now records completion. Phase 9 requires separate approval.

Final restart-fixture update: all 357 prior identities remain required, plus four BrokerFixtureContractTests, for a current target of **361** (109 unit + 230 integration + 18 real broker + four fixture contract cases). The four fixture cases never substitute for real AMQP/SQL tests. See [restart investigation](restart-fixture-investigation.md). All 361 cases and the complete browser/security/migration/cleanup gates passed; see [completion](completion.md).
