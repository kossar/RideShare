#!/usr/bin/env bash
set -euo pipefail

SCOPE="${1:-all}"
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

run_backend() {
  echo "==> Backend: dotnet format --verify-no-changes"
  (cd "$REPO_ROOT/backend" && dotnet format RideShare.sln --verify-no-changes --exclude src/RideShare.Infrastructure/Persistence/Migrations)

  echo "==> Backend: dotnet build (0 warnings)"
  (cd "$REPO_ROOT/backend" && dotnet build RideShare.sln --configuration Release)

  echo "==> Backend: dotnet test"
  (cd "$REPO_ROOT/backend" && dotnet test RideShare.sln --configuration Release --no-build --verbosity minimal)
}

run_web() {
  echo "==> Web: Prettier format:check"
  (cd "$REPO_ROOT/web" && npm run format:check)

  echo "==> Web: ESLint"
  (cd "$REPO_ROOT/web" && npm run lint)

  echo "==> Web: TypeScript typecheck"
  (cd "$REPO_ROOT/web" && npm run typecheck)

  echo "==> Web: Unit tests"
  (cd "$REPO_ROOT/web" && npm run test:ci)

  echo "==> Web: Production build"
  (cd "$REPO_ROOT/web" && npm run build)

  if [ "${SKIP_E2E:-0}" != "1" ]; then
    echo "==> Web: Browser E2E smoke tests (Playwright)"
    (cd "$REPO_ROOT/web" && npm run test:e2e)
  fi
}

case "$SCOPE" in
  all)
    run_backend
    run_web
    ;;
  backend)
    run_backend
    ;;
  web)
    run_web
    ;;
  *)
    echo "Usage: $0 [all|backend|web]" >&2
    exit 1
    ;;
esac

echo "All mechanical checks passed ($SCOPE)!"
