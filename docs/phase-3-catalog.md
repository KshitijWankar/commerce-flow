# Phase 3 first increment: public catalog queries

Status: VERIFIED. Inspected the normal-terminal catalog TRX reports: 76/76 tests passed, including all four SQL query cases. Identity/admin work now follows in phase-3-identity.md.

## Purpose and decisions
Expose useful read-only catalog behavior before adding authenticated write operations. Keep DTOs independent of EF, controllers thin, and query SQL in Infrastructure. ICatalogQueries is a narrow use-case boundary, not a generic repository.

Contracts contains shared query/response schemas. Application references Contracts and Domain; Domain/Contracts have no infrastructure packages. This deliberately shares stable wire-shaped read models with the use-case interface rather than duplicating identical mappings across layers. API owns HTTP validation/status semantics; Infrastructure also validates input for direct use-case callers.

SQL projects prices/availability using active variants grouped per product and a left join to stock. Missing stock displays zero. Products without active variants are hidden until configured. Soft deletion is explicit at customer read boundaries so historical/admin queries need not accidentally hide order references.

Name/price sorts use product ID as deterministic tie-breaker. Defaults: page 1, 24 items; limits: 100 items/page, page <= 10000, search <= 100 characters. SQL does filtering, counting, ordering and paging; whole tables are not materialized. Counts/items are separate reads and may drift during concurrent edits, acceptable for browsing. Availability is a display value; reservation transactions remain authoritative.

Use Contains for parameterized literal substring search, not raw wildcard SQL. Case/accents follow SQL Server database collation. No full-text search or cache is claimed. Cancellation tokens flow through every query.

## Files
- Contracts/Catalog/CatalogContracts.cs: bounded query input and response DTOs.
- Application/Catalog/ICatalogQueries.cs: read use cases.
- Infrastructure/Catalog/SqlCatalogQueries.cs: SQL Server projections.
- API/Controllers/CatalogController.cs and ApiHost.cs: routes/controller discovery/DI.
- Application project reference and architecture test: permit pure Contracts dependency.
- IntegrationTests/HealthTests.cs: six HTTP query-validation cases.
- IntegrationTests/SqlCatalogQueryTests.cs: SQL pagination/sort/filter, soft deletion, missing stock, literal percent search.

## Routes
GET /api/v1/catalog/products?page=1&pageSize=24&sort=price-asc&search=keyboard
Optional categoryId is a GUID. Sort: name, price-asc, price-desc.
GET /api/v1/catalog/products/{id}
GET /api/v1/catalog/categories

List returns items/page/pageSize/totalCount. Detail returns 404 when missing/deleted/unconfigured. Invalid query returns 400 application/problem+json with validation errors. No persistence entities are serialized.

## Verification
All eight projects build with zero warnings/errors; 62 non-SQL tests pass (54 unit/eight real HTTP), both smoke checks pass. Four new SQL query tests compile but are pending execution. Prior Phase 2 SQL acceptance remains valid; no migration/domain changes in this increment.

Normal PowerShell, repository root:

    dotnet test CommerceFlow.sln --no-restore --logger "trx;LogFilePrefix=phase3-catalog" --results-directory artifacts/phase3/test-results

Run online transitive audit too:

    dotnet package list --project CommerceFlow.sln --vulnerable --include-transitive --no-restore --format json --source https://api.nuget.org/v3/index.json

This increment adds no packages; existing resolved dependency versions are unchanged.

## C# / interview questions
- Why a deterministic tie-breaker? Equal names/prices otherwise allow rows to shuffle between offset pages.
- Why project DTOs in SQL? Fetch only needed columns and avoid leaking EF entities/navigation graphs.
- Why left join stock? A configured variant can exist before a stock row; display zero instead of hiding the product.
- Does displayed availability guarantee purchase? No; the transactional reservation rechecks authoritative stock.
- Why keep schema unchanged? These reads use the verified model and need no destructive changes to existing data.

Next increments add Identity-backed authentication, role/policy/ownership enforcement and protected administration; no password/token logic is hand-rolled.


Verified closure: phase3-catalog_net10.0_20261125162050.trx contains 54 passing unit tests; ...162056.trx contains 22 passing integration cases. All four SqlCatalogQueryTests cases specifically Passed, no failed/skipped results. Earlier pending execution statements describe the previous increment.
