# Phase 7 progress and history

**COMPLETE**: accepted run ed606703aaec46809c7c87cf3dd93a20 passed 295 .NET cases and all seven browser checks, zero failures/skips, with clean audits/build/migrations/publication/smokes. See phase-7-completion.md for inspected evidence. Phase 8 proposal awaits approval; implementation has not started.

## Historical implementation checkpoints
The following preserved notes describe earlier attempts. Their pending/failure statements are superseded by the accepted completion evidence above; they are not the current acceptance state.

## Preserved baseline
Phase 6 accepted run 55a6137a17ca476391ac99ccf7b1a39b verified 254 .NET cases, two selector checks and four commerce browser journeys. Those identities remain mandatory. No source test was skipped, removed or weakened.

## Implemented
Four independently layered notification projects, versioned delivery DTOs, owned SQL context/migration, authenticated/rate-limited internal API and readiness, encrypted durable jobs/audit, bounded lease/retry/expiry, atomic private file simulation/retention, Remote adapter with distinct machine credential and HTTPS validation, Local compatibility default and explicit production-mail unavailability. Commerce transaction/model ownership remains unchanged.

SQL tests cover migration/ownership, six simultaneous duplicate submissions, concurrent workers, hash/owner conflicts, acceptance audit rollback, completion-write failure after file side effect, cancellation/lease recovery, bounded retries and expiry/purge. Real TLS/HTTP/SQL recovery tests cover lost acknowledgement, persisted key-ring/host restart, password reset/stamp revocation, generic outage behavior and unchanged commerce data. Browser verification retains all six accepted checks, then runs an additional remote recovery journey with real APIs/SQL/private delivered mail. Event-driven file watching uses a bounded deadline, not arbitrary sleeps.

## Files and decisions
See phase-7-implementation.md for exact files/concepts/interview Q&A and ADR 0008. Existing API adds only profile composition/machine credentials; existing Infrastructure implements the existing delivery port, without referencing notification implementation. Test projects reference new service/domain projects. No main database migration or domain/payment/inventory changes. No new package versions: new projects reuse the installed stable .NET/EF/JWT 10.0.15 graph.

Owned migration: 20261126030733_NotificationDelivery in Notifications.Infrastructure/Migrations (jobs, safe audit, constraints/indexes/rowversion), generated/reviewed; application to the operator's LocalDB remains pending.

## Actual checks
- Full 12-project build PASS, zero warnings/errors.
- Focused domain 7/7, authorization/remote HTTP 12/12 and architecture/profile 9/9 passed.
- Local selected regression **188/188 passed** (93 unit, 95 integration), zero failures/skips. Two additional private filesystem cases were subsequently added; both plus the four profile cases passed in the six-case focused IO run. This establishes 190 distinct selected cases across runs, not a fabricated single 190-case report.
- Final discovery: **294 cases**, all **254 accepted identities retained**, zero missing.
- Both EF models aligned. Independent Debug publish succeeded: only Contracts and Notifications.* application DLLs, no commerce implementation. Initial publish omitted configuration and looked for unbuilt Release assets; corrected verifier pins Debug to match the verified build.
- Node/browser and PowerShell syntax checks passed during implementation.
- Real SQL probe failed before assertions at sandbox LocalDB initialization: error 50/0x89c50118, artifacts/phase7/sql-probe. No in-memory substitute.
- Workspace-cache restore enabled local builds. No fresh online audit or full new SQL/browser pass is claimed; final verification requires online audited restore across every solution project.

## Exact next step
Final source review is complete. Consolidated acceptance attempt 2f4f6a261dce4bd2bca8501b15a73bb6 stopped at Audited restore: NU1900, unable to reach api.nuget.org vulnerability data. See its failed-attempt.json. Auditing and warnings-as-errors were preserved. A subsequent cache-only restore and full twelve-project build passed with zero warnings/errors. Run the complete acceptance workflow in ordinary PowerShell:

```powershell
& .\scripts\verify-phase7.ps1
```

