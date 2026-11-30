# Phase 9 configuration and rollout

Status: verified in [Phase9 completion](completion.md). Earlier troubleshooting commands below remain available for focused regressions; final acceptance passed411 .NET/15 browser cases. Phase10 packaging is proposal-only.

All new capabilities are opt-in. Keep existing Atomic/Distributed and Local/Remote reset settings. Supply credentials through environment variables or .NET User Secrets; never copy fixture credentials into tracked appsettings. Double underscores below are environment nesting separators.

| Host | Setting | Purpose/default |
|---|---|---|
| API | Cache__Mode | Disabled (default) or Redis; unknown values fail startup |
| API | Cache__KeyNamespace | Non-secret deployment namespace; host additionally isolates database/profile |
| API | ConnectionStrings__Redis | Real StackExchange.Redis configuration; non-loopback requires TLS; allowAdmin false |
| API, Inventory, Notifications, Web | Notifications__CommerceEnabled | false default; enable producers, delivery worker and inbox/hints together after migrations |
| API | Notifications__BaseUrl | Fixed private Notifications HTTPS origin |
| API, Notifications | Notifications__SigningKey | Existing distinct machine-delivery key; never user JWT key |
| API, Notifications | Existing notification issuer/audience/client settings | Preserve Phase 7 scoped inter-service authentication |
| Notifications | Notifications__HintBaseUrl | Optional fixed private Web HTTPS origin; omitted means durable inbox without push |
| Web, Notifications | Notifications__HintSigningKey | Separate random 32-byte base64 key for hints only |
| Gateway | Gateway__WebBaseUrl, Gateway__ApiBaseUrl | Distinct fixed HTTPS origins, no credentials/path/query |
| Gateway | Gateway__PublicHosts | Explicit semicolon-separated host allowlist |
| Gateway | Jwt__SigningKey, Jwt__Issuer, Jwt__Audience | Match selected API profile; backend still validates account/session/roles |
| Web/API | GatewayForwarding__Enabled | false default; enable only behind configured trusted ingress |
| Web/API | GatewayForwarding__KnownProxy, GatewayForwarding__AllowedHosts | Explicit proxy IPs and public hosts; no wildcard trust |
| Six hosts | Observability__Enabled | false default; restricted Serilog and OTel |
| Six hosts | Observability__TraceRatio | Parent-based root sampling ratio; fixture uses 1 |
| Six hosts | Observability__OtlpEndpoint | Optional collector root; HTTPS or isolated loopback HTTP |
| Six hosts | Observability__OtlpHeaders | Optional private collector authentication; treat as a secret |
| API | Resilience__ReadPoliciesEnabled | false default; bounded safe read policy on owned-commerce client |

Notifications__CommerceOutboxDirectory selects the private commerce simulation directory (default LocalApplicationData/CommerceFlow/CommerceNotificationsOutbox); Notifications__OutboxDirectory remains the separate reset simulation directory. Keep commerce simulation outside the repository/public web root, with private ACLs. Real production email is not implemented. Browser sessions remain single-host; Redis is not introduced as a ticket store or SignalR backplane.

## Staged rollout

1. Back up owned databases using the existing operator procedure. Restore/audit packages and build. Check all four EF models, inspect generated forward SQL, apply only additive migrations to each owning database. Never run Down on financial stores for feature rollback.
2. Leave flags disabled and run all baseline tests. Generation bookkeeping can be present without Redis. Enable Redis read cache and verify real authenticated health, SQL fallback and invalidate-on-write behavior. Cache data needs no migration or recovery backup.
3. Configure separately owned Notifications and distinct scoped keys; apply its migration. Enable commerce producers/delivery and Web inbox. Existing historical orders are not silently backfilled. Verify stable facts and owner/admin boundaries before optional hints.
4. Enable observability with an approved private collector and bounded sampling/export. Verify privacy before publishing logs/traces. Collector loss must not block commerce.
5. Start optional Gateway; validate TLS and allowlists. Enable trusted forwarding on the intended backends, test sessions/CSRF/redirects/WS and private route denial. Preserve direct operator recovery addresses. Enable the selective read policy separately.
6. Run the consolidated acceptance before calling Phase 9 complete. No performance, HA, cloud deployment or memory benchmark is implied by configured limits.

Rollback is configuration-first: bypass Gateway; disable read caching/telemetry/hints/new producers independently. Leave additive schema, SQL history, accepted notification rows and in-flight intents intact. Continue dispatch/reconciliation of already committed facts where possible. Do not discard notification intents or change financial/Saga identities to make recovery look successful. Removing new producers does not erase their committed work.

