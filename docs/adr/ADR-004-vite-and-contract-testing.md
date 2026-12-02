# ADR-004: Migrate Web Frontend to Vite + Vitest & OpenAPI Contract Testing

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related Issues:** #11, #20, #21

## Context
The web frontend (`/web`) was bootstrapped with Create React App (`react-scripts` 5.0.1), which is deprecated and brings 84 `npm audit` vulnerabilities, slow webpack builds, an alpha date-picker dependency (`@mui/x-date-pickers` `5.0.0-alpha.1`), and a vulnerable `axios` 0.26.1 client. Additionally, frontend TypeScript DTOs were hand-maintained and drifted from backend API models (e.g. `Date` vs ISO strings).

## Decision
1. **Migrate build & test tooling** from Create React App to **Vite + Vitest + React Testing Library** (#20).
2. **Enforce strict mechanical checks** via TypeScript strict mode, ESLint (`@typescript-eslint/strict`, `react-hooks`, `jsx-a11y`, `no-console: error`), Prettier, and Husky + `lint-staged` (#11).
3. **Establish OpenAPI as the single contract source of truth**: export `contracts/openapi.json` from `/backend` and generate TypeScript types/clients via `openapi-typescript`, verified for zero drift in CI (#21).

## Consequences
- **Positive:** Fast dev/build feedback, elimination of CRA's vulnerability tree, compile-time detection of backend/frontend contract drift, and a reusable contract pipeline for future `/mobile` apps.
- **Negative:** Requires migrating CRA environment variables (`REACT_APP_*` -> `VITE_*`) and test setup to Vitest.
