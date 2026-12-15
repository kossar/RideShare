#!/usr/bin/env bash
set -euo pipefail

SCOPE="${1:-all}"
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

run_backend() {
  local pg_container=""
  local prev_pg_conn="${TEST_POSTGRES_CONNECTION:-}"
  cleanup_pg() {
    if [ -n "$pg_container" ]; then
      echo "==> Backend: Stopping ephemeral PostgreSQL container ($pg_container)"
      docker rm -f "$pg_container" >/dev/null 2>&1 || true
      if [ -n "$prev_pg_conn" ]; then
        export TEST_POSTGRES_CONNECTION="$prev_pg_conn"
      else
        unset TEST_POSTGRES_CONNECTION
      fi
    fi
  }
  trap cleanup_pg EXIT

  if [ "${USE_POSTGRES:-0}" = "1" ]; then
    pg_container="rideshare-verify-pg-$$"
    echo "==> Backend: Starting ephemeral PostgreSQL 16 container ($pg_container)"
    docker run -d --rm --name "$pg_container" \
      -e POSTGRES_DB=ridesharedb \
      -e POSTGRES_USER=postgres \
      -e POSTGRES_PASSWORD=verify_test_password \
      -p 127.0.0.1:15432:5432 \
      --tmpfs /var/lib/postgresql/data \
      postgres:16-alpine >/dev/null
    local ready=0
    for _ in $(seq 1 30); do
      if docker exec "$pg_container" pg_isready -U postgres -d ridesharedb >/dev/null 2>&1; then
        ready=1
        break
      fi
      sleep 1
    done
    if [ "$ready" != "1" ]; then
      echo "Ephemeral PostgreSQL container did not become ready in time." >&2
      exit 1
    fi
    export TEST_POSTGRES_CONNECTION="Host=127.0.0.1;Port=15432;Database=ridesharedb;Username=postgres;Password=verify_test_password"
  fi

  echo "==> Backend: dotnet format --verify-no-changes"
  (cd "$REPO_ROOT/backend" && dotnet format RideShare.sln --verify-no-changes --exclude src/RideShare.Infrastructure/Persistence/Migrations)

  echo "==> Backend: dotnet build (0 warnings)"
  (cd "$REPO_ROOT/backend" && dotnet build RideShare.sln --configuration Release)

  echo "==> Backend: dotnet test"
  (cd "$REPO_ROOT/backend" && dotnet test RideShare.sln --configuration Release --no-build --verbosity minimal)

  echo "==> Contracts: OpenAPI contract invariants check"
  (cd "$REPO_ROOT" && node ./scripts/check-openapi-contract.mjs)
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
