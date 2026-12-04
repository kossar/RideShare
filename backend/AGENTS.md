# Backend Rules (`backend/AGENTS.md`)

Applies to all changes under `/backend`.

## 1. Architecture (Enforced by `RideShare.ArchitectureTests`)
- 4-project Clean Architecture layout:
  - `RideShare.Domain` — entities, enums, domain primitives (no EF Core, ASP.NET, or Infrastructure references).
  - `RideShare.Application` — DTOs, validators (`FluentValidation`), service/repository interfaces, pagination types.
  - `RideShare.Infrastructure` — EF Core `AppDbContext`, migrations, repositories, Identity/JWT services.
  - `RideShare.API` — thin controllers, middleware, filters, DI registration, OpenAPI export.
- Do not add AutoMapper or other reflection-based mapping libraries; use explicit projections and mapping methods.

## 2. Data Access & Queries
- **Never** load unbounded tables or full `.Include(...)` entity graphs for list/read endpoints. Use SQL-level `.Select(...)` projections directly to DTOs and `.AsNoTracking()` for read-only queries.
- All list endpoints must use `PaginationParams` (clamped `PageSize` 1..100, default 20) and return `PagedResult<T>`.
- Add composite database indexes in `AppDbContext` when introducing new filter/sort columns.
- Always use `DateTime.UtcNow` (never `DateTime.Now`) for `timestamptz` compatibility with Npgsql 10.

## 3. Validation, Contracts & Errors
- Add or update a `FluentValidation` validator in `RideShare.Application/Validators/` for every request DTO. Validation failures return RFC 7807 `ValidationProblemDetails` (`400`, `application/problem+json`) via `FluentValidationActionFilter`.
- Keep API route prefixes consistent (`api/v{version:apiVersion}/[controller]`, e.g. `api/v1/<Resource>`).
- Whenever you add/modify controllers, routes, or request/response DTOs, regenerate OpenAPI contracts before committing:
  - Windows: `.\scripts\generate-contracts.ps1`
  - Linux/macOS: `./scripts/generate-contracts.sh`

## 4. Testing & Tooling
- Use the shared `RideShareWebApplicationFactory` in `RideShare.IntegrationTests` (supports isolated PostgreSQL via `TEST_POSTGRES_CONNECTION` and isolated EF InMemory fallback).
- Add unit tests for validators/domain logic and integration tests for new endpoints, authorization rules, and edge cases.
- Keep NuGet audit clean (0 vulnerabilities); do not add `NoWarn` suppressions for `NU190*`.
- Local verify: `.\scripts\verify.ps1 -Scope backend`.
