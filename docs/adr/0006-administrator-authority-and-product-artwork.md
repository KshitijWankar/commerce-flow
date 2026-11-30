# ADR 0006: Explicit administrator authority and curated product artwork

Date: 2026-11-25. Status: accepted and verified in Phase 5 (208 .NET cases and two browser journeys passed).

## Context
Operators need edit/refund/customer workflows without impersonating purchasers or duplicating order/stock rules. Product media must be legal, work locally and preserve existing database upgrade scenarios.

## Decision
Expose administrator-only API endpoints through explicit application ports. Share existing commerce transaction code behind an explicit administrative path; customer paths retain ownership checks. Preserve financial customer ownership, record real administrator identity, and namespace actor-scoped receipts. Customer management changes activity/security stamps, never roles or passwords, and protects administrator/self targets.

Persist only whitelisted original local SVG asset keys in an optional dependent ProductImages table. Existing products retain fallback artwork without forced data rewrites. Product version checks protect edits. Keep all existing migrations and append two narrow migrations for stock adjustment shape and media selection.

## Consequences
Business authority stays in backend use cases; frontend tests cannot substitute for SQL integrity tests. Auditing and idempotency semantics remain explicit. Curated media avoids external licensing/upload/security infrastructure; arbitrary merchant uploads and physical-return/partial-refund workflows remain out of scope. No new service or runtime infrastructure is required.
