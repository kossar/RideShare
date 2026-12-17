# Pre-PR Code Review Checklist (`.agents/review/checklist.md`)

Reviewers must cite these stable IDs (e.g., `[SEC-01]`, `[BE-03]`) for every finding. Only report concrete issues grounded in the actual diff — no speculative style nits already handled by ESLint/Prettier/analyzers.

## Security (`SEC-*`)
- `SEC-01`: Missing `[Authorize]` or weak authorization on mutating/private endpoints.
- `SEC-02`: IDOR / missing ownership check — trusts client-supplied user ID instead of `User.GetUserId()`, or allows modifying/deleting another user's resource.
- `SEC-03`: Injection risk — raw SQL string concatenation, unvalidated redirect, or `dangerouslySetInnerHTML` with user content.
- `SEC-04`: Secret, credential, JWT, or sensitive PII leaked in code, config, tests, or logs.
- `SEC-05`: Missing or bypassed input validation (`FluentValidation` / `zod`) or unbounded pagination/payload size.

## Backend (`BE-*`)
- `BE-01`: Layer dependency violation — `RideShare.Domain` or `RideShare.Application` referencing Infrastructure/API/EF Core/ASP.NET Core, or a new regression added to `ArchitectureTests` allowlists.
- `BE-02`: Unbounded query or `.Include(...)` entity graph on a list/read endpoint instead of SQL `.Select(...)` projection + `.AsNoTracking()`.
- `BE-03`: Missing `PagedResult<T>` / `PaginationParams` on list endpoint or missing DB index for new filter/sort columns.
- `BE-04`: Inconsistent clock usage — `DateTime.Now` used (breaks Npgsql `timestamptz`), wall-clock `DateTime.UtcNow` used instead of injected `TimeProvider`, or `DateTime.UtcNow` mixed inside a `TimeProvider`-injected service.
- `BE-05`: API contract changed without regenerating `contracts/openapi.json` and `web/src/api/generated.ts`.
- `BE-06`: Missing EF migration, unsafe/destructive migration, or missing rollback consideration.
- `BE-07`: Swallowed exceptions, wrong HTTP status code, or non-`ProblemDetails` error response.
- `BE-08`: Fat controller or SignalR hub — injects `UserManager`/`SignInManager`, `IUnitOfWork`/repositories, or `IConfiguration`, constructs/mutates `RideShare.Domain.Entities` directly, maps DTOs manually, or performs multi-step orchestration instead of calling a single Application service method and returning via `ControllerProblemExtensions`.
- `BE-09`: Anemic domain model or representable invalid state — state transitions, invariants, or coupled fields modeled as public-setter property bags or scattered service checks instead of encapsulated methods, value objects, or enums in `RideShare.Domain`.
- `BE-10`: Non-unified service result or control flow — uses ad-hoc raw error code strings instead of `ApiErrorCodes`, invents a parallel result type instead of `ServiceResult`/`ServiceResult<T>`, or throws custom rollback exceptions for normal control flow.
- `BE-11`: God-service bloat or copy-pasted cross-cutting helper — adds unrelated responsibilities to an oversized service instead of cohesive domain/application components, or duplicates validation/mapping/error-handling helpers across services.
- `BE-12`: Missing cross-feature lifecycle sweep — introduces or mutates an entity/invariant without updating sibling paths (e.g., seat-freeing paths notifying `OfferWaitlist`; user delete/lock/block clearing live GPS, active `TripShares`, and matches; multi-stop/segment rules applied across all ad/alert queries; GDPR `AccountDataExport`).
- `BE-13`: Concurrency, transaction, or post-commit cancellation hazard — multi-table writes outside `ExecuteInTransactionAsync`, inconsistent `FOR UPDATE` row-lock ordering (ABBA deadlock risk), TOCTOU check-then-act races, or post-commit realtime/email/push fan-out using the caller's `CancellationToken` instead of `CancellationToken.None`.

## Frontend (`FE-*`)
- `FE-01`: Hand-edited `web/src/api/generated.ts` or duplicated DTO interfaces instead of importing from `src/api/types.ts`.
- `FE-02`: Raw `fetch`/`axios` call bypassing `BaseService` or direct `localStorage` access bypassing `authStorage.ts`.
- `FE-03`: Missing loading, empty, or error state in a data-fetching view.
- `FE-04`: Hardcoded hex colors/inline styles that break dark/light mode instead of MUI theme tokens.
- `FE-05`: Hardcoded user-facing text when i18n is active for the touched area.
- `FE-06`: Broken state cleanup, missing `useEffect` dependencies, or memory/listener leak.
- `FE-07`: Mobile responsiveness regression (`360px`–`390px`) — horizontal overflow (`scrollWidth > clientWidth`), clipped or overlapping labels/controls, wrapped or off-screen primary CTAs, or off-screen/hidden validation and error banners on small screens.
- `FE-08`: Async race or silent-refresh state wipe — data-fetching effect/filter/pagination handler lacks `AbortController` or request-sequence guard against stale/cross-session responses, or silent JWT refresh / SignalR reconnect / transient background reload flashes full-page skeletons or wipes active user view/form state.
- `FE-09`: Controlled form or accessibility defect — numeric input coerces cleared/empty value to `0` on `onChange`, form state resets unexpectedly across wizard steps or stop edits, or interactive cards/inputs lack semantic `<button>`/keyboard semantics or accessible names (`aria-label` in `inputProps`).

## Testing (`TEST-*`)
- `TEST-01`: New behavior, bug fix, or security rule lacks automated test coverage.
- `TEST-02`: Tests assert trivial mocks/implementation details instead of real behavior or API contracts.
- `TEST-03`: Flaky/time-dependent/order-dependent test (e.g., relying on `DateTime.Now` or shared mutable DB state).
- `TEST-04`: Coverage regression or missing PostgreSQL/full-stack verification — changes to EF migrations, relational repository queries/locking, auth, SignalR, or Docker/Nginx lack PostgreSQL (`-UsePostgres`) or full-stack E2E (`test-e2e-fullstack.ps1`) verification, or drop backend coverage below the `scripts/check-coverage.ps1` ratchet floor.

## Scope & Hygiene (`SCOPE-*`)
- `SCOPE-01`: Unrelated refactors, drive-by formatting churn, or changes outside the issue's acceptance criteria.
- `SCOPE-02`: Acceptance criterion from the GitHub issue is missing or only partially implemented.
- `SCOPE-03`: Leftover debug `console.log`, commented-out dead code, or untracked temporary files.
