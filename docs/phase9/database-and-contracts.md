# Phase 9 owned data and API contracts

Status: **verified complete** in [final acceptance](completion.md), including real SQL application and four model-alignment gates. Existing order snapshots, inventory ledgers, financial receipts and Saga schemas are unchanged.

| Owner/schema | Added table | Invariants |
|---|---|---|
| Core/catalog | CacheRevision | Singleton key 1, generation nonnegative; transactionally increment with tracked catalog/availability edits |
| Core/messaging | NotificationIntents | Stable fact key, minimal owner/resource/kind/state, UTC times, six-attempt bound, paired lease ID/expiry, accepted acknowledgement and rowversion |
| Notifications/notifications | CommerceNotices | Stable accepted identity/fingerprint, minimal typed state, trace parent, private mail lease/retry/completion, rowversion; no customer email/address/token/card |
| Notifications/notifications | CommerceNoticeReads | Composite notice/reader key, UTC read time, local notice FK; per-reader admin state |
| Notifications/notifications | CommerceNoticeAudit | Notice FK, optional actor, bounded action, UTC time; acceptance/read/mail/replay audit |

There are no cross-owner database FKs. Recipient and resource identifiers in Notifications are external references checked by the authenticated Core facade; Notifications never joins Identity or Order databases. Source business facts and intent creation share one Core transaction. Remote acceptance and file completion are independent idempotent transactions.

```mermaid
erDiagram
    COMMERCE_NOTICES ||--o{ COMMERCE_NOTICE_READS : local_notice_key
    COMMERCE_NOTICES ||--o{ COMMERCE_NOTICE_AUDIT : local_notice_key
```

Core migration: 20261127083000_Phase9CacheAndNotificationIntents. Notifications migration: 20261127080726_Phase9CommerceNotices. Existing migrations are retained. All four owning models must pass has-pending-model-changes and actual SQL migration gates. No destructive data operation is needed to disable a Phase 9 feature.

## HTTP and event surface

- Authenticated Core `/api/v1/notifications`: current subject/admin audience list; `POST /{id}/read` is naturally idempotent, hidden foreign 404. Backend owns identity, pagination and scope.
- Private Notifications `/internal/v1/commerce-notices`: separate submit/read/manage scoped machine JWTs; stable typed facts and conflicting-replay rejection. Never expose this route through public gateway.
- Private Web `POST /internal/v1/notification-hints`: separate hint key/audience/scope, server-selected owner/admin group; emits zero-argument `refresh`. No notification body, token, price or status is transmitted to browsers.
- Cookie-authenticated `/hubs/notifications`: no client mutation or subscription methods. Origin/session controls remain mandatory.
- Protected Core `/api/v1/admin/system`: health, exhausted source/mail work and versioned reasoned replay; Web `/Monitoring` uses its server-held token and CSRF forms. Public gateway hides direct internal capability endpoints.
- Inventory's appended `LowStockAlert` work kind retains existing enum ordinals and strict producer/destination/version validation; empty customer/order/money fields and stable operation dedup prevent use as a financial command. Existing RabbitMQ receipt/outbox/inbox protocols remain authoritative for business effects.

See the DTOs in Contracts/Notifications/V1 and Contracts/Monitoring, scoped endpoint controllers and [acceptance](acceptance.md). These contracts passed real HTTP/security acceptance; preserve them during Phase 10 packaging.
