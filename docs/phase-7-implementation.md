# Phase 7: notification delivery extraction

Status: **COMPLETE**, verified 295/295 .NET and seven browser checks. See phase-7-completion.md. Phase 8 is proposed only.

## What and why
The existing password-reset delivery port now has a Remote adapter. A separately runnable Notifications.Worker accepts authenticated HTTP jobs, owns their SQL database and processes private local mail simulation. Identity still creates/validates tokens and changes passwords; the worker cannot query Identity or modify an account.

Core catalog/inventory/order/payment transactions remain in CommerceFlow.API. This extraction demonstrates one real independently publishable boundary without introducing cross-database checkout or Phase 8 messaging guarantees. No RabbitMQ, Saga, outbox, inbox, Redis or gateway was added.

## Structure and concepts
- Notifications.Domain: encapsulated DeliveryJob/DeliveryAudit, validated UTC/expiry, lease IDs, bounded attempts and terminal payload erasure.
- Notifications.Application: IDeliveries/IDeliverySink and delivery-mail record; no EF/hosting dependency.
- Notifications.Infrastructure: owned NotificationDbContext, independent migration, SQL orchestration, Data Protection and private atomic file sink.
- Notifications.Worker: ASP.NET Core internal API, JWT policies, rate limiting, readiness/liveness and bounded BackgroundService.
- Existing Contracts/Notifications/V1 contains transport-only records. Existing Application adds the delivery-access-token port; Infrastructure adds the remote delivery adapter; API composes the profile and issues short-lived machine tokens with existing framework libraries.

C# concepts: records/validation, private setters, dependency inversion, async cancellation/disposal, TimeProvider, EF rowversion and local transactions, SQL locking, safe filesystem IO, framework cryptography, JWT policy authorization and HttpClient lifetime.

## Transaction and retry boundaries
Acceptance serializes an internally scoped delivery ID with a transaction-owned SQL application lock. The canonical request hash binds purpose/recipient/token/expiry/correlation; same request replays Accepted without rewriting state or extending lifetime. Job plus Accepted audit commit before HTTP 202/Location is returned.

The worker claims due rows using update/read-past locks and a SQL transaction. A fresh lease and attempt count commit before external IO. Completion reacquires the job lock and requires the same lease; a stale worker cannot overwrite a replacement claim. Three attempts maximum, 5/10-second scheduled backoff, 30-second lease, two-second polling, bounded batch of 20. Shutdown cancellation propagates; an interrupted lease can be reclaimed after its deadline.

A write failure before acceptance commit rolls back everything. A crash after a mail file is written but before SQL completion leaves a recoverable lease. The simulator uses a stable job filename, atomic rename and content verification, so replay produces one local file. This does not promise exactly-once delivery for a future external email provider.

Credential payload is encrypted in SQL with environment-scoped Data Protection. Delivered/failed/expired jobs immediately clear that ciphertext. Private simulation files are removed after their original expiry when the worker next runs. Safe job/audit metadata is retained to preserve replay/history; it needs a future measured retention strategy. A stopped worker cannot physically purge until it resumes; Identity independently rejects expired/stale reset tokens.

The remote adapter makes at most two bounded requests with the same job ID/body/expiry. Timeout, malformed success or service failure does not generate a new identity. Permanent denials are not retried. Safe IO failure preserves the existing generic forgot response. Caller cancellation propagates. No mutation retry wraps password changes or commerce transactions.

## Security and profiles
Local is the default and preserves all existing development demos. Remote is explicitly selected, HTTPS only, with no URL credentials/query/fragment and a signing key distinct from the user JWT key. One-minute service credentials use a separate issuer/audience and submit scope; browser tokens do not authorize the worker. Read scope is separate. No anonymous loopback exception; readiness/status are protected, liveness alone is public.

Status/audit/error responses contain no recipient, token, protected payload or request fingerprint. Bodies/credentials are not logged. Private files use owner/System ACLs on Windows and owner-only permissions on Unix; no web root. The mail simulation remains Development-only. A real production mail adapter is still absent; Production recovery stays explicitly unconfigured rather than pretending email was sent.

LocalDB is one engine with two databases; local processes may share a Windows user. This is a code/config/data ownership boundary, not physical credential isolation. Real deployment requires separate least-privilege database principals, protected key storage and a configured delivery provider.

## Files
New: four Notifications.* csproj projects, Domain/DeliveryJob.cs, Application/DeliveryPorts.cs, Infrastructure/NotificationDbContext.cs, SqlDeliveries.cs, PrivateMailSink.cs and Migrations; Worker/Program.cs, NotificationHost.cs, DeliveryController.cs, DeliveryWorker.cs and launch settings; Contracts/Notifications/V1/DeliveryContracts.cs.
Changed: main API composition and Security/DeliveryAccessTokens.cs; Application/Identity/IDeliveryAccessToken.cs; Infrastructure/Identity/RemotePasswordResetDelivery.cs; solution/test references. No commerce schema/domain rules changed.
Tests: NotificationJobTests; NotificationTestSupport; NotificationSecurityHttpTests; RemoteDeliveryHttpTests; NotificationArchitectureTests; RemoteProfileConfigurationTests; NotificationPersistenceSqlTests; NotificationContractSqlTests; RemoteRecoverySqlTests; PrivateMailSinkTests.
Automation: verify-phase7.ps1, Phase 7 mode in verify-browser.ps1, remote-recovery.test.mjs; existing commerce browser cases retain IDs and behavior.
Docs: this guide, phase-7-acceptance/progress, ADR 0008 and updated status/README/architecture/database/API/recovery/testing/roadmap.

## Interview questions
1. **Why extract delivery first?** An existing narrow port isolates independent IO/failure handling without splitting the verified checkout transaction.
2. **Does a separate database mean a separate SQL Server?** No. LocalDB can host both; code/data ownership and production principal isolation are distinct concerns.
3. **What does HTTP 202 guarantee?** The service committed a durable acceptance, not successful email delivery. Status tracks the latter.
4. **Why store an ID and fingerprint?** A lost acknowledgement must replay one job; reusing an ID for different content must conflict.
5. **Why a lease token as well as rowversion?** It identifies the current worker attempt across IO; a resumed stale worker cannot complete someone else's lease.
6. **Why is local file replay safe?** A stable filename plus atomic write/content comparison prevents an ambiguous completion from creating a second simulation file.
7. **What happens if the service is down?** Existing generic recovery responses remain; no account enumeration through different status/details, and commerce transactions do not depend on delivery.
8. **Why is the encrypted payload cleared?** Reset credentials should not remain in database rows after delivery, expiry or terminal failure. Safe replay metadata is separate.
9. **Why keep the Local profile?** It preserves existing development workflows and supplies a reversible routing choice while the new profile is verified.
10. **Is this an outbox?** No. These are service-owned HTTP delivery jobs. No order transaction publishes an event and no cross-service transaction is claimed.
11. **What is not proven by host restart tests?** OS-crash recovery, external provider deduplication and production deployment. Tests rebuild hosts/services and verify persisted SQL/key-ring recovery.
12. **When is Phase 7 complete?** Only after the complete expanded suite, both profiles, all browser/security/publication/migration gates actually pass.


Phase 7 private-file recovery also removes crash-left temporary credential files: writes use exact delivery-GUID/random-GUID names, and the sweep removes only those older than sixteen minutes. Active and unrecognized files are preserved. Final local retention tests passed; full service/SQL/browser acceptance passed in run ed606703aaec46809c7c87cf3dd93a20.
