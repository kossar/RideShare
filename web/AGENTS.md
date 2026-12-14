# Frontend Rules (`web/AGENTS.md`)

Applies to all changes under `/web`.

## 1. Runtime & Toolchain
- Node **22 LTS** (`web/.nvmrc` = `22`), Vite 8, Vitest 5, TypeScript, ESLint 9 flat config, Prettier.
- Keep `npm audit` clean (0 vulnerabilities). Do not introduce major framework upgrades (e.g. React 19 / MUI 7) unless explicitly scoped in an issue.

## 2. API Contracts & State
- **Never hand-edit `src/api/generated.ts`**. Regenerate via `.\scripts\generate-contracts.ps1` whenever the backend OpenAPI spec changes.
- Import API DTOs from `src/api/types.ts` (backed by `generated.ts`) rather than duplicating hand-written interfaces.
- Route all HTTP calls through `BaseService` (which handles JWT headers, `401` interception, and `getPaged<T>`). Never scatter raw `fetch`/`axios` calls in components.
- Store auth tokens exclusively via `authStorage.ts` (`localStorage` / `sessionStorage` Remember Me behavior).

## 3. Forms, UI & Accessibility
- Validate forms with `zod` + `react-hook-form` (`@hookform/resolvers/zod`) rather than manual `useState` validation boilerplate.
- Every data-fetching view must handle **loading** (skeletons/spinners), **empty**, and **error** states cleanly, plus pagination where applicable.
- Use MUI theme tokens (`theme.palette.*`, `sx` props) instead of hardcoded hex colors so dark/light mode works consistently.
- Once i18n (`i18next`) is introduced (M5 `#72`), put all user-visible strings in `et` and `en` translation namespaces — no hardcoded UI text.

## 4. Testing & Verification
- Add Vitest + `@testing-library/react` tests for new forms, flows, and state logic.
- Add or update Playwright real-browser smoke checks in `web/e2e/smoke.spec.ts` (`npm run test:e2e`) when adding new top-level routes or navigation flows — jsdom unit tests do not catch Vite bundle/runtime interop crashes.
- Always test and verify UI layouts, navigation, forms, and error feedback on mobile viewports (`360px`–`390px`) in addition to desktop when implementing or modifying UI: confirm zero horizontal overflow (`scrollWidth <= clientWidth`), unclipped labels/controls, visible primary CTAs, and visible validation/error banners on small screens (`npm run test:e2e` runs both `chromium` desktop and `mobile-chromium` projects).
- For cross-stack changes (auth/session, API proxy/Nginx, SignalR real-time flows, or critical PostgreSQL-backed user journeys), add or update golden-path coverage in `web/e2e-fullstack/fullstack.spec.ts` and run `.\scripts\test-e2e-fullstack.ps1` (Docker PostgreSQL 16 + Mailpit + real API + Nginx).
- Use direct subpath default imports from `@mui/icons-material/<IconName>` (e.g. `import MenuIcon from "@mui/icons-material/Menu"`), never barrel-import from `"@mui/icons-material"` (blocked by ESLint `no-restricted-imports`). `vite.config.ts` aliases icon subpaths to `@mui/icons-material/esm/*` so Vite 8 Rolldown resolves pure ESM icons without CJS interop crashes.
- No debug `console.log` statements or dead/unused files.
- Local verify: `.\scripts\verify.ps1 -Scope web` (includes `npm run test:e2e`).