The script audits/builds, checks/publishes the standalone host, validates both models/applies both owned migrations, runs all .NET cases and host smokes, audits npm and runs all seven browser checks. Normal-terminal HTTPS setup may prompt for trust of the standard .NET development certificate. It cleans up only internally generated test databases/processes/private test mail directories. Existing operator databases/files are never dropped or migrated to the new service.

Only complete fresh gates may write Phase7Complete=true. Inspect actual reports and fix failures within Phase 7. No Phase 8 work is authorized.


## Final checkpoint checks
The existing two selector browser tests executed against real Edge and passed (2/2). Both private-file retention cases were rerun after aligning temporary write filenames with the orphan cleanup matcher and passed (artifacts/phase7/private-retention-final). Temporary credentials left by a process interruption are removed only for exact owned GUID filenames older than sixteen minutes; active/unrecognized files are retained. Both EF models were checked and the owned idempotent SQL migration script was generated. PowerShell/Node syntax checks passed. No full SQL, remote browser or live vulnerability-audit success is claimed in this sandbox.
## Latest verification failure and recovery fixture correction — 2026-11-26
Ordinary PowerShell run acceptance-de2c37c8363d4516af86ca3058fe6f03 executed 294 cases: 293 passed, one failed, zero skipped. All 254 Phase 6 identities passed. The saved NuGet audit covers all twelve projects and reports zero vulnerable packages; browser verification was not reached.

The complete failing assertion is `Assert.True() Failure — Expected: True; Actual: False` at RemoteRecoverySqlTests line 87 (`transport.Lost`); line 112 is asynchronous cleanup, not the assertion. Captured client logs show both remote attempts failing TLS with `HttpRequestException: The SSL connection could not be established`, inner `IOException: Received an unexpected EOF or 0 bytes from the transport stream`. No successful acknowledgement reached the fault injector. This is before the test's database/restart assertions, not evidence that durable replay lost an accepted job.

The fixture returned CreateSelfSigned's ephemeral private key, which Windows Schannel could not use as a TLS server credential. A SQL-independent real HTTPS probe reproduced a credential failure. NotificationTestSupport.Certificate now exports/reimports the generated certificate through X509CertificateLoader into the current-user key set, with temporary-key lifetime (no PersistKeySet), then erases the PKCS#12 byte buffer. It installs no trusted root/certificate and retains exact certificate pinning. Production TLS/authentication/delivery code is unchanged.

The existing independent-host architecture test now includes that real HTTPS probe. The same RemoteRecoverySqlTests identity retains all original assertions and adds: exactly two lost-ack submission attempts; StopAsync on the original host and StartAsync on a fresh HTTPS host with the same SQL/key ring; authenticated replay of the captured original envelope through the restarted endpoint; one persisted Delivered job, one attempt, erased payload, exactly one Accepted and Delivered audit, one mail file, and zero work on a second dispatch. Dispatch is explicitly awaited to control the recovery boundary without arbitrary delays. Existing password reset, old-session revocation, outage parity and untouched-commerce assertions remain. No claim of an OS process/power-loss test.

Files changed for this correction: tests/CommerceFlow.IntegrationTests/NotificationTestSupport.cs, NotificationArchitectureTests.cs and RemoteRecoverySqlTests.cs; this status and docs/phase-7-progress.md record the evidence. Test identities/browser cases and all security assertions are preserved; discovery remains 294.

Actual local checks: integration dependency graph builds with zero warnings/errors. Eighteen focused remote-adapter HTTP, service authorization, private-file deduplication/privacy and layer-ownership cases passed, zero skipped (artifacts/phase7/recovery-fix/related-regression.trx). A focused SQL recovery attempt failed before test assertions at LocalDB fixture initialization (error 50/0x89c50118). The corrected standalone TLS probe is also blocked in this sandbox: current-user private-key import fails with CryptographicException, `The system cannot find the file specified`; it is not reported as passing. These profile restrictions require normal PowerShell to verify the certificate correction and actual restarted-host SQL invariants. Earlier before/after TLS and SQL probe reports are preserved under artifacts/phase7/recovery-fix.

