# Production Deployment Runbook

This guide covers automated container image publishing to GitHub Container Registry (GHCR), production environment configuration, TLS termination, database migrations, and PostgreSQL backup/restore procedures for **RideShare** (*Tahan Küüti*).

---

## 1. Container Images & Release Pipeline (GHCR)

The [`.github/workflows/release.yml`](../.github/workflows/release.yml) workflow builds and publishes two production container images to GitHub Container Registry on every push to `master`, every semver tag (`v*.*.*`), or manual `workflow_dispatch`:

| Service | Image | Dockerfile | Default Port |
| --- | --- | --- | --- |
| Backend API (.NET 10) | `ghcr.io/kossar/rideshare-api` | `backend/src/RideShare.API/Dockerfile` | `8080` |
| Web Frontend (Nginx SPA + `/api/` proxy) | `ghcr.io/kossar/rideshare-web` | `web/Dockerfile` | `8080` |

### Image Tagging Strategy

- `latest` — latest successful build from `master`
- `master` — branch pointer for `master`
- `1.2.3` and `1.2` — semantic version tags created when pushing a Git tag like `v1.2.3`
- `sha-<commit>` — immutable commit SHA tag (recommended for pinned deployments and rollbacks)

### Authenticating a Production Host to GHCR

If the repository/packages are private, create a GitHub Personal Access Token (classic or fine-grained) with `read:packages` scope and log in on the host:

```bash
echo "$GHCR_READ_TOKEN" | docker login ghcr.io -u <github-username> --password-stdin
```

---

## 2. Environment Variables & Secrets

Start from [`deploy/.env.prod.example`](../deploy/.env.prod.example):

```bash
cp deploy/.env.prod.example deploy/.env
chmod 600 deploy/.env
```

> **Security:** Never commit `deploy/.env` to Git. Generate all secrets with a CSPRNG (e.g., `openssl rand -base64 32` for `POSTGRES_PASSWORD`, `openssl rand -base64 48` for `JWT_KEY`).

### Required Variables

| Variable | Description | Example |
| --- | --- | --- |
| `DOMAIN` | Public HTTPS hostname served by Caddy and allowed by API CORS | `rideshare.example.com` |
| `POSTGRES_PASSWORD` | Strong random password for PostgreSQL (`>= 24` chars) | *(generated via `openssl rand -base64 32`)* |
| `JWT_KEY` | Symmetric signing key for JWTs (**minimum 32 characters**) | *(generated via `openssl rand -base64 48`)* |

### Optional / Configurable Variables

| Variable | Default | Description |
| --- | --- | --- |
| `GHCR_OWNER` | `kossar` | GitHub owner/org for GHCR image paths |
| `IMAGE_TAG` | `latest` | Tag to deploy (`latest`, `1.2.3`, or `sha-<commit>`) |
| `POSTGRES_DB` | `ridesharedb` | PostgreSQL database name |
| `POSTGRES_USER` | `postgres` | PostgreSQL username |
| `JWT_ISSUER` | `rideshare.ee` | JWT `iss` / `aud` claim value |
| `AUTO_MIGRATE` | `false` | If `true`, API applies pending EF Core migrations on startup |
| `EMAIL_PROVIDER` | `Console` | Set to `Smtp` in production to send real notification emails |
| `EMAIL_SMTP_HOST` | *(empty)* | SMTP server hostname (required when `EMAIL_PROVIDER=Smtp`) |
| `EMAIL_SMTP_PORT` | `587` | SMTP port (STARTTLS on `587`, implicit TLS on `465`) |
| `EMAIL_SMTP_USERNAME` | *(empty)* | SMTP username |
| `EMAIL_SMTP_PASSWORD` | *(empty)* | SMTP password |
| `EMAIL_FROM_EMAIL` | `noreply@rideshare.ee` | Sender address for outbound emails |
| `EMAIL_FROM_NAME` | `Tahan Kuuti` | Sender display name |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | *(empty)* | Optional OpenTelemetry OTLP collector endpoint (e.g. `http://otel-collector:4317`) |

---

## 3. Option A (Recommended): VPS Deployment with Docker Compose & Caddy (HTTPS)

### Request Flow

