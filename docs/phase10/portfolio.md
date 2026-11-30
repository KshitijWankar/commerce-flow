# Demonstration and interview guide

CommerceFlow demonstrates C#/.NET 10, Clean Architecture, SQL-enforced business integrity, idempotent financial simulations and independently owned distributed services. Phase 10 Windows acceptance verifies 422 .NET identities and all fifteen browser identities. Additional local Linux-container evidence now covers Distributed interruption/recovery, 81-message replay before/after a four-owner cold restore, all 58 table HMACs and compatible API image rollback. Five packaged Distributed browser cases and 14 additional HTTP checks passed. Full image-security/hosted-Linux/release acceptance remains pending. [Exact evidence and limits](operational-verification.md). Do not describe the project as commercially deployed, highly available or benchmarked.

## Actual screenshots

These unmodified screenshots were captured during Phase 10 Windows browser run `browser-7530ea86de0a43ca91a6641e3d8f841f` on 2026-11-30. They were visually reviewed before copying: the storefront contains synthetic catalog data and original product illustrations; the administrator dashboard contains actual persisted simulator aggregates. Neither screenshot displays login credentials, customer emails, private delivery links or payment details. They show native Windows acceptance hosts, **not container hosting**. The earlier reviewed Phase 9 screenshots remain retained under `docs/images/phase9-*`.

![CommerceFlow administrator dashboard with simulated transaction totals](../images/phase10-windows-admin.png)

[Actual mobile storefront screenshot](../images/phase10-windows-storefront-mobile.png)

## Six demonstration scenarios

Start with [Windows operation](../windows-local-development.md) for the already launched application, or execute [container setup](deployment.md) and its pending acceptance before presenting that deployment. Sign in with a privately provisioned administrator in one browser and a synthetic Customer account in another. Use a new owned lab for contention/expiry demonstrations, so existing financial data remains intact. No default administrator password or destructive reset command is supplied.

1. **Normal purchase:** browse and filter catalog, select a variant, add one unit, review server-priced cart and shipping, checkout and select simulated Success. Show the durable order and stock movement. Expected: one capture, exact order amount, stock moved from reserved to sold, customer-owned status and administrator aggregate updates.
2. **Last-unit contention:** on an isolated prepared variant with one available unit, have two customers submit checkout. Expected: one reservation winner; available/reserved/sold remain nonnegative. Use the real acceptance suite for reproducible concurrency rather than claiming that two manual clicks prove it.
3. **Failure/compensation:** use simulated Failure and show the eventual terminal order state and returned stock. In Distributed, show intermediate accepted/pending operations before compensation finishes. Expected: no successful capture left behind and exact inventory reconciliation.
4. **Duplicate/uncertain command:** submit the same existing operation identity and payload again through the existing API or automated scenario. Expected: the retained receipt, not another payment/refund/reservation. The browser transport does not blindly retry mutations with new keys.
5. **Dependency recovery:** run the real broker/cache/notification interruption scenarios on their generated fixture projects. Show SQL-backed admission/read fallback, durable queued intents, restart and eventual reconciliation. Do not pause unrelated containers or delete a broker volume to stage the demonstration.
6. **Administration and tracing:** inspect real dashboard aggregates, customer ownership denial, protected stock/fulfillment actions, order history and notification inbox. Explain correlation IDs, privacy-filtered OTLP spans and empty SignalR refresh hints. An empty dashboard accurately reflects its dataset; create simulated transactions instead of fabricating metrics.

For an automated demonstration, use `verify-phase10.ps1 -Layer WindowsRegression` locally or the hosted Linux job. These run genuine SQL/broker/cache/browser scenarios and preserve every accepted identity. Raw fixture evidence is private. The public summaries must state which platform/profile actually passed.

## Technical discussion

**Why Atomic and Distributed?** Atomic keeps the common local checkout within one SQL transaction. Distributed demonstrates Saga/outbox/inbox and compensation without pretending that an HTTP response or broker acknowledgment alone establishes a financial outcome. They intentionally use different datasets.

**Where is correctness enforced?** Authoritative service SQL transactions, unique receipt identities, check constraints, row versions and inventory/payment state machines. Redis projections and live hints never authorize money or stock changes.

**Why one SQL process?** Separate databases/principals preserve ownership while keeping memory reasonable on a development PC. It is a shared failure domain, not production isolation or HA.

**Why persist keys but still log in again?** Data Protection keys protect cookies/private queued payloads, but Web's ticket store remains in memory. Restart ends login sessions. Deleting key/certificate volumes can also destroy access to queued reset material.

**Why doesn't a green subset complete Phase 10?** Linux packaged routes, real permissions, populated recovery, prior-image rollback, resource observation and actual CI runs are separate operational claims. Full completion requires their evidence plus Windows and Linux identity parity.

**How does a restore preserve idempotency?** A quiesced snapshot retains SQL receipts/Sagas/outbox/inbox, broker state and encryption material together. Restoring only a catalog database or resetting broker receipts can replay effects incorrectly. Exact persisted invariant comparisons are required before admission.

Resume statements currently supported: built a .NET 10 commerce system with Atomic and opt-in distributed checkout; verified 422 .NET and 15 Windows browser acceptance identities; implemented SQL-fenced Redis reads, HTTPS YARP ingress and durable simulated notifications; verified local four-owner container recovery with exact HMACs across 58 tables and 81-message duplicate replay before/after restore; rehearsed compatible API image rollback without SQL down migrations or volume deletion. Say **local secured simulation**, not production deployment. CI is implemented and statically validated; hosted execution is not verified. The approved hiring rubric score and final release-readiness claim remain deferred until full acceptance.
