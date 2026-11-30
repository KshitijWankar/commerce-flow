# Phase 9 run 7efed1b8: failure investigation and correction

Status: fixes saved and compiled; real dependency repair acceptance pending. Phase 9 is not complete.

## Evidence inspected

Run artifacts/phase9/acceptance-7efed1b8d19c4d4b9fe1239091029ea8 contains three TRX reports: 401 executed, 390 passed, 11 failed, zero skipped. All 11 original errors and complete stacks were extracted to failure-investigation.json in that private run directory and are reproduced below. Inspected failed-attempt.json, owned migration scripts/publications, broker.log, cleanup.json, redis-cleanup.json, fixtures and native command paths. The latest failure stage is the full .NET suite; later browser/telemetry gates did not run.

There are six primary groups, plus two secondary teardown defects. There is no evidence here of a general resource-exhaustion incident: retained RabbitMQ logs show normal client/vhost activity and intentional restart/shutdown; no memory/disk alarm, OOMKilled, out-of-memory or BOOT FAILED marker was found. That observation is not a resource benchmark or proof of all possible interleavings. Docker inspection and current SQL access are blocked in this sandbox; no live health/state inspection is fabricated.

| Group | Failures | Root and correction |
|---|---:|---|
| Broker evidence paths | 5 | RecordObservation and InventoryProcess accepted only artifacts/phase8. Phase9 runner correctly uses artifacts/phase9. Share a strict resolver for exactly phase8/phase9 acceptance-GUID/worker-logs, reject escapes/links/unknown phases. Preserve financial, retry, real worker/broker restart assertions. Ensure private worker certificate/handle cleanup runs even when evidence writing fails. |
| Historical upgrade seeding | 1 | Current SaveChanges hook updates catalog.CacheRevision while the fixture intentionally targets Phase3 schema, before this table exists. Seed the historical relational data through base EF persistence using the same mappings; retain the pre-upgrade target and all preservation assertions. After upgrade additionally assert seed generation zero, a current write increments it, and historical order price remains unchanged. Never make production invalidation silently ignore a missing table. |
| Notification ownership schema | 1 | Exact allowlist omitted the three approved owned notice/read/audit tables. Require exactly all six allowed tables including migration history, retain original delivery tables and forbid foreign ownership. |
| Notification architecture | 1 | Worker reference allowlist omitted approved business-free ServiceDefaults. Keep original InlineData/test identity; permit only this extra leaf for Worker and additionally require its project references empty. Core database/Identity dependency guards remain. |
| Gateway HTTP Host spoof | 1 | HttpClient uses the forged Host for TLS name validation; localhost certificate fails before an HTTP request reaches the guard. Complete normal localhost TLS using SslStream, then send the hostile HTTP Host, require actual HTTP 400 and zero backend calls. No certificate bypass or production TLS change. |
| Redis cache provider | 2 | Actual resolved StackExchange.Redis is 2.7.27. RedisCache writes three hash fields using HashSetAsync, which emits HMSET; the restricted ACL granted HSET but omitted HMSET. Safe fallback hid the underlying write failure and opened the circuit, producing two SQL loads / circuit bypass rather than cache hit. Add only HMSET under the unchanged cf:* key restriction. New actual-provider preflight verifies round-trip/TTL/remove and rejects out-of-namespace and CONFIG access before SQL cache tests. No hit/assertion timeout is relaxed. |

