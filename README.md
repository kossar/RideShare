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
- .NET SDK (currently .NET 6.0; upgrading to .NET 10 LTS in [#19](https://github.com/kossar/RideShare/issues/19))
- Node.js 18+ & npm
- PostgreSQL 14+ (local database `ridesharedb`)

### Backend (`/backend`)

Configure local secrets once (never commit passwords or JWT keys — see `backend/API/appsettings.Development.example.json`):
```bash
cd backend/API
dotnet user-secrets set "ConnectionStrings:Connection" "Host=localhost;Port=5432;Database=ridesharedb;Username=postgres;Password=<your-password>"
dotnet user-secrets set "JWT:Key" "<at-least-32-random-characters>"
```

Then build, test, and run:
```bash
cd backend
dotnet build RideShare.sln
dotnet test RideShare.sln
dotnet run --project API/API.csproj
```

### Web Frontend (`/web`)
```bash
cd web
cp .env.example .env.local
npm ci --legacy-peer-deps
npm start
```

## Contributing & Workflow

See [`CONTRIBUTING.md`](CONTRIBUTING.md) for branch conventions, `status:*` issue labels, and mechanical verification requirements.
