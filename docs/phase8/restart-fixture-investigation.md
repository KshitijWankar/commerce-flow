# Phase 8 remaining broker fixture failures — 2026-11-27

Source run: 2eb2104fd52a4ca09a05db16ccae74fc. Actual ordinary-PowerShell result: **357 executed, 353 passed, four failed, zero skipped**. All failures are in DistributedRabbitTests. The earlier catalog, receipt-length, marker startup and MVC cases passed in this run; cleanup.json also reports successful cleanup. Complete original messages and stacks for these four cases are preserved in artifacts/phase8/focused/failures-2eb2104fd52a4ca09a05db16ccae74fc.json. No original reports are changed.

## Failure groups and fixes

### 1. Queue observation contract during real broker restart
ReadyMessages used GetFromJsonAsync followed by GetProperty("messages_ready"). The actual exception is KeyNotFoundException in JsonElement.GetProperty, after a response was deserialized. GetFromJsonAsync enforces HTTP success, so this points to successful JSON without the expected statistic, not evidence of HTTP 401/403. The exact old HTTP status, content type and raw body were not captured and cannot honestly be reconstructed. Broker logs show actual restart/recovery and quorum queue leadership activity. Missing statistics while the Management plugin recovers is consistent with that sequence; the new observations will establish exact metadata if another failure occurs.

ReadyMessages now makes an explicit authenticated GET to the escaped isolated vhost/queue path, requests application/json and refuses redirects. Response validation distinguishes:
- 401/403: immediate authentication/permission failure, never silently retried.
- Known transient 404/408/429/5xx readiness failures or transport interruption: pending under the existing deadline.
- Unexpected HTTP/content type, JSON error/schema, wrong queue/vhost, non-durable/non-quorum topology or invalid counter: immediate failure.
- Correct durable quorum queue with a non-running/missing state or missing messages_ready: explicitly pending, never reported as zero.
- Correct running queue with a nonnegative integer counter: an observed count, still subject to the original greater-than-zero assertion.

WorkflowHarness.Eventually catches only the dedicated pending-observation exception and propagates other errors. Queue requests receive its existing 60-second cancellation deadline; its existing 100-ms condition polling and ten-second HTTP request limit are retained. No arbitrary wait or timeout increase was introduced. Diagnostic JSONL records safe status/content-type/queue/vhost/state/schema metadata under worker-logs/management-<fixture-id>.jsonl, bounded to 1,000 records. Credentials, Authorization headers and raw payloads are excluded.

The real test still waits for SQL publication confirmation, stops Payments, restarts the real broker with its actual named volume, observes queued work, restarts Payments and verifies Confirmed plus exact inventory/capture/refund totals. No queue or message is recreated to make recovery pass.

References: [RabbitMQ Management API](https://www.rabbitmq.com/docs/http-api-reference), [Management plugin and periodically collected metrics](https://www.rabbitmq.com/docs/management). These explain the API contract/collection model; they are not a substitute for the missing historical response.

### 2. SDK-specific mandatory return exception
The real broker correctly returned **312 NO_ROUTE**, exchange cf.ordering.v1, routing key inventory. RabbitMQ.Client 7.3.0 surfaced PublishReturnException; Assert.ThrowsAsync<PublishException> demanded an exact base type. Expect the specific PublishReturnException and additionally assert code 312, NO_ROUTE, exchange and routing key. The original pending outbox, Saga and balance assertions remain. Production transport/dispatch semantics are unchanged.

### 3. Ordering host restart while Payments is stopped
StartCore obtained its service URLs by dereferencing current live host objects. The scenario intentionally stops Payments, setting that host to null. Use the fixture's already captured stable participant URLs, which survive host shutdown and restart. This preserves the intended outage instead of bringing Payments up early. The original receipt replay, ownership and exactly-one-effect assertions remain.

### 4. Windows imported-key export policy in independent-worker fixture
The fixture exported a certificate after importing its private key without exportability. Windows rejected that re-export. Retain the original encrypted PFX material at generation and copy that encrypted material to the already protected worker fixture file. Do not change installed/production certificates or make imported server keys exportable. Server imports retain UserKeySet for normal Windows HTTPS behavior; file ACLs, per-fixture password, environment secret handoff, byte clearing, certificate pinning, worker PID restart and file cleanup remain.

An initial exportable-import attempt encountered the sandbox's unavailable Windows key-profile storage and was replaced with the retained-original-material design. The pure final contract test uses ephemeral imports only to verify the actual encrypted PFX, private-key signing and public-key match; it does not claim a successful real SChannel/worker launch. The real independent-process acceptance case remains mandatory in ordinary PowerShell.

## Original failed identities and messages
- `CommerceFlow.BrokerTests.DistributedRabbitTests.Mandatory_unroutable_publish_leaves_the_committed_outbox_pending`: Assert.Throws() Failure: Exception type was not an exact match
Expected: typeof(RabbitMQ.Client.Exceptions.PublishException)
Actual:   typeof(RabbitMQ.Client.Exceptions.PublishReturnException)
---- RabbitMQ.Client.Exceptions.PublishReturnException : 312 NO_ROUTE Exchange: cf.ordering.v1 Routing Key: inventory
- `CommerceFlow.BrokerTests.DistributedRabbitTests.Confirmed_queue_publication_survives_a_real_broker_restart_with_its_volume`: System.Collections.Generic.KeyNotFoundException : The given key was not present in the dictionary.
- `CommerceFlow.BrokerTests.DistributedRabbitTests.Ordering_host_restart_reloads_the_pending_saga_and_exact_command_receipt`: System.NullReferenceException : Object reference not set to an instance of an object.
- `CommerceFlow.BrokerTests.DistributedRabbitTests.A_real_independent_inventory_process_restart_resumes_queued_work`: System.Security.Cryptography.CryptographicException : Key not valid for use in specified state.
