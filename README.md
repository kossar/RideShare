# RideShare

Monorepo for the RideShare platform.

## Repository Structure

```text
/backend     # .NET Web API & domain/data layers
/web         # React + TypeScript web application (imported from kossar/RideShare-FE)
/contracts   # Exported OpenAPI specs & generated shared API clients
/docs        # Architecture Decision Records (docs/adr/) & project documentation
```

*(Future `/mobile` apps will live alongside `/web` and consume `/contracts`.)*

## Quick Start

### Backend (`/backend`)
```bash
cd backend
dotnet build API/API.csproj
dotnet run --project API/API.csproj
```

### Web Frontend (`/web`)
```bash
cd web
npm install --legacy-peer-deps
npm start
```
