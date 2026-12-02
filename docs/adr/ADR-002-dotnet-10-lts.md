# ADR-002: Upgrade Backend Runtime to .NET 10 LTS

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related Issues:** #19

## Context
The existing backend targets `net6.0`, which reached End-of-Life (EOL) in November 2024. Several NuGet dependencies are also EOL, deprecated, or have known security advisories (including legacy `Microsoft.AspNetCore.Identity` 2.2.0, `Microsoft.AspNetCore.Mvc.Versioning` 5.0.0, `Npgsql` 6.0.3, and `System.IdentityModel.Tokens.Jwt` 6.17.0).

## Decision
Upgrade the backend solution directly to **.NET 10 LTS** (`net10.0`) with a pinned `global.json`, and modernize all NuGet dependencies:
- EF Core 10 + Npgsql 10
- Remove legacy `Microsoft.AspNetCore.Identity` 2.2.0
- Migrate `Microsoft.AspNetCore.Mvc.Versioning` -> `Asp.Versioning.Mvc` / `Asp.Versioning.Mvc.ApiExplorer`
- Upgrade JWT/OpenAPI/xUnit packages and update `Dockerfile` to `mcr.microsoft.com/dotnet/aspnet:10.0` / `sdk:10.0`
- Evaluate replacing `AutoMapper` (commercial license in v15+) with explicit mapping or source-generated `Mapperly`.

## Consequences
- **Positive:** Long-term security support, modern ASP.NET Core features (built-in rate limiting, improved `ProblemDetails`, faster EF Core / Kestrel performance), and zero EOL packages.
- **Negative:** Requires one-time migration effort for breaking API changes between .NET 6 and .NET 10 (tracked in #19).
