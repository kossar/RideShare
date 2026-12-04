# Security Rules (`.agents/rules/security.md`)

Applies to all backend, frontend, and infrastructure changes.

1. **Authorization & Ownership (IDOR Prevention):**
   - Every create/update/delete endpoint and private read endpoint must require `[Authorize]` unless explicitly public (e.g., login/register/public ride listings).
   - Always derive the acting user ID from the authenticated JWT claims (`User.GetUserId()`), **never** from a client-supplied request body or query parameter.
   - Verify resource ownership (or explicit `Admin` role) before mutating or returning user-private data; return `403 Forbidden` or `404 Not Found` on unauthorized access.
2. **Input & Query Safety:**
   - Never concatenate user input into raw SQL; use EF Core LINQ or parameterized queries exclusively.
   - Validate all external inputs at the boundary (`FluentValidation` on backend, `zod` on frontend).
   - Enforce pagination upper bounds (`PageSize <= 100`) and rate/size limits on user-generated payloads.
3. **Secrets & PII:**
   - Never commit secrets, JWT signing keys, SMTP passwords, connection strings, or `.env` files. Use `dotnet user-secrets` locally and environment variables/GitHub Secrets in CI/CD.
   - Never log passwords, JWTs, refresh tokens, or raw `Authorization` headers.
   - Do not expose internal stack traces or database errors to API clients in production (`ProblemDetails` only).
4. **Frontend Safety:**
   - Never use `dangerouslySetInnerHTML` with untrusted user content (e.g., ride descriptions, chat messages, reviews).
   - Protect authenticated routes with `<ProtectedRoute>` and clear expired/invalid tokens on `401`.