The Redis provider error text was not retained by the previous NullLogger fixture. The command mismatch is established from the actual resolved version, provider and upstream client implementation, not an invented historical Redis error response. References: [RedisCache 10.0.15](https://github.com/dotnet/aspnetcore/blob/v10.0.15/src/Caching/StackExchangeRedis/src/RedisCache.cs), [StackExchange.Redis 2.7.27 HMSET mapping](https://github.com/StackExchange/StackExchange.Redis/blob/2.7.27/src/StackExchange.Redis/RedisDatabase.cs).

## Independent teardown findings

The broker-restart case first throws the evidence-directory guard while observing Management restart readiness. It therefore exits the bounded readiness loop prematurely; Dispose then encounters a prematurely closed pooled HTTP connection (ResponseEnded). The shared evidence resolver fixes the first error. Owned Management DELETEs now retry only transport failure / explicit 408/502/503/504 within the existing ten-second budget, tolerate already-absent 404 and fail immediately for auth/other errors. Only the already-validated created vhost/users are eligible; failed cleanup is not reported successful or allowed to mask retained primary evidence.

Redis cleanup recorded only `Redis inspection failed; ownership cannot be verified.` The original native diagnostic was not retained. Reproduced Windows PowerShell 5.1 native marshalling with a real child process: embedded double quotes in `{{index .Config.Labels "com.docker.compose.project"}}` are stripped, leaving invalid Go-template arguments. Use quote-free `{{json .Config.Labels}}` and `{{json .State}}`, then check exact project/service labels and running/paused state. Native inspection failures now retain their safe diagnostic. Verify project membership before down; refuse unexpected members/owner mismatch/unknown engine state. Already stopped/running/absent and proven concurrent unpause are handled safely. Compose logs are captured for the owned Redis before deletion; no environment or credential inspection is logged. No unrelated project/container/volume is targeted.

## Focused execution

- Broker project and modified Integration project compiled; zero compile warnings/errors. No production financial/Saga/ownership protocol was changed.
- 13/13 .NET broker fixture checks passed: nine new evidence-path/HTTP-cleanup contracts plus four original Management fixture contracts. Evidence: artifacts/phase9/focused/fixture-repair-contracts.trx. Narrow transport contracts do not replace actual restart integration.
- All four NotificationArchitecture reference theory cases passed, including unchanged Worker identity, in gateway-architecture-repair.trx. Its host case failed importing a private test certificate in the sandbox.
- Three actual gateway transport cases attempted; sandbox cannot access a development HTTPS certificate. Disabling only the inaccessible EventLog sink for a diagnostic run exposed that startup cause. No TLS validator was changed. Evidence: gateway-repair-startup-diagnostic.trx.
- Two real SQL migration/schema cases attempted; LocalDB failed before assertions with provider error 50 / 0x89c50118. The migration case also reports its fixture cleanup failure under the same identity; this is not a passing result. Evidence: sql-migration-repair-attempt.trx.
- 11/11 Redis cleanup command-orchestration checks passed. Real Docker engine/config access is denied here; actual Redis/AMQP/owned-container cleanup remains unverified. No mock storage substitutes were introduced.
- Actual discovery finds **411** cases (122 unit, 258 integration, 31 broker/fixture); every accepted **361** identity remains exactly once. The focused filter discovers **47** cases. Discovery is not passing execution. All 12 baseline browser identities/files remain unchanged.

## Next required execution

Run `.\scripts\verify-phase9.ps1 -FocusedRepairChecks` in ordinary PowerShell. It retains audited restore/build/model/publication checks, provisions real isolated broker/Redis, verifies actual provider ACL readiness, runs exactly 47 repair-group SQL/HTTP/real-broker/Redis/contract cases and requires successful actual owned cleanup. It does not run browsers or claim Phase9 complete and does not overwrite the full passing verification file. Resolve any failed focused gate first.

Only after focused success, rerun `.\scripts\verify-phase9.ps1` without parameters for the full 411+ .NET, 12 baseline plus three new browsers, security, migrations, telemetry, recovery and cleanup gates. Phase9 remains incomplete until that succeeds; no Phase10 work.

## Complete original failures

### 1. CommerceFlow.IntegrationTests.Phase4CommerceSqlTests.Additive_commerce_migration_preserves_existing_orders_reservations_and_ledger

Original error:

```text
Microsoft.Data.SqlClient.SqlException : Invalid object name 'catalog.CacheRevision'.
```

Original stack:

```text
   at Microsoft.Data.SqlClient.SqlConnection.OnError(SqlException exception, Boolean breakConnection, Action`1 wrapCloseInAction)
   at Microsoft.Data.SqlClient.SqlInternalConnection.OnError(SqlException exception, Boolean breakConnection, Action`1 wrapCloseInAction)
   at Microsoft.Data.SqlClient.TdsParser.ThrowExceptionAndWarning(TdsParserStateObject stateObj, SqlCommand command, Boolean callerHasConnectionLock, Boolean asyncClose)
   at Microsoft.Data.SqlClient.TdsParser.TryRun(RunBehavior runBehavior, SqlCommand cmdHandler, SqlDataReader dataStream, BulkCopySimpleResultSet bulkCopyHandler, TdsParserStateObject stateObj, Boolean& dataReady)
   at Microsoft.Data.SqlClient.SqlCommand.FinishExecuteReader(SqlDataReader ds, RunBehavior runBehavior, String resetOptionsString, Boolean isInternal, Boolean forDescribeParameterEncryption, Boolean shouldCacheForAlwaysEncrypted)
   at Microsoft.Data.SqlClient.SqlCommand.CompleteAsyncExecuteReader(Boolean isInternal, Boolean forDescribeParameterEncryption)
   at Microsoft.Data.SqlClient.SqlCommand.InternalEndExecuteNonQuery(IAsyncResult asyncResult, Boolean isInternal, String endMethod)
   at Microsoft.Data.SqlClient.SqlCommand.EndExecuteNonQueryInternal(IAsyncResult asyncResult)
   at Microsoft.Data.SqlClient.SqlCommand.EndExecuteNonQueryAsync(IAsyncResult asyncResult)
   at System.Threading.Tasks.TaskFactory`1.FromAsyncCoreLogic(IAsyncResult iar, Func`2 endFunction, Action`1 endAction, Task`1 promise, Boolean requiresSynchronization)
--- End of stack trace from previous location ---
   at Microsoft.EntityFrameworkCore.Storage.RelationalCommand.ExecuteNonQueryAsync(RelationalCommandParameterObject parameterObject, CancellationToken cancellationToken)
   at Microsoft.EntityFrameworkCore.Storage.RelationalCommand.ExecuteNonQueryAsync(RelationalCommandParameterObject parameterObject, CancellationToken cancellationToken)
   at Microsoft.EntityFrameworkCore.Storage.RelationalCommand.ExecuteNonQueryAsync(RelationalCommandParameterObject parameterObject, CancellationToken cancellationToken)
   at Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRawAsync(DatabaseFacade databaseFacade, String sql, IEnumerable`1 parameters, CancellationToken cancellationToken)
   at CommerceFlow.Infrastructure.Persistence.CommerceFlowDbContext.SaveChangesAsync(Boolean acceptAllChangesOnSuccess, CancellationToken ct) in D:\commerce-flow\src\CommerceFlow.Infrastructure\Persistence\CommerceFlowDbContext.cs:line 59
   at CommerceFlow.Infrastructure.Persistence.CommerceFlowDbContext.SaveChangesAsync(Boolean acceptAllChangesOnSuccess, CancellationToken ct) in D:\commerce-flow\src\CommerceFlow.Infrastructure\Persistence\CommerceFlowDbContext.cs:line 66
   at CommerceFlow.IntegrationTests.Phase4CommerceSqlTests.Additive_commerce_migration_preserves_existing_orders_reservations_and_ledger() in D:\commerce-flow\tests\CommerceFlow.IntegrationTests\Phase4CommerceSqlTests.cs:line 501
   at CommerceFlow.IntegrationTests.Phase4CommerceSqlTests.Additive_commerce_migration_preserves_existing_orders_reservations_and_ledger() in D:\commerce-flow\tests\CommerceFlow.IntegrationTests\Phase4CommerceSqlTests.cs:line 518
   at CommerceFlow.IntegrationTests.Phase4CommerceSqlTests.Additive_commerce_migration_preserves_existing_orders_reservations_and_ledger() in D:\commerce-flow\tests\CommerceFlow.IntegrationTests\Phase4CommerceSqlTests.cs:line 518
--- End of stack trace from previous location ---
```

### 2. CommerceFlow.IntegrationTests.Phase9GatewayHttpTests.Untrusted_forwarding_and_host_headers_are_rejected_before_proxying

Original error:

```text
System.Net.Http.HttpRequestException : The SSL connection could not be established, see inner exception.
---- System.Security.Authentication.AuthenticationException : The remote certificate is invalid according to the validation procedure: RemoteCertificateNameMismatch
```

Original stack:

```text
   at System.Net.Http.ConnectHelper.EstablishSslConnectionAsync(SslClientAuthenticationOptions sslOptions, HttpRequestMessage request, Boolean async, Stream stream, CancellationToken cancellationToken)
   at System.Net.Http.HttpConnectionPool.ConnectAsync(HttpRequestMessage request, Boolean async, CancellationToken cancellationToken)
   at System.Net.Http.HttpConnectionPool.CreateHttp11ConnectionAsync(HttpRequestMessage request, Boolean async, CancellationToken cancellationToken)
   at System.Net.Http.HttpConnectionPool.InjectNewHttp11ConnectionAsync(QueueItem queueItem)
   at System.Threading.Tasks.TaskCompletionSourceWithCancellation`1.WaitWithCancellationAsync(CancellationToken cancellationToken)
   at System.Net.Http.HttpConnectionPool.SendWithVersionDetectionAndRetryAsync(HttpRequestMessage request, Boolean async, Boolean doRequestAuth, CancellationToken cancellationToken)
   at System.Net.Http.RedirectHandler.SendAsync(HttpRequestMessage request, Boolean async, CancellationToken cancellationToken)
   at System.Net.Http.HttpClient.<SendAsync>g__Core|83_0(HttpRequestMessage request, HttpCompletionOption completionOption, CancellationTokenSource cts, Boolean disposeCts, CancellationTokenSource pendingRequestsCts, CancellationToken originalCancellationToken)
   at CommerceFlow.IntegrationTests.Phase9GatewayHttpTests.Untrusted_forwarding_and_host_headers_are_rejected_before_proxying() in D:\commerce-flow\tests\CommerceFlow.IntegrationTests\Phase9GatewayHttpTests.cs:line 72
   at CommerceFlow.IntegrationTests.Phase9GatewayHttpTests.Untrusted_forwarding_and_host_headers_are_rejected_before_proxying() in D:\commerce-flow\tests\CommerceFlow.IntegrationTests\Phase9GatewayHttpTests.cs:line 72
--- End of stack trace from previous location ---
----- Inner Stack Trace -----
   at System.Net.Security.SslStream.CompleteHandshake(SslAuthenticationOptions sslAuthenticationOptions)
   at System.Net.Security.SslStream.ForceAuthenticationAsync[TIOAdapter](Boolean receiveFirst, Byte[] reAuthenticationData, CancellationToken cancellationToken)
   at System.Net.Http.ConnectHelper.EstablishSslConnectionAsync(SslClientAuthenticationOptions sslOptions, HttpRequestMessage request, Boolean async, Stream stream, CancellationToken cancellationToken)
```

### 3. CommerceFlow.IntegrationTests.NotificationPersistenceSqlTests.Independent_schema_migrates_repeatedly_and_contains_only_owned_tables

Original error:

```text
Assert.All() Failure: 3 out of 6 items in the collection did not pass.
[3]: Item:  "notifications.CommerceNotices"
     Error: Assert.Contains() Failure: Item not found in collection
            Collection: ["notifications.DeliveryJobs", "notifications.DeliveryAudit", "dbo.__EFMigrationsHistory"]
            Not found:  "notifications.CommerceNotices"
[4]: Item:  "notifications.CommerceNoticeAudit"
     Error: Assert.Contains() Failure: Item not found in collection
            Collection: ["notifications.DeliveryJobs", "notifications.DeliveryAudit", "dbo.__EFMigrationsHistory"]
            Not found:  "notifications.CommerceNoticeAudit"
[5]: Item:  "notifications.CommerceNoticeReads"
     Error: Assert.Contains() Failure: Item not found in collection
            Collection: ["notifications.DeliveryJobs", "notifications.DeliveryAudit", "dbo.__EFMigrationsHistory"]
            Not found:  "notifications.CommerceNoticeReads"
```

Original stack:

```text
   at CommerceFlow.IntegrationTests.NotificationPersistenceSqlTests.Independent_schema_migrates_repeatedly_and_contains_only_owned_tables() in D:\commerce-flow\tests\CommerceFlow.IntegrationTests\NotificationPersistenceSqlTests.cs:line 49
   at CommerceFlow.IntegrationTests.NotificationPersistenceSqlTests.Independent_schema_migrates_repeatedly_and_contains_only_owned_tables() in D:\commerce-flow\tests\CommerceFlow.IntegrationTests\NotificationPersistenceSqlTests.cs:line 50
--- End of stack trace from previous location ---
```

### 4. CommerceFlow.IntegrationTests.NotificationArchitectureTests.Extracted_service_projects_have_no_commerce_database_or_identity_implementation_dependency(layer: "Worker", allowed: "CommerceFlow.Notifications.Infrastructure")

Original error:

```text
Assert.All() Failure: 1 out of 2 items in the collection did not pass.
[1]: Item:  "CommerceFlow.ServiceDefaults"
     Error: Assert.Contains() Failure: Item not found in collection
            Collection: ["CommerceFlow.Notifications.Infrastructure"]
            Not found:  "CommerceFlow.ServiceDefaults"
```

Original stack:

```text
   at CommerceFlow.IntegrationTests.NotificationArchitectureTests.Extracted_service_projects_have_no_commerce_database_or_identity_implementation_dependency(String layer, String allowed) in D:\commerce-flow\tests\CommerceFlow.IntegrationTests\NotificationArchitectureTests.cs:line 23
   at InvokeStub_NotificationArchitectureTests.Extracted_service_projects_have_no_commerce_database_or_identity_implementation_dependency(Object, Span`1)
   at System.Reflection.MethodBaseInvoker.InvokeWithFewArgs(Object obj, BindingFlags invokeAttr, Binder binder, Object[] parameters, CultureInfo culture)
