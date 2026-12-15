#!/usr/bin/env bash
# Exports contracts/openapi.json from backend/API, regenerates web/src/api/generated.ts,
# and syncs mobile/src/api/generated.ts when /mobile is scaffolded with a generate:api script.
# See docs/adr/ADR-005-mobile-stack.md for the mobile contract codegen layout.
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
API_PROJECT="$REPO_ROOT/backend/src/RideShare.API/RideShare.API.csproj"
OPENAPI_PATH="$REPO_ROOT/contracts/openapi.json"

if [[ "${1:-}" != "--no-build" ]]; then
  echo "==> Building backend API (Release)"
  dotnet build "$API_PROJECT" --configuration Release
fi

echo "==> Exporting OpenAPI spec to contracts/openapi.json"
JWT__Key="${JWT__Key:-00000000000000000000000000000000}" \
  dotnet run --project "$API_PROJECT" --configuration Release --no-build --no-launch-profile -- --export-openapi "$OPENAPI_PATH"

echo "==> Generating TypeScript API types (web/src/api/generated.ts)"
(cd "$REPO_ROOT/web" && npm run generate:api)

# Sync mobile OpenAPI TypeScript types when /mobile is scaffolded (ADR-005).
MOBILE_DIR="$REPO_ROOT/mobile"
MOBILE_PKG_JSON="$MOBILE_DIR/package.json"
if [[ -f "$MOBILE_PKG_JSON" ]]; then
  if node -e 'const fs=require("fs"); const pkg=JSON.parse(fs.readFileSync(process.argv[1],"utf8")); process.exit(pkg.scripts && typeof pkg.scripts["generate:api"] === "string" && pkg.scripts["generate:api"].trim().length > 0 ? 0 : 1);' "$MOBILE_PKG_JSON"; then
    echo "==> Generating mobile TypeScript API types (mobile/src/api/generated.ts)"
    (cd "$MOBILE_DIR" && npm run generate:api)
  else
    echo "==> Skipping mobile TypeScript API types (mobile/package.json does not define a 'generate:api' script)"
  fi
else
  echo "==> Skipping mobile TypeScript API types (/mobile not yet scaffolded; target: mobile/src/api/generated.ts)"
fi

echo "Contracts regenerated successfully!"
