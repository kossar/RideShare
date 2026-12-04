# Pre-PR Code Review Checklist (`.agents/review/checklist.md`)

Reviewers must cite these stable IDs (e.g., `[SEC-01]`, `[BE-03]`) for every finding. Only report concrete issues grounded in the actual diff — no speculative style nits already handled by ESLint/Prettier/analyzers.

## Security (`SEC-*`)
- `SEC-01`: Missing `[Authorize]` or weak authorization on mutating/private endpoints.
- `SEC-02`: IDOR / missing ownership check — trusts client-supplied user ID instead of `User.GetUserId()`, or allows modifying/deleting another user's resource.
- `SEC-03`: Injection risk — raw SQL string concatenation, unvalidated redirect, or `dangerouslySetInnerHTML` with user content.
- `SEC-04`: Secret, credential, JWT, or sensitive PII leaked in code, config, tests, or logs.
- `SEC-05`: Missing or bypassed input validation (`FluentValidation` / `zod`) or unbounded pagination/payload size.

## Backend (`BE-*`)
- `BE-01`: Architecture violation (Domain/Application referencing Infrastructure/API, or business logic dumped directly in controllers).
- `BE-02`: Unbounded query or `.Include(...)` entity graph on a list/read endpoint instead of SQL `.Select(...)` projection + `.AsNoTracking()`.
- `BE-03`: Missing `PagedResult<T>` / `PaginationParams` on list endpoint or missing DB index for new filter/sort columns.
- `BE-04`: `DateTime.Now` used instead of `DateTime.UtcNow` (breaks Npgsql `timestamptz`).
- `BE-05`: API contract changed without regenerating `contracts/openapi.json` and `web/src/api/generated.ts`.
- `BE-06`: Missing EF migration, unsafe/destructive migration, or missing rollback consideration.
- `BE-07`: Swallowed exceptions, wrong HTTP status code, or non-`ProblemDetails` error response.

## Frontend (`FE-*`)
- `FE-01`: Hand-edited `web/src/api/generated.ts` or duplicated DTO interfaces instead of importing from `src/api/types.ts`.
- `FE-02`: Raw `fetch`/`axios` call bypassing `BaseService` or direct `localStorage` access bypassing `authStorage.ts`.
- `FE-03`: Missing loading, empty, or error state in a data-fetching view.
- `FE-04`: Hardcoded hex colors/inline styles that break dark/light mode instead of MUI theme tokens.
- `FE-05`: Hardcoded user-facing text when i18n is active for the touched area.
- `FE-06`: Broken state cleanup, missing `useEffect` dependencies, or memory/listener leak.

## Testing (`TEST-*`)
- `TEST-01`: New behavior, bug fix, or security rule lacks automated test coverage.
- `TEST-02`: Tests assert trivial mocks/implementation details instead of real behavior or API contracts.
- `TEST-03`: Flaky/time-dependent/order-dependent test (e.g., relying on `DateTime.Now` or shared mutable DB state).

## Scope & Hygiene (`SCOPE-*`)
- `SCOPE-01`: Unrelated refactors, drive-by formatting churn, or changes outside the issue's acceptance criteria.
- `SCOPE-02`: Acceptance criterion from the GitHub issue is missing or only partially implemented.
- `SCOPE-03`: Leftover debug `console.log`, commented-out dead code, or untracked temporary files.
