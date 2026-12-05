#!/usr/bin/env bash
# Automated PostgreSQL backup script for RideShare production Docker Compose deployment.
# Usage: ./backup-postgres.sh [backup_dir] [retention_days]
# Example cron (daily at 03:15 UTC):
#   15 3 * * * /opt/rideshare/deploy/scripts/backup-postgres.sh /var/backups/rideshare 14 >> /var/log/rideshare-backup.log 2>&1

set -euo pipefail
umask 077

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
COMPOSE_FILE="${DEPLOY_DIR}/docker-compose.prod.yml"
ENV_FILE="${DEPLOY_DIR}/.env"

BACKUP_DIR="${1:-/var/backups/rideshare}"
RETENTION_DAYS="${2:-14}"

if [[ ! -f "${ENV_FILE}" ]]; then
  echo "ERROR: Environment file not found: ${ENV_FILE}" >&2
  exit 1
fi

# Read non-empty POSTGRES_DB / POSTGRES_USER from .env without executing arbitrary shell code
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

mkdir -p "${BACKUP_DIR}"

TIMESTAMP="$(date -u +%Y%m%dT%H%M%SZ)"
BACKUP_FILE="${BACKUP_DIR}/rideshare-${POSTGRES_DB}-${TIMESTAMP}.dump"
TMP_FILE="${BACKUP_FILE}.tmp"
trap 'rm -f "${TMP_FILE}"' EXIT

echo "[${TIMESTAMP}] Starting PostgreSQL backup for database '${POSTGRES_DB}'..."

docker compose -f "${COMPOSE_FILE}" --env-file "${ENV_FILE}" exec -T postgres \
  pg_dump -U "${POSTGRES_USER}" -d "${POSTGRES_DB}" --format=custom --compress=9 --no-owner --no-acl \
  > "${TMP_FILE}"

mv "${TMP_FILE}" "${BACKUP_FILE}"

BACKUP_SIZE="$(du -h "${BACKUP_FILE}" | cut -f1)"
echo "[${TIMESTAMP}] Backup completed: ${BACKUP_FILE} (${BACKUP_SIZE})"

if [[ "${RETENTION_DAYS}" =~ ^[0-9]+$ ]] && (( RETENTION_DAYS > 0 )); then
  find "${BACKUP_DIR}" -maxdepth 1 -type f -name "rideshare-${POSTGRES_DB}-*.dump" -mtime "+${RETENTION_DAYS}" -delete
  echo "[${TIMESTAMP}] Pruned backups older than ${RETENTION_DAYS} days."
fi