```text
Internet (HTTPS :443 / HTTP :80)
   │
   ▼
Caddy (automatic Let's Encrypt TLS + HSTS)
   │  internal Docker network only
   ▼
Web (Nginx unprivileged :8080)
   ├── /*     → Static React SPA
   └── /api/  → Backend API (.NET 10 :8080) → PostgreSQL 16 (:5432)
```

PostgreSQL, API, and Web are **not exposed on host ports** in `deploy/docker-compose.prod.yml`; only Caddy binds host ports `80` and `443`.

### Initial Server Setup

1. Provision a Linux VPS (Ubuntu 24.04 LTS or Debian 12, 2 vCPU / 2 GB RAM minimum) with Docker Engine and Docker Compose v2 installed.
2. Point your DNS `A` (and optionally `AAAA`) record for `DOMAIN` to the server's public IP address.
3. Configure the host firewall to allow only SSH (`22`), HTTP (`80` for ACME challenges & redirect), and HTTPS (`443`):
   ```bash
   sudo ufw allow 22/tcp
   sudo ufw allow 80/tcp
   sudo ufw allow 443/tcp
   sudo ufw allow 443/udp
   sudo ufw enable
   ```
4. Copy the `deploy/` directory to `/opt/rideshare/deploy` on the server, create `deploy/.env` with `chmod 600`, and log in to GHCR if the package is private.
5. Start the stack:
   ```bash
   cd /opt/rideshare/deploy
   docker compose -f docker-compose.prod.yml pull
   docker compose -f docker-compose.prod.yml up -d
   ```
6. Verify TLS and health:
   ```bash
   docker compose -f docker-compose.prod.yml ps
   curl -fsS "https://${DOMAIN}/nginx-health"
   curl -fsS "https://${DOMAIN}/api/v1/Faq" > /dev/null && echo "API OK"
   ```

### Updating to a New Release

Pin `IMAGE_TAG` in `deploy/.env` (e.g. `IMAGE_TAG=1.2.0` or `IMAGE_TAG=sha-abc1234`), then pull and recreate:

```bash
cd /opt/rideshare/deploy
docker compose -f docker-compose.prod.yml pull
docker compose -f docker-compose.prod.yml up -d --remove-orphans
```

---

## 4. Option B: Managed PaaS (DigitalOcean App Platform / Fly.io)

If you prefer a managed platform instead of a self-managed VPS:

- **Database:** Provision a managed PostgreSQL 16 instance with automated daily backups and TLS required (`Ssl Mode=Require` in `ConnectionStrings__Connection`).
- **API service:** Deploy `ghcr.io/kossar/rideshare-api:<tag>` listening on port `8080`.
  - Set `ASPNETCORE_ENVIRONMENT=Production` and `DISABLE_HTTPS_REDIRECTION=true` (TLS terminates at the platform load balancer).
  - Configure `Cors__AllowedOrigins__0=https://<your-web-domain>`.
  - Configure health checks: liveness `/health/live`, readiness `/health/ready`.
- **Web service:** Deploy `ghcr.io/kossar/rideshare-web:<tag>` listening on port `8080` (health check `/nginx-health`).
  - Route `/api/*` at the platform ingress/router to the API service, or rebuild the Web image with `--build-arg VITE_API_BASE_URL=https://api.<your-domain>/api/` if serving API on a separate subdomain.
- **Secrets:** Store `ConnectionStrings__Connection`, `JWT__Key`, and `Email__SmtpPassword` in the platform's encrypted secrets store (DigitalOcean encrypted env vars or `fly secrets set`).

---

## 5. Database Migrations

### Single-Instance Deployment (`AUTO_MIGRATE=true`)

For a single API container (standard VPS Compose setup), setting `AUTO_MIGRATE=true` in `deploy/.env` causes the API to run `Database.MigrateAsync()` once on startup before serving traffic.

### Explicit Pre-Deploy Migrations (Multi-Instance / Controlled Rollouts)

Keep `AUTO_MIGRATE=false` (the production default in `deploy/docker-compose.prod.yml`) and apply migrations explicitly before switching traffic:

