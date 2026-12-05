# RideShare

Monorepo for the RideShare ride-sharing platform.

## Repository Structure

```text
/backend     # .NET Web API & domain/data layers
/web         # React + TypeScript web application
/contracts   # Exported OpenAPI specs & generated shared API clients
/docs        # Architecture Decision Records (docs/adr/) & technical guides
```

*(Future `/mobile` apps will live alongside `/web` and consume `/contracts`.)*

## Architecture & Decisions

See [`docs/adr/README.md`](docs/adr/README.md) for the recorded architectural decisions:
- **ADR-001:** Single monorepo structure
- **ADR-002:** Target .NET 10 LTS backend runtime
- **ADR-003:** 4-project Clean Architecture (`Domain`, `Application`, `Infrastructure`, `API`)
- **ADR-004:** Vite + Vitest web toolchain & OpenAPI contract testing

## Quick Start

### Prerequisites
- .NET 10 LTS SDK (pinned via `backend/global.json`)
- Node.js 22 LTS & npm
- PostgreSQL 14+ (local database `ridesharedb`)

### Backend (`/backend`)

Configure local secrets once (never commit passwords or JWT keys — see `backend/src/RideShare.API/appsettings.Development.example.json`):
```bash
cd backend/src/RideShare.API
dotnet user-secrets set "ConnectionStrings:Connection" "Host=localhost;Port=5432;Database=ridesharedb;Username=postgres;Password=<your-password>"
dotnet user-secrets set "JWT:Key" "<at-least-32-random-characters>"
```

Then build, test, and run:
```bash
cd backend
dotnet build RideShare.sln
dotnet test RideShare.sln
dotnet run --project src/RideShare.API/RideShare.API.csproj
```

### Web Frontend (`/web`)
```bash
cd web
cp .env.example .env.local
npm ci
npm run dev
```

### Docker Compose & Production Deployment
- **Local full stack (Docker Compose):** Copy [`.env.example`](.env.example) to `.env` and run `docker compose up --build`.
- **Production deployment & GHCR releases:** See [`docs/deployment.md`](docs/deployment.md) and [`deploy/`](deploy/) for GHCR image publishing, Caddy HTTPS reverse proxy configuration, migrations, and PostgreSQL backup/restore scripts.

## Contributing & Workflow

See [`CONTRIBUTING.md`](CONTRIBUTING.md) for branch conventions, `status:*` issue labels, and mechanical verification requirements.
