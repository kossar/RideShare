#!/usr/bin/env bash
# Restore a PostgreSQL custom-format backup created by backup-postgres.sh.
# Usage: ./restore-postgres.sh /path/to/rideshare-ridesharedb-YYYYMMDDTHHMMSSZ.dump

set -euo pipefail

if [[ $# -ne 1 ]]; then
  echo "Usage: $0 <path-to-backup.dump>" >&2
  exit 1
fi

BACKUP_FILE="$1"
if [[ ! -f "${BACKUP_FILE}" ]]; then
  echo "ERROR: Backup file not found: ${BACKUP_FILE}" >&2
  exit 1
fi

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
COMPOSE_FILE="${DEPLOY_DIR}/docker-compose.prod.yml"
ENV_FILE="${DEPLOY_DIR}/.env"

if [[ ! -f "${ENV_FILE}" ]]; then
  echo "ERROR: Environment file not found: ${ENV_FILE}" >&2
  exit 1
fi

get_env() {
  local key="$1"
  local default_val="$2"
  local val
  val="$(grep -E "^${key}=" "${ENV_FILE}" | tail -n 1 | cut -d '=' -f 2- | tr -d '\r' || true)"
  val="${val#\"}"
  val="${val%\"}"
  val="${val#\'}"
  val="${val%\'}"
  echo "${val:-${default_val}}"
}

POSTGRES_DB="$(get_env POSTGRES_DB ridesharedb)"
POSTGRES_USER="$(get_env POSTGRES_USER postgres)"

echo "Checking PostgreSQL availability..."
docker compose -f "${COMPOSE_FILE}" --env-file "${ENV_FILE}" exec -T postgres \
  pg_isready -U "${POSTGRES_USER}" -d "${POSTGRES_DB}" >/dev/null

echo "WARNING: This will overwrite database '${POSTGRES_DB}' using '${BACKUP_FILE}'."
read -r -p "Type 'RESTORE' to continue: " CONFIRM
if [[ "${CONFIRM}" != "RESTORE" ]]; then
  echo "Restore cancelled."
  exit 1
fi

restart_api() {
  echo "Starting API container..."
  docker compose -f "${COMPOSE_FILE}" --env-file "${ENV_FILE}" start api
}
trap restart_api EXIT

echo "Stopping API container to release active database connections..."
docker compose -f "${COMPOSE_FILE}" --env-file "${ENV_FILE}" stop api

echo "Restoring database '${POSTGRES_DB}'..."
docker compose -f "${COMPOSE_FILE}" --env-file "${ENV_FILE}" exec -T postgres \
  pg_restore -U "${POSTGRES_USER}" -d "${POSTGRES_DB}" --clean --if-exists --no-owner --no-acl --single-transaction \
  < "${BACKUP_FILE}"

echo "Restore complete. Verify health via: docker compose -f ${COMPOSE_FILE} --env-file ${ENV_FILE} ps"
