# Contributing to RideShare

## Workflow & Ticket Lifecycle
All work is tracked in GitHub Issues and organized into Milestones (`M0`–`M3`).

### Status Labels
- `status:ready` — Eligible to pick up (dependencies satisfied)
- `status:in-progress` — Actively being worked on in a feature branch
- `status:in-review` — Pull Request is open with CI passing, awaiting review/merge
- `status:blocked` — Waiting on a prerequisite issue or decision

### Branch & PR Rules
1. **One issue = one branch = one PR.**
2. Branch from latest `master`: `issue-<N>-<short-slug>` (e.g., `issue-10-backend-harness`).
3. Include `Closes #<N>` in the PR description.
4. Never push directly to `master`.
5. Use **Squash and merge** for normal feature/bugfix PRs so `master` stays linear and easy to revert.

## Mechanical Verification Before Opening a PR
Every PR must pass all mechanical checks locally and in CI:
- **Backend (`/backend`):** `dotnet format --verify-no-changes`, `dotnet build` (0 warnings), `dotnet test`
- **Web (`/web`):** lint, format check, `tsc --noEmit`, unit tests, production build
- **Security:** zero hardcoded secrets, zero `console.log` credential/token leaks

Run the unified local verification script (matches GitHub Actions CI):
- **Windows (PowerShell):** `.\scripts\verify.ps1` (or `-Scope backend` / `-Scope web`)
- **Linux / macOS:** `./scripts/verify.sh` (or `backend` / `web`)

## Architecture Decisions
Significant structural changes should be documented in [`docs/adr/`](docs/adr/README.md).