Next action: rerun `& .\scripts\verify-phase7.ps1` in ordinary PowerShell from D:\commerce-flow. Require all 294 cases and complete browser/security gates before marking Phase 7 complete. Phase 8 remains unstarted.
## Latest browser recovery correction — 2026-11-26
Normal PowerShell run acceptance-cbd5d967797b461fb057eec578fbc87a passed **294/294 .NET cases**, zero failures/skips. Browser run browser-be42da02e7e74a6da0af4e8e0fcf769c passed both selector checks and all four commerce journeys, then timed out in the new Remote workflow. Phase 7 remains incomplete.

Root cause: the Remote test reused the Web process and loopback-IP account rate-limit budget consumed by the preceding commerce group. WebHost permits twenty account submissions per minute per IP. The saved Web log contains exactly twenty forwarded rate-limited auth writes before the Remote Forgot attempt (plus one password-change action that does not use that policy). Its last Remote registration and login succeeded; no Remote forgot request reached the API. The Remote API log contains zero delivery HTTP attempts; the notifications log contains polling SELECTs but zero job/audit INSERTs, claims/completions or worker delivery errors. There was no accepted job for the browser to observe. The browser helper checked only DOM navigation, hiding a rejected form behind a mail timeout. The original 429 response was not captured; a focused real-MVC/CSRF regression reproduced the exhausted-budget 429 and proved the backend is not called.

Configuration review: both API profiles inherit the same generated CommerceFlowBrowserTests database; the independent worker uses the separate generated CommerceFlowNotificationsBrowser database and HTTPS localhost:18744. Remote API startup uses explicit Remote/HTTPS arguments with the same machine signing key. Browser observation targets that worker's generated private mail directory. No endpoint/database mismatch or file-observation loss is supported by the logs. Fixture databases/private files are removed by guarded cleanup, so live retrospective row/status/correlation queries are unavailable; no delivery ID or accepted correlation was recorded in this failed path. No successful delivery is claimed.

Correction: verify-browser.ps1 now stops the completed commerce Web fixture and starts a fresh Web process for the separate Remote browser group, after the API switches profile. It waits for actual HTTPS readiness and retains the normal production limit, session code, CSRF, same isolated SQL databases and machine authentication. Existing browser contexts have finished before this fixture transition; product session behavior is unchanged. Remote form submission now asserts HTTP 200 and the generic recovery message before awaiting the delivered file; its twenty-second deadline is unchanged. Reports now retain safe fixture topology (remote-fixture.json) and Web submission confirmation (remote-request-verification.json), with separate remote-web logs and no keys/recipient/token payloads.

Regression: BrowserAccountFormsHttpTests.Recovery_rate_limit_stops_forwarding_and_a_new_web_fixture_has_an_independent_budget sends twenty valid CSRF-protected MVC recovery requests, asserts the twenty-first is 429 with no backend write, then proves an independent normal Web host forwards recovery. The downstream backend is controlled only for this MVC/middleware test; existing real SQL/restart tests remain intact. Consolidated acceptance now requires this exact case and at least **295 .NET cases**, retaining all previous 294 identities and all six browser identities.

Actual checks: new regression passed 1/1; related account/session/CSRF and remote adapter HTTP run passed 15/15 with zero failures/skips (artifacts/phase7/browser-recovery-fix/browser-account-regression.trx). Integration project and dependency build passed with zero warnings/errors. Both real Edge selector tests passed 2/2. PowerShell parser and Node syntax checks passed. Full remote SQL/browser rerun requires ordinary PowerShell because this sandbox cannot initialize the user's LocalDB/private Windows profile. Do not treat these focused checks as successful remote delivery.

Next action from D:\commerce-flow: `& .\scripts\verify-phase7.ps1`. Require all 295 cases and all seven browser checks plus every security/migration gate to pass. No Phase 7 completion or Phase 8 work is authorized by this checkpoint.
