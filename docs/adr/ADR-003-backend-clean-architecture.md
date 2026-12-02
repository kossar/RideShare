# ADR-003: Simplify Backend to 4-Project Clean Architecture

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related Issues:** #22

## Context
The original backend solution contains **18 projects**, 4 parallel model/DTO hierarchies (`Domain.App` -> `DAL.App.DTO` -> `BLL.App.DTO` -> `API.DTO.v1`), and 6x AutoMapper mappings per write for a 7-entity CRUD domain. Despite this boilerplate, layer boundaries leaked in practice (`API.DTO.v1` and `BLL.App` directly referenced `DAL.App.DTO`, and DTO projects pulled in `Microsoft.Extensions.Identity.Stores`).

## Decision
Consolidate the backend into **4 clean source projects** plus dedicated test projects:

```text
backend/
  src/
    RideShare.Domain/            # Entities, enums, domain rules (zero EF/API/Identity UI deps)
    RideShare.Application/       # Use cases/services, DTOs, FluentValidation, interfaces
    RideShare.Infrastructure/    # EF Core AppDbContext, Migrations, Identity, Persistence
    RideShare.API/               # Controllers/endpoints, auth, middleware, OpenAPI
  tests/
    RideShare.UnitTests/
    RideShare.IntegrationTests/  # Shared PostgreSQL-backed WebApplicationFactory
    RideShare.ArchitectureTests/ # NetArchTest.Rules enforcing dependency direction
```

## Consequences
- **Positive:** Drastically lower ceremony for adding new features, eliminates 6x mapping overhead, removes empty pass-through repos/services, and enforces boundaries mechanically via `NetArchTest.Rules`.
- **Negative:** Requires a dedicated refactoring milestone (#22) after security fixes (#14–#16) and .NET 10 upgrade (#19) are complete.
