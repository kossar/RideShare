# API Contracts

This directory holds the backend-exported OpenAPI specification (`openapi.json`), which acts as the single source of truth for `/web` (and future `/mobile`) API types.

## Regenerating Contracts

Whenever a backend controller route or API DTO changes, regenerate both `contracts/openapi.json` and `web/src/api/generated.ts`:

- **Windows (PowerShell):**
  ```powershell
  .\scripts\generate-contracts.ps1
  ```
- **Linux / macOS:**
  ```bash
  ./scripts/generate-contracts.sh
  ```

## CI Drift & Regression Checks

`.github/workflows/contracts-ci.yml` regenerates `contracts/openapi.json` and `web/src/api/generated.ts` on every pull request touching backend or contract files, fails if `git diff --exit-code` detects uncommitted drift, and runs `node ./scripts/check-openapi-contract.mjs` to enforce OpenAPI contract invariants and block breaking schema regressions.

For mobile client integration details (auth/refresh lifecycle, SignalR `/hubs/rides`, `/api/v1/Devices`, pagination, and deep links), see [`docs/mobile-api.md`](../docs/mobile-api.md).