## Verification

From ordinary PowerShell in the repository, with .NET 10, trusted development HTTPS certificate, running LocalDB and Docker Linux engine:

```powershell
.\scripts\verify-phase9.ps1
```

The runner uses the shared workspace NuGet cache; requires live security-audit access; prepares/audits the pinned self-hosted SignalR asset and verifies the authentic matching-release MIT attribution (see ../../third-party/README.md); restores EF tools; builds and checks all four models/migration scripts; publishes independent services; executes SQL/Redis/broker tests; preserves baseline browser identities; exercises new gateway/notification/recovery journeys; verifies actual OTLP privacy and cleanup. It may apply forward additive migrations to existing development Core/Notifications databases, matching the established verification workflow; it never drops those databases. Disposable browser/test databases have guarded unique names. Ports include Redis 18879 and feature gateway 18897; do not run concurrent fixtures on the same fixed ports.

RabbitMQ/Redis images are resolved to real upstream digests for the run. Redis is loopback-only, ACL-authenticated, disposable, 128 MB cache/256 MB container; no persistence. Fixtures may stop only their inspected uniquely owned containers/processes. Reports are private ignored artifacts and can contain test-session material. Do not publish raw Playwright traces or private simulated mail.

For the 7efed1b8 integration failure repair, run `.\scripts\verify-phase9.ps1 -FocusedRepairChecks` first. It selects 47 repair-group cases and requires actual provider readiness and owned cleanup, while keeping audits/build/model gates. It writes only focused completion evidence with Phase9Complete=false. After this passes, run the unparameterized full command above. The Redis ACL includes the provider's required HMSET and UNLINK commands while retaining cf:* key scoping and no administrative commands.

## One Redis ACL for fixtures and local deployment

Use **infra/redis/compose.yml** for the documented local Redis setup as well as the consolidated/focused test fixture. There is no separate permissive test ACL. Provide a generated CF_REDIS_PASSWORD through the environment and a unique Compose project; the file generates the hashed cf_cache ACL inside the container, disables the default user, binds only loopback and retains the cf:* key prefix. Do not copy an alternative grant-all ACL into a deployment override. Managed/external Redis must apply the equivalent reviewed cf_cache command and key restrictions, with TLS for non-loopback access.

Microsoft.Extensions.Caching.StackExchangeRedis 10.0.15 calls KeyDeleteAsync for RemoveAsync. Resolved StackExchange.Redis 2.7.27 selects UNLINK on a supporting Redis server and otherwise DEL. Both explicit commands are allowed only for cf:* keys. Multi-field cache writes require HMSET, reads use HMGET, expiration/refresh require EXPIRE/PEXPIRE; authentication/connection metadata commands retain the existing explicit configuration. Adding UNLINK does not grant CONFIG, ACL administration, unrestricted key access or an unrestricted command category.

Provider references: [Microsoft RedisCache RemoveAsync](https://github.com/dotnet/aspnetcore/blob/v10.0.15/src/Caching/StackExchangeRedis/src/RedisCache.cs), [StackExchange.Redis delete selection](https://github.com/StackExchange/StackExchange.Redis/blob/2.7.27/src/StackExchange.Redis/RedisDatabase.cs). Any provider/server version change must rerun the real preflight covering set/get/refresh/TTL/remove/repeated remove, explicit scoped UNLINK, out-of-prefix GET/UNLINK denial and CONFIG denial. Do not infer success from SQL fallback or replace these checks with an in-memory cache.

Standalone storefront verification uses scripts/browser-fixture-auth.ps1 to create private per-run JWT signing settings before seed/host startup. It does not need an operator JWT key or the full verifier's environment. That same key is retained for the fixture's Remote API restart and the caller's settings are restored at cleanup. No signing key, token or cookie value is included in diagnostic reports. Use scripts/verify-phase9-storefront-browser.ps1 for the original administrator/customer case first, then the complete storefront suite; this is not complete Phase9 acceptance.

For the feature-browser process-exit repair, use `.\scripts\verify-phase9.ps1 -FeatureBrowserOnly` after local process contracts pass. This provisions real owned fixtures and validates the three feature journeys, actual typed zero Node exit, OTLP/privacy/restarts and cleanup without rerunning the full .NET/baseline browser suites. It writes a focused report only, with Phase9Complete=false. Inspect node-process-start.json/node-process.json for safe process metadata; raw logs remain private. A successful TAP/JSON report cannot override an unknown or nonzero process exit.
