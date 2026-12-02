#!/usr/bin/env bash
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

echo "Contracts regenerated successfully!"
