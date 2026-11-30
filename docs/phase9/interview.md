# Phase 9 interview discussion

Answers describe the verified Phase 9 implementation:411 .NET and 15 browser acceptance cases passed. [Completion/evidence/limits](completion.md).

**Why read SQL on a cache hit?** Cart rowversion and catalog generation decide whether a disposable projection is current. This trades one small authoritative query for simple correctness and durable cart ownership. It does not promise zero database traffic.

**What prevents a stale fill after an edit?** The editor increments a SQL generation in its business transaction. An earlier read can finish populating only its earlier generation key; later reads obtain the new generation. Rollback restores both changes. TTL bounds obsolete entry retention.

**Could cached prices or availability approve checkout?** No. Backend checkout re-reads SQL and validates quote/version/stock under its existing transaction or Distributed Saga protocol. Redis outage affects speed, not financial authority.

**Why is notification delivery not exactly once?** A sender can lose the acknowledgement after the receiver commits. The same stable fact ID and canonical fingerprint make replay idempotent. SQL leases bound workers; duplicate identities do not create duplicate notices/files. A conflicting payload is rejected rather than silently accepted.

**How does rollback affect notifications?** Core order-history intents and low-stock facts participate in the source business transaction. A failure before commit leaves neither a false notification nor a partial financial effect. Network and file I/O happen after durable claims, outside business transactions.

**Why retain exhausted attempts?** Silent deletion would lose committed user-visible work. Protected, reasoned, rowversion-checked replay resets attempts on the original identity and records audit history. Source delivery and private mail completion have separate retry budgets.

**Why is SignalR only a hint?** A socket can disconnect or miss messages. The SQL-backed owner-filtered inbox survives restart; an empty refresh event causes an authenticated read. Neither order state nor private customer data is broadcast. Reconnection and manual refresh recover missed hints.

**Does the gateway replace backend authorization?** No. It validates API JWTs at ingress and filters private routes/headers, while backend validation still checks current account, role, session and resource ownership. Web cookie tickets and CSRF remain in Web. Cookie-to-API and bearer-to-Web forwarding are explicitly separated.

**Why not retry every failure?** A lost mutation response can mean success. Blind retries can duplicate effects or amplify outages. Only safe reads use the bounded retry/circuit policy; durable command identities and existing receipts govern business mutations. 401/403/404/409 remain business/auth results.

**How do traces cross RabbitMQ and restart?** W3C context accompanies existing transport work and persists with notification facts. Consumer/publication/delivery spans correlate the operation across service boundaries. Replays retain business identities; trace attributes are not metric labels. No authenticated request body, token or card data is exported.

**What does healthy mean?** Liveness means the process can respond; SQL readiness means it can accept durable work. A disconnected broker, ageing unpublished outbox, quarantined consumer or failed notification can degrade asynchronous completion while SQL acceptance remains available. A TCP connection alone does not prove order completion.

**What limitations would you challenge as a reviewer?** Global revision churn, single-host tickets/SignalR, development-only simulated mail, SQL tombstone retention, no production HA and no measured scale guarantee. Packaged deployment and CI remain Phase 10 proposal work; current services and package graph passed ordinary-PowerShell acceptance. These are explicit limits, not hidden claims.
