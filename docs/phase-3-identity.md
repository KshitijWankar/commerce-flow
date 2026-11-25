# Phase 3: Identity, JWT and protected management

Status: Phase 3 COMPLETE at 110/110 verified tests, including recovery/lifecycle SQL completion and clean saved transitive audit. See phase-3-completion.md. Earlier implementation-time verification notes below are historical.

## Catalog prerequisite accepted
Inspected phase3-catalog_net10.0_20261125162050.trx and ...162056.trx: 54 unit plus 22 integration = 76 executed/passed, no failures/skips. The four SqlCatalogQueryTests cases all passed. Latest user audit was run in normal PowerShell but its output was not saved under artifacts/phase3; requested confirmation. The preceding saved audit is clean and the existing Pkcs patch remains in the resolved graph.

## Design
ASP.NET Core Identity owns password hashing, normalized email/usernames, lockout, security stamps, roles and stores. CommerceUser has GUID keys and an IsActive flag. Identity tables live in the identity schema using the existing CommerceFlowDbContext; Domain never references Identity. Normalized email has a database unique index as well as framework validation.

Existing order CustomerId values are logical references, not retroactively constrained to Identity users. Adding a FK would require a deliberate data/backfill policy and changes to existing SQL fixtures; no destructive rewrite or fake users is performed.

Public registration always assigns Customer. DTOs contain no role/activation fields, so role overposting cannot grant privileges. Administrator assignment is an explicit Development operator command, never a public endpoint or default seeded password. It requires supplied credentials and invalidates existing sessions through a new security stamp.

API clients receive a 15-minute HMAC-SHA256 JWT using Microsoft's JsonWebTokenHandler. JwtBearer validates signature, allowed algorithm, issuer, audience, lifetime and expiration (15-second clock skew). MapInboundClaims=false preserves sub/role semantics. Claims contain subject, random token ID, security stamp and server-loaded roles; no password or signing key.

Each authenticated request also checks the current database account: active, unlocked, same stamp and same roles. Password change, disabling, stamp change or role change therefore invalidates a previously signed token. This deliberately trades extra database reads for simple immediate revocation. No refresh tokens are implemented; clients log in again after expiry. This is application authentication, not a full OAuth/OIDC authorization server.

JWT signing key must be base64 containing >=32 cryptographically random bytes. Never put it in appsettings or source. Production fails startup without it; Development permits public catalog/smoke use but login returns 503 until configured. This preserves the working public shell without an insecure development signing key. Real clients must use HTTPS. Browser cookie/BFF integration remains future UI work; never store API tokens in browser local storage.

RequireUniqueEmail plus a unique normalized-email index handle race safety. Login errors are generic 401; five failed attempts lock the account for 15 minutes. Registration/login share a per-remote-IP 20/minute limiter (no forwarded-IP trust configured). CORS stays closed by default. Self-service profile returns 404 for another account, even for an administrator; there is no incidental administrator bypass.

## Management
ManageCatalog and ManageInventory policies require an authenticated Administrator role. All management controllers are policy-protected. Principal ID supplies the actor; clients cannot provide it. Account routes require authentication and self-ownership.

Changes use DTOs and explicit domain methods, never model binding EF entities. Updates require the eight-byte SQL rowversion encoded in base64; stale requests return 409. No-op edits still force a version-checked update, avoiding an accidental stale-version bypass.

Stock receipts append a Received movement with actor/reason and increment availability; they never overwrite reserved/sold counts. Total stock capacity includes all counters to avoid later integer overflow. Threshold is nonnegative and zero is preserved. Notifications are not implemented just because a threshold is stored.

An append-only application audit row records successful category/product/price/stock/threshold changes. Registration and password changes also record audit rows. These commit with the change in a local SQL transaction. Payloads contain selected business metadata, never credentials/JWTs. Rowversion conflict rollback must also remove the attempted audit/movement inserts.

## Routes
Public:
- POST /api/v1/auth/register -> 201 account (Customer only), 400 validation.
- POST /api/v1/auth/login -> 200 bearer token, generic 401 failure, 429 rate limit.
- Existing catalog endpoints remain public.

Authenticated self-service:
- GET /api/v1/accounts/me
- GET /api/v1/accounts/{id} (self only; otherwise 404)
- POST /api/v1/accounts/me/password (current and new password; success revokes the old token)

Administrator:
- POST /api/v1/admin/categories
- POST /api/v1/admin/products (first variant and opening stock atomically)
- GET/PUT/DELETE /api/v1/admin/products/{id} (delete is soft deletion)
- PUT /api/v1/admin/products/{productId}/variants/{variantId}/price (parent relationship checked)
- GET /api/v1/admin/inventory/{id}
- POST /api/v1/admin/inventory/{id}/receipts
- PUT /api/v1/admin/inventory/{id}/threshold

Missing authentication -> 401; valid Customer on admin routes -> 403; invisible/missing resource -> 404; stale version/unique conflict -> 409. Do not treat an authentication policy as resource ownership validation.

