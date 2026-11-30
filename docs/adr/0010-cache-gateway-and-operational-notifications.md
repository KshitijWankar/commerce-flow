# ADR 0010: Disposable caching and optional operational composition

Date: 2026-11-27. Status: accepted by user; implementation verified in Phase 9 run 0bd4fee4d7e444b2a217a1e0dcce2674 ([completion](../phase9/completion.md)).

Keep SQL Server authoritative for cart writes, catalog revision, stock, money, receipts and Saga state. Use Redis only for bounded catalog/cart read projections. Commit catalog generation with source changes; include owner/cart rowversion in cache keys. Use SQL fallback on bounded cache failures.

Introduce optional YARP HTTPS ingress with fixed destinations, credential separation, explicit trusted proxies and unchanged backend authentication/ownership. Preserve Atomic default, existing single-host sessions and direct recovery endpoints. No cross-service database writes, mutation proxy retries, ticket-store migration or new broker dependency in Atomic.

Reuse the Notifications ownership boundary through durable scoped HTTPS facts, supporting Atomic without RabbitMQ. Independent Inventory low-stock facts use its existing outbox/inbox route. Stable IDs, payload fingerprints, SQL leases/audit and private file idempotency handle uncertain outcomes. SignalR emits empty refresh hints only; inbox reads remain authoritative.

Add a business-free host defaults leaf for opt-in restricted Serilog, OpenTelemetry and selective safe-read policies. Monitor SQL acceptance separately from asynchronous progress. Keep optional Redis/collector resources small and fixtures explicitly owned.

Consequences: more version reads and coarse cache churn; a distinct durable HTTP dispatcher; eventual inbox delivery; single-Web push topology. These are accepted costs for preserving correctness and current sessions. Revisit finer cache partitions, archival, shared tickets/backplane and production email only with evidence and separate scope. No exactly-once, performance, production deployment or Phase 9 verification claim follows from this decision.