```

### 5. CommerceFlow.IntegrationTests.Phase9RedisSqlTests.Fill_held_across_committed_edit_cannot_revive_a_stale_generation

Original error:

```text
System.InvalidOperationException : Current generation should be cached.
```

Original stack:

```text
   at CommerceFlow.IntegrationTests.Phase9RedisSqlTests.<>c.<Fill_held_across_committed_edit_cannot_revive_a_stale_generation>b__10_2() in D:\commerce-flow\tests\CommerceFlow.IntegrationTests\Phase9RedisSqlTests.cs:line 63
   at CommerceFlow.Infrastructure.Caching.CommerceReadCache.ReadAsync[T](String key, String kind, TimeSpan ttl, Func`1 load, CancellationToken ct) in D:\commerce-flow\src\CommerceFlow.Infrastructure\Caching\CommerceReadCache.cs:line 86
   at CommerceFlow.Infrastructure.Caching.CommerceReadCache.CatalogAsync[T](String kind, Object query, Func`1 load, CancellationToken ct) in D:\commerce-flow\src\CommerceFlow.Infrastructure\Caching\CommerceReadCache.cs:line 67
   at CommerceFlow.Infrastructure.Caching.CommerceReadCache.CatalogAsync[T](String kind, Object query, Func`1 load, CancellationToken ct) in D:\commerce-flow\src\CommerceFlow.Infrastructure\Caching\CommerceReadCache.cs:line 67
   at CommerceFlow.IntegrationTests.Phase9RedisSqlTests.Fill_held_across_committed_edit_cannot_revive_a_stale_generation() in D:\commerce-flow\tests\CommerceFlow.IntegrationTests\Phase9RedisSqlTests.cs:line 63
--- End of stack trace from previous location ---
```

### 6. CommerceFlow.IntegrationTests.Phase9RedisSqlTests.Real_Redis_hit_is_shared_and_committed_SQL_revision_invalidates_both_instances

Original error:

```text
Assert.Equal() Failure: Values differ
Expected: 1
Actual:   2
```

Original stack:

```text
   at CommerceFlow.IntegrationTests.Phase9RedisSqlTests.Real_Redis_hit_is_shared_and_committed_SQL_revision_invalidates_both_instances() in D:\commerce-flow\tests\CommerceFlow.IntegrationTests\Phase9RedisSqlTests.cs:line 36
--- End of stack trace from previous location ---
```

### 7. CommerceFlow.BrokerTests.DistributedRabbitTests.Retry_budget_survives_service_restart_and_audited_dead_letter_replay_recovers_once

Original error:

```text
System.InvalidOperationException : Unsafe Management observation directory.
```

Original stack:

```text
   at CommerceFlow.BrokerTests.RabbitFixture.RecordObservation(String json) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\RabbitFixture.cs:line 72
   at CommerceFlow.BrokerTests.QueueManagementResponse.<ReadReadyAsync>g__Record|0_0(String condition, String state, IEnumerable`1 keys, Nullable`1 messagesReady, <>c__DisplayClass0_0&) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\QueueManagementResponse.cs:line 15
   at CommerceFlow.BrokerTests.QueueManagementResponse.ReadReadyAsync(HttpResponseMessage response, String vhost, String queue, Action`1 record, CancellationToken ct) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\QueueManagementResponse.cs:line 42
   at CommerceFlow.BrokerTests.RabbitFixture.ReadyMessages(String owner, Boolean error, CancellationToken ct) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\RabbitFixture.cs:line 82
   at CommerceFlow.BrokerTests.DistributedRabbitTests.<Retry_budget_survives_service_restart_and_audited_dead_letter_replay_recovers_once>b__8_0(CancellationToken ct) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\DistributedRabbitTests.cs:line 100
   at CommerceFlow.BrokerTests.WorkflowHarness.Eventually(Func`2 predicate, Int32 seconds) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\WorkflowHarness.cs:line 121
   at CommerceFlow.BrokerTests.DistributedRabbitTests.Retry_budget_survives_service_restart_and_audited_dead_letter_replay_recovers_once() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\DistributedRabbitTests.cs:line 100
   at CommerceFlow.BrokerTests.DistributedRabbitTests.Retry_budget_survives_service_restart_and_audited_dead_letter_replay_recovers_once() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\DistributedRabbitTests.cs:line 103
--- End of stack trace from previous location ---
```

### 8. CommerceFlow.BrokerTests.DistributedRabbitTests.Consumer_commit_before_ack_is_redelivered_without_duplicate_financial_effects

Original error:

```text
System.InvalidOperationException : Unsafe Management observation directory.
```

Original stack:

```text
   at CommerceFlow.BrokerTests.RabbitFixture.RecordObservation(String json) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\RabbitFixture.cs:line 72
   at CommerceFlow.BrokerTests.QueueManagementResponse.<ReadReadyAsync>g__Record|0_0(String condition, String state, IEnumerable`1 keys, Nullable`1 messagesReady, <>c__DisplayClass0_0&) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\QueueManagementResponse.cs:line 15
   at CommerceFlow.BrokerTests.QueueManagementResponse.ReadReadyAsync(HttpResponseMessage response, String vhost, String queue, Action`1 record, CancellationToken ct) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\QueueManagementResponse.cs:line 39
   at CommerceFlow.BrokerTests.RabbitFixture.ReadyMessages(String owner, Boolean error, CancellationToken ct) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\RabbitFixture.cs:line 82
   at CommerceFlow.BrokerTests.DistributedRabbitTests.<Consumer_commit_before_ack_is_redelivered_without_duplicate_financial_effects>b__6_1(CancellationToken ct) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\DistributedRabbitTests.cs:line 53
   at CommerceFlow.BrokerTests.WorkflowHarness.Eventually(Func`2 predicate, Int32 seconds) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\WorkflowHarness.cs:line 121
   at CommerceFlow.BrokerTests.DistributedRabbitTests.Consumer_commit_before_ack_is_redelivered_without_duplicate_financial_effects() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\DistributedRabbitTests.cs:line 53
--- End of stack trace from previous location ---
```

### 9. CommerceFlow.BrokerTests.DistributedRabbitTests.A_real_independent_inventory_process_restart_resumes_queued_work

Original error:

```text
System.InvalidOperationException : Unsafe worker evidence directory.
```

Original stack:

```text
   at CommerceFlow.BrokerTests.InventoryProcess.DisposeAsync() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\InventoryProcess.cs:line 58
   at CommerceFlow.BrokerTests.DistributedRabbitTests.A_real_independent_inventory_process_restart_resumes_queued_work() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\DistributedRabbitTests.cs:line 132
--- End of stack trace from previous location ---
```

### 10. CommerceFlow.BrokerTests.DistributedRabbitTests.Confirmed_queue_publication_survives_a_real_broker_restart_with_its_volume

Original error:

```text
System.AggregateException : One or more errors occurred. (Unsafe Management observation directory.) (An error occurred while sending the request.)
---- System.InvalidOperationException : Unsafe Management observation directory.
---- System.Net.Http.HttpRequestException : An error occurred while sending the request.
-------- System.Net.Http.HttpIOException : The response ended prematurely. (ResponseEnded)
```

Original stack:

```text

----- Inner Stack Trace #1 (System.InvalidOperationException) -----
   at CommerceFlow.BrokerTests.RabbitFixture.RecordObservation(String json) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\RabbitFixture.cs:line 72
   at CommerceFlow.BrokerTests.RabbitFixture.ReadyMessages(String owner, Boolean error, CancellationToken ct) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\RabbitFixture.cs:line 87
   at CommerceFlow.BrokerTests.DistributedRabbitTests.<>c__DisplayClass11_0.<<Confirmed_queue_publication_survives_a_real_broker_restart_with_its_volume>b__1>d.MoveNext() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\DistributedRabbitTests.cs:line 141
--- End of stack trace from previous location ---
   at CommerceFlow.BrokerTests.WorkflowHarness.Eventually(Func`2 predicate, Int32 seconds) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\WorkflowHarness.cs:line 121
   at CommerceFlow.BrokerTests.DistributedRabbitTests.Confirmed_queue_publication_survives_a_real_broker_restart_with_its_volume() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\DistributedRabbitTests.cs:line 141