## Files
- Contracts/Identity and Administration: request validation and response schemas.
- Application/Identity/IAccounts.cs, Administration/IManagement.cs: focused use-case ports.
- Infrastructure/Identity: user, Identity account service, role/admin setup.
- Infrastructure/Administration/SqlManagement.cs: explicit mutations with audit/concurrency.
- Domain/Administration/AuditLog.cs; additive Product.UpdateDetails and stock receipt/threshold rules.
- API/Security: JWT creation/validation and policy names.
- API controllers, composition root and exception handler.
- DbContext Identity base/schema; audit and inventory entity mappings.
- IntegrationTests/AuthenticationHttpTests.cs and IdentityManagementSqlTests.cs.
- UnitTests/ManagementRuleTests.cs.
- scripts/prepare-identity-packages.ps1 and verify-phase3.ps1.

InitialPersistence and its existing business rules/tests are preserved. A new additive IdentityAndAdministration migration must be generated with matching EF tools, not invented by hand.

## Run complete verification in ordinary Windows PowerShell
From repository root:

    & .\scripts\verify-phase3.ps1 -CreateIdentityMigration

The workflow restores pinned Microsoft Identity/JwtBearer 10.0.15 packages, audits direct/transitive dependencies, builds, generates/rebuilds/applies the additive migration, seeds roles/catalog, runs ALL old/new tests and smoke checks. It uses a temporary random signing key only in the process environment and restores previous values. It never prints/persists that key or creates a default administrator.

Reports: artifacts/phase3/verification.json, vulnerabilities.json, migrations.sql and a unique security-tests-* TRX directory. No success report is written on failure. Required SQL/security test classes must actually be present and passed; filtered/empty results cannot satisfy the gate.

## Persistent local configuration
API project has a UserSecretsId. In normal PowerShell, generate a key in memory using RandomNumberGenerator, then store it with dotnet user-secrets set Jwt:SigningKey <base64> --project src/CommerceFlow.API. Avoid echoing keys or putting them in shell history literals. Environment variable Jwt__SigningKey is an alternative.

For explicit local admin setup, supply CommerceFlowAdmin__Email and CommerceFlowAdmin__Password through environment or User Secrets, then run:

    dotnet run --project src/CommerceFlow.API --no-launch-profile -- --environment Development --provision-admin=true

No credentials belong in Git or test artifacts. Registration passwords used in tests are randomly generated fixture data, not seeded credentials.

## Verification status
- Catalog prerequisite 76/76: confirmed from TRX.
- New domain/architecture unit suite: 62/62 passed.
- Source syntax check: all C# source parsed, zero syntax errors; this is not semantic compilation.
- Full new auth/management build: pending packages.
- New SQL/auth integration scenarios: written, not executed yet.
- Additive migration: not generated/applied yet.
- New dependency audit: pending normal-terminal execution; no suppression or clean-audit claim for unrestored packages.

HTTP tests cover missing/expired/wrong issuer/wrong audience/wrong signature/unsigned JWT, policy role separation, self ownership and every unauthenticated management route. SQL tests cover real registration/hash/role overposting, login/lockout, password change revocation, role/active/stamp revocation, existing-account ownership and administrator CRUD/stock/audit/stale rollback.

## Interview questions
1. Why Identity instead of a custom users table with hashes? The framework supplies established hashing/versioning, normalization, password validation, lockout, security stamps and role stores; custom cryptography adds risk.
2. Does a valid signature prove the account is still allowed? No. Current account/stamp/role checks prevent disabled or demoted users from reusing a still-unexpired signed token.
3. What is the difference between 401, 403 and ownership 404? 401 lacks valid authentication; 403 is a valid account without policy permission; ownership 404 avoids disclosing another customer's resource.
4. Why validate rowversion on a no-op edit? Otherwise no UPDATE might be issued and an old version could be accepted and audited falsely.
5. How are stock receipts different from setting Available? A receipt is an accountable delta that preserves reserved/sold stock and ledger reconciliation.
6. Why is a JWT not encrypted user data? It is signed and readable by its holder; store only necessary claims and protect the bearer token.

Phase 4 remains prohibited until Phase 3's full checks and remaining acceptance work (including password reset/account flows, complete management coverage and documentation) are satisfied.


## Current acceptance review
The normal-terminal 101-test reports and clean audit were inspected. This verifies the original account/JWT/administration subset. Password reset and remaining category/variant operations are now added, with 82 selected non-SQL passes and a generated category-version migration. See phase-3-completion.md for exact endpoints, local delivery privacy, SQL upgrade scenarios and the required full verification gate. Do not treat the old implementation-time missing-package notes as current blockers.

Final closure: latest 110-case TRX reports verify the recovery/category/variant completion scenarios and both applied migrations. The earlier 101/82 counts above are historical checkpoints, superseded by docs/phase-3-completion.md.
