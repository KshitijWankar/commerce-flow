# ADR 0008: Extract existing credential delivery through an owned HTTP service
Date: 2026-11-26. Status: accepted and verified; Phase 7 COMPLETE (295 .NET cases, seven browser checks).

## Context
Phase 6 verified 254 .NET cases and six browser checks. IPasswordResetDelivery already separates Identity token authority from private simulated email delivery. Core commerce still relies on one local SQL transaction.

## Decision
Introduce a separately publishable Notifications.Worker with inward Domain/Application/Infrastructure dependencies, its own context/database/migrations and small versioned HTTP contracts. Keep Local default; activate Remote explicitly. Use framework JWT with separate key/audience/scope and normal HTTPS validation. Keep production mail unavailable until a real provider is configured.

Persist encrypted service-owned jobs and safe audits before acknowledging. Serialize duplicate IDs, bind content fingerprints, claim rows with leases/rowversions, bound retries, clear terminal credential payloads and use idempotent atomic private simulation files. No shared commerce DB access or cross-service SQL transaction.

## Consequences
One extra .NET host and second database fit the existing engine; restart/failure handling is independent. Local development uses one Windows identity and does not claim physical privilege isolation. HTTP acceptance is durable only after acknowledgement; a crash before acceptance can require a fresh user request. External email delivery remains at-least-once unless a provider supports stronger deduplication. Key-ring protection/persistence and safe credential retention are operational responsibilities.

RabbitMQ/Saga/outbox/inbox and order/in-app notification features remain later scope. Final verification must preserve 254 .NET and six browser identities, audit all 12 projects and prove owned SQL/TLS/profile/failure behavior without mocks replacing relational tests.