--- End of stack trace from previous location ---
----- Inner Stack Trace #2 (System.Net.Http.HttpRequestException) -----
   at System.Net.Http.HttpConnection.SendAsync(HttpRequestMessage request, Boolean async, CancellationToken cancellationToken)
   at System.Net.Http.HttpConnectionPool.SendWithVersionDetectionAndRetryAsync(HttpRequestMessage request, Boolean async, Boolean doRequestAuth, CancellationToken cancellationToken)
   at System.Net.Http.HttpClient.<SendAsync>g__Core|83_0(HttpRequestMessage request, HttpCompletionOption completionOption, CancellationTokenSource cts, Boolean disposeCts, CancellationTokenSource pendingRequestsCts, CancellationToken originalCancellationToken)
   at CommerceFlow.BrokerTests.RabbitFixture.DisposeAsync() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\RabbitFixture.cs:line 93
   at CommerceFlow.BrokerTests.WorkflowHarness.DisposeAsync() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\WorkflowHarness.cs:line 130
   at CommerceFlow.BrokerTests.WorkflowHarness.DisposeAsync() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\WorkflowHarness.cs:line 130
   at CommerceFlow.BrokerTests.DistributedRabbitTests.DisposeAsync() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\DistributedRabbitTests.cs:line 22
----- Inner Stack Trace -----
   at System.Net.Http.HttpConnection.SendAsync(HttpRequestMessage request, Boolean async, CancellationToken cancellationToken)
