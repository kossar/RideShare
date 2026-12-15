#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
COMPOSE_FILE="$REPO_ROOT/docker-compose.e2e.yml"
PROJECT_NAME="rideshare-e2e"
export E2E_WEB_PORT="${E2E_WEB_PORT:-18080}"
export E2E_MAILPIT_PORT="${E2E_MAILPIT_PORT:-18025}"
export E2E_BASE_URL="http://127.0.0.1:${E2E_WEB_PORT}"
export E2E_MAILPIT_URL="http://127.0.0.1:${E2E_MAILPIT_PORT}"

if ! docker info >/dev/null 2>&1; then
  echo "Docker daemon is not running or unreachable." >&2
  exit 1
fi

cleanup() {
  if [ "${KEEP_STACK:-0}" != "1" ]; then
    echo "==> Tearing down ephemeral E2E stack"
    docker compose -p "$PROJECT_NAME" -f "$COMPOSE_FILE" down -v --remove-orphans
  fi
}
trap cleanup EXIT

echo "==> Starting ephemeral full-stack E2E environment (Postgres 16 + Mailpit + API + Web)"
BUILD_FLAG="--build"
if [ "${NO_BUILD:-0}" = "1" ]; then
  BUILD_FLAG=""
fi

# shellcheck disable=SC2086
if ! docker compose -p "$PROJECT_NAME" -f "$COMPOSE_FILE" up -d $BUILD_FLAG; then
  docker compose -p "$PROJECT_NAME" -f "$COMPOSE_FILE" logs --tail=100
  exit 1
fi

echo "==> Waiting for Web, API (/health), and Mailpit to become ready..."
READY=0
for _ in $(seq 1 90); do
  if curl -fsS "${E2E_BASE_URL}/health" >/dev/null 2>&1 && curl -fsS "${E2E_MAILPIT_URL}/api/v1/info" >/dev/null 2>&1; then
    READY=1
    break
  fi
  sleep 2
done
if [ "$READY" != "1" ]; then
  docker compose -p "$PROJECT_NAME" -f "$COMPOSE_FILE" logs --tail=100
  exit 1
fi

echo "==> Running full-stack Playwright E2E tests against $E2E_BASE_URL"
if ! (cd "$REPO_ROOT/web" && npm run test:e2e:fullstack); then
  docker compose -p "$PROJECT_NAME" -f "$COMPOSE_FILE" logs --tail=100 api
  exit 1
fi

echo "Full-stack PostgreSQL E2E suite passed!"
