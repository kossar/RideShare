# ADR-001: Single Monorepo Structure

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related Issues:** #8

## Context
RideShare originally lived across two separate repositories (`kossar/RideShare` for the .NET API and `kossar/RideShare-FE` for the React frontend), with mobile apps planned as a future milestone. Keeping separate repos made cross-cutting API/UI changes require two coordinated PRs, complicated OpenAPI contract verification, and split GitHub issues/documentation across trackers.

## Decision
Consolidate the entire RideShare platform into a single monorepo (`kossar/RideShare`) with clear top-level boundaries:

```text
/backend     # .NET Web API & domain/data layers
/web         # React + TypeScript web application
/contracts   # Exported OpenAPI specification & generated TypeScript API client
/docs        # Architecture Decision Records (docs/adr/) and technical docs
/mobile      # (Future) Mobile apps with independent App Store / Play Store release pipelines
```

## Consequences
- **Positive:** Atomic full-stack PRs, single source of truth for issues/milestones/ADRs, effortless OpenAPI contract drift checks in CI, and future TypeScript sharing between `/web` and `/mobile`.
- **Negative:** GitHub Actions workflows must use `paths:` filters and scoped `working-directory` settings so changes in one app do not trigger unnecessary builds in others.
- **Mobile Releases:** Future mobile CI/CD pipelines will trigger on `paths: ['mobile/**']` (PRs) and `mobile-v*` tags with isolated GitHub Environments for App Store Connect and Google Play signing secrets.