```

### 11. CommerceFlow.BrokerTests.DistributedRabbitTests.Ordering_host_restart_reloads_the_pending_saga_and_exact_command_receipt

Original error:

```text
System.InvalidOperationException : Unsafe Management observation directory.
```

Original stack:

```text
   at CommerceFlow.BrokerTests.RabbitFixture.RecordObservation(String json) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\RabbitFixture.cs:line 72
   at CommerceFlow.BrokerTests.QueueManagementResponse.<ReadReadyAsync>g__Record|0_0(String condition, String state, IEnumerable`1 keys, Nullable`1 messagesReady, <>c__DisplayClass0_0&) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\QueueManagementResponse.cs:line 15
   at CommerceFlow.BrokerTests.QueueManagementResponse.ReadReadyAsync(HttpResponseMessage response, String vhost, String queue, Action`1 record, CancellationToken ct) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\QueueManagementResponse.cs:line 42
   at CommerceFlow.BrokerTests.RabbitFixture.ReadyMessages(String owner, Boolean error, CancellationToken ct) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\RabbitFixture.cs:line 82
   at CommerceFlow.BrokerTests.DistributedRabbitTests.<>c__DisplayClass15_0.<<Ordering_host_restart_reloads_the_pending_saga_and_exact_command_receipt>b__0>d.MoveNext() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\DistributedRabbitTests.cs:line 213
--- End of stack trace from previous location ---
   at CommerceFlow.BrokerTests.WorkflowHarness.Eventually(Func`2 predicate, Int32 seconds) in D:\commerce-flow\tests\CommerceFlow.BrokerTests\WorkflowHarness.cs:line 121
   at CommerceFlow.BrokerTests.DistributedRabbitTests.Ordering_host_restart_reloads_the_pending_saga_and_exact_command_receipt() in D:\commerce-flow\tests\CommerceFlow.BrokerTests\DistributedRabbitTests.cs:line 213
--- End of stack trace from previous location ---
```