1. **Take a backup first** (`./scripts/backup-postgres.sh`).
2. Generate an idempotent SQL migration script from the release commit (locally or in CI with the .NET SDK + `dotnet-ef`):
   ```bash
   cd backend
   dotnet ef migrations script --idempotent \
     --project src/RideShare.Infrastructure/RideShare.Infrastructure.csproj \
     --startup-project src/RideShare.API/RideShare.API.csproj \
     --output ../deploy/migrations.sql
   ```
   *(Alternatively, build a self-contained EF migration bundle with `dotnet ef migrations bundle --self-contained -r linux-x64`.)*
3. Apply the idempotent SQL script to the production database:
   ```bash
   cd /opt/rideshare/deploy
   docker compose -f docker-compose.prod.yml exec -T postgres \
     psql -v ON_ERROR_STOP=1 -U "${POSTGRES_USER:-postgres}" -d "${POSTGRES_DB:-ridesharedb}" \
     < migrations.sql
   ```
4. Recreate the `api` and `web` containers with the new `IMAGE_TAG`.

> **Note on reverse-proxy client IP forwarding:** When running behind Caddy and Nginx, configure ASP.NET Core `ForwardedHeadersMiddleware` with explicit trusted proxy networks if you need per-client-IP rate limiting in `AuthRateLimitingMiddleware` (otherwise all proxied requests share the Nginx container IP).

---

## 6. Automated PostgreSQL Backups & Restore

### Automated Daily Backups

[`deploy/scripts/backup-postgres.sh`](../deploy/scripts/backup-postgres.sh) creates compressed PostgreSQL custom-format dumps (`pg_dump --format=custom --compress=9`) with `umask 077` permissions and prunes local backups older than the retention window (default 14 days).

Make the scripts executable on the server and schedule via `cron`:

```bash
chmod +x /opt/rideshare/deploy/scripts/backup-postgres.sh /opt/rideshare/deploy/scripts/restore-postgres.sh
sudo mkdir -p /var/backups/rideshare
sudo chmod 700 /var/backups/rideshare
```

Add to `crontab -e`:

```cron
# Daily PostgreSQL backup at 03:15 UTC, keep 14 days locally
15 3 * * * /opt/rideshare/deploy/scripts/backup-postgres.sh /var/backups/rideshare 14 >> /var/log/rideshare-backup.log 2>&1
```

> **Off-site copies:** Sync `/var/backups/rideshare` to encrypted object storage (e.g., S3, Backblaze B2, or DigitalOcean Spaces) using `rclone sync` or `aws s3 sync` after each backup, and test a restore quarterly on a staging host.

### Restoring from a Backup

[`deploy/scripts/restore-postgres.sh`](../deploy/scripts/restore-postgres.sh) stops the `api` container to release database connections, restores the dump atomically (`--clean --if-exists --single-transaction`), and starts `api` back up:

```bash
/opt/rideshare/deploy/scripts/restore-postgres.sh /var/backups/rideshare/rideshare-ridesharedb-20261205T031500Z.dump
```

After restore, verify that `api` passes `/health/ready`:

```bash
docker compose -f /opt/rideshare/deploy/docker-compose.prod.yml ps
```

---

## 7. Observability, Health Checks & Rollback

### Health Endpoints

- `GET /health/live` — liveness probe (process responsive, no external dependency check)
- `GET /health/ready` — readiness probe (verifies PostgreSQL connectivity; returns `503 Unhealthy` without leaking connection details if DB is unreachable)
- `GET /nginx-health` — Web container Nginx liveness probe

### Logs & Telemetry

The API emits structured JSON logs (Serilog `CompactJsonFormatter`) to stdout, including `CorrelationId` (echoed via `X-Correlation-ID`) and `TraceId`:

```bash
docker compose -f /opt/rideshare/deploy/docker-compose.prod.yml logs -f --tail=100 api
```

To export OpenTelemetry traces and metrics, set `OTEL_EXPORTER_OTLP_ENDPOINT` in `deploy/.env` to your collector's gRPC/HTTP OTLP endpoint.

### Rollback Procedure

1. Set `IMAGE_TAG` in `deploy/.env` to the previous known-good `sha-<commit>` or semver tag.
2. Pull and restart:
   ```bash
   cd /opt/rideshare/deploy
   docker compose -f docker-compose.prod.yml pull
   docker compose -f docker-compose.prod.yml up -d
   ```
3. If the failed release included a destructive schema migration, restore the pre-deploy database backup via `deploy/scripts/restore-postgres.sh` before starting the previous `IMAGE_TAG`.
