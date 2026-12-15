# Backend Rules (`backend/AGENTS.md`)

Applies to all changes under `/backend`.

## 1. Architecture & Layer Boundaries (Enforced by `RideShare.ArchitectureTests`)
- 4-project Clean Architecture layout:
  - `RideShare.Domain` — rich domain entities, value objects, enums, state transitions, and domain primitives (no EF Core, ASP.NET, or Infrastructure references).
  - `RideShare.Application` — use-case services, DTOs, validators (`FluentValidation`), service/repository interfaces, `ServiceResult`, pagination types.
  - `RideShare.Infrastructure` — EF Core `AppDbContext`, migrations, repositories, Identity/JWT services.
  - `RideShare.API` — thin controllers/hubs, middleware, filters, DI registration, OpenAPI export.
- Do not add AutoMapper or other reflection-based mapping libraries; use explicit projections and mapping methods.
- **Thin Controllers & Hubs**:
  - Controllers (`RideShare.API.Controllers.*`) and SignalR hubs (`RideShare.API.Hubs.*`) must only bind/validate request inputs, enforce `[Authorize]` / rate-limiting attributes, invoke a **single** Application service method, and return responses via `ControllerProblemExtensions` (`ToProblemActionResult`, `ProblemResponse`, `ValidationProblemResponse`).
  - **Forbidden in controllers and hubs**: `UserManager<T>` / `SignInManager<T>` (`Microsoft.AspNetCore.Identity`), `IUnitOfWork` / repositories (`RideShare.Application.Interfaces`), `IConfiguration` (`Microsoft.Extensions.Configuration`), direct `RideShare.Domain.Entities` construction or mutation, manual entity-to-DTO mapping, and multi-step business orchestration.
  - Existing legacy violations are frozen in the `ArchitectureTests` ratchet allowlist and must only shrink over time.
- **Rich Domain & Unrepresentable Invalid States**:
  - Enforce state transitions, invariants, and business rules inside `RideShare.Domain` entities and value objects (via constructors, factory methods, and domain behavior methods) rather than anemic public-setter property bags mutated by services.
  - Use strongly-typed value objects or enums for coupled fields (e.g., status + timestamp/reason pairs, coordinates, ranges) so invalid states are unrepresentable at compile time and construction time.
- **Service Cohesion**:
  - Keep Application services cohesive and scoped to a single bounded responsibility. Avoid growing god-services and do not copy-paste cross-cutting helpers across services — push domain rules into `RideShare.Domain` and extract shared application logic into focused Application helpers/services.

## 2. Data Access, Queries & Clock
- **Never** load unbounded tables or full `.Include(...)` entity graphs for list/read endpoints. Use SQL-level `.Select(...)` projections directly to DTOs and `.AsNoTracking()` for read-only queries.
- All list endpoints must use `PaginationParams` (clamped `PageSize` 1..100, default 20) and return `PagedResult<T>`.
- Add composite database indexes in `AppDbContext` when introducing new filter/sort columns.
- **Clock (`TimeProvider`)**: Always inject `TimeProvider` and read `_timeProvider.GetUtcNow().UtcDateTime` for timestamps and time comparisons. Never use `DateTime.Now` (breaks Npgsql `timestamptz` and deterministic testing), and never mix raw `DateTime.UtcNow` inside `TimeProvider`-injected services.

## 3. Validation, Contracts, Results & Errors
- Add or update a `FluentValidation` validator in `RideShare.Application/Validators/` for every request DTO. Validation failures return RFC 7807 `ValidationProblemDetails` (`400`, `application/problem+json`) via `FluentValidationActionFilter`.
- **Unified Results & Error Codes**: Return `ServiceResult` / `ServiceResult<T>` from Application services and use `ApiErrorCodes` constants for machine-readable error codes. Do not introduce parallel result types or ad-hoc raw error code strings, and never throw custom rollback exceptions for normal business or validation control flow.
- Keep API route prefixes consistent (`api/v{version:apiVersion}/[controller]`, e.g. `api/v1/<Resource>`).
- Whenever you add/modify controllers, routes, or request/response DTOs, regenerate OpenAPI contracts before committing:
  - Windows: `.\scripts\generate-contracts.ps1`
  - Linux/macOS: `./scripts/generate-contracts.sh`

## 4. Testing & Tooling
- Use the shared `RideShareWebApplicationFactory` in `RideShare.IntegrationTests` (supports isolated PostgreSQL via `TEST_POSTGRES_CONNECTION` and isolated EF InMemory fallback).
- Add unit tests for validators/domain logic and integration tests for new endpoints, authorization rules, and edge cases.
- Keep NuGet audit clean (0 vulnerabilities); do not add `NoWarn` suppressions for `NU190*`.
- Local verify: `.\scripts\verify.ps1 -Scope backend`.
- **PostgreSQL & coverage ratchet**: When modifying EF migrations, repository locking/queries (`IsRelational()` paths), concurrency, or idempotency, run `.\scripts\verify.ps1 -Scope backend -UsePostgres -CheckCoverage` (requires Docker; enforces >= 85% line / >= 70% branch coverage via `scripts/check-coverage.ps1`, excluding Migrations and `obj/`).
