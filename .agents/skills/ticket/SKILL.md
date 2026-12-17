---
name: ticket
description: >-
  End-to-end issue-to-PR workflow for kossar/RideShare. Use when the user
  invokes /ticket, asks to pick up the next ticket/issue, or implements a
  specific GitHub issue from start to finish with planning, mechanical
  verification, and an independent pre-PR code review.
---

# RideShare Ticket Workflow (`/ticket`)

Follow this repeatable loop for `/ticket` (auto-picks the next ready issue) or `/ticket <N>` (works on issue `#<N>`). Every rule lives in its canonical file (`AGENTS.md`, `backend/AGENTS.md`, `web/AGENTS.md`, `.agents/rules/security.md`) — read the relevant ones before editing.

## Step 1: Gather & Claim
1. Check open PRs (`.\scripts\next-issue.ps1` or `gh pr list --state open --json number,title,headRefName,baseRefName,mergeable,mergeStateStatus,reviewDecision,statusCheckRollup`, excluding Dependabot). Fix any PR with merge conflicts (`CONFLICTING`/`DIRTY`), failing CI checks, or `CHANGES_REQUESTED` before starting a new issue.
2. Select the target issue:
   - If the user passed an issue number (`#<N>`), read it with `gh issue view <N> --repo kossar/RideShare`.
   - If no issue number was given, run `.\scripts\next-issue.ps1` (or apply the identical rule over `gh issue list --repo kossar/RideShare --state open --label "status:ready" --json number,title,labels,milestone --limit 200`): **critical/high security & bug fixes always come first** across all milestones (`P0-critical` security/bug → `P0-critical` other → `P1-high` security/bug → remaining issues ordered by lowest numeric milestone, priority, type, and lowest issue number), then read it with `gh issue view <N> --repo kossar/RideShare`.
3. Swap label `status:ready` → `status:in-progress` and branch from updated `develop`:
   `git checkout develop && git pull origin develop && git checkout -b issue-<N>-<short-slug>`.

## Step 2: Brief Plan (Autonomous)
- Think through key decisions, affected files, migration impact, and test plan before coding.
- **Blast-radius check (mandatory before coding):** Grep for all sibling call sites affected by the change so partial fixes do not slip through:
  - Backend: check user deletion/lock/block (`AccountPrivacyService`, `UserBlockService`, `AdminService`), GDPR export (`AccountDataExport`), waitlist seat-freeing paths (`OfferWaitlist`), multi-stop leg math across all ad/alert queries, transaction boundaries, and OpenAPI response/param docs.
  - Web: check silent JWT refresh / SignalR reconnect impact, `AbortController`/sequence guards on async fetches, wizard/stop state preservation, and `375px` mobile + keyboard/a11y semantics.
- **Layer placement & domain invariants (backend changes):** Explicitly decide before writing code what belongs in `RideShare.Domain` (entities, value objects, state transitions, invariants keeping invalid states unrepresentable), `RideShare.Application` (cohesive use-case orchestration, `ServiceResult`/`ApiErrorCodes`, validators, SQL projections), and `RideShare.API` (thin controller/hub binding, `[Authorize]`, `ControllerProblemExtensions`) — never dump business logic, Identity/repository access, or `IConfiguration` into controllers/hubs or bloat existing god-services.
- **Do not pause for user plan approval** — proceed directly to Step 3 unless the issue has genuinely ambiguous requirements or a risky breaking/data-loss decision.
- Record the key design decisions in the PR description (Step 6) so they remain permanently linked to the issue and commit after merge. For repo-wide architectural decisions, add an ADR in `docs/adr/`.

## Step 3: Implement & Test
1. Implement strictly within the issue's acceptance criteria.
2. Follow `backend/AGENTS.md`, `web/AGENTS.md`, and `.agents/rules/security.md`.
3. If backend controllers or DTOs changed, regenerate OpenAPI contracts:
   `.\scripts\generate-contracts.ps1` (or `./scripts/generate-contracts.sh`).
4. Add unit/integration/component tests covering happy paths, error paths, and authorization boundaries.

## Step 4: Mechanical Verification (Code Judges)
While iterating on code changes, use scoped verification (`.\scripts\verify.ps1 -Scope backend` or `.\scripts\verify.ps1 -Scope web -SkipE2E`) to save time and tokens, then run the full `.\scripts\verify.ps1` (or `./scripts/verify.sh`) once right before moving to review.
- Every required check — including real-browser Playwright E2E smoke tests (`npm run test:e2e`) for web changes — must pass with exit code `0`. A skipped check is never "passed".
- Fix all build, lint, typecheck, analyzer, contract-drift, unit/integration, and browser E2E failures before moving to review.

## Step 5: Independent Pre-PR Code Review
Activate the `code-review` skill (`.agents/skills/code-review/SKILL.md`):
- Spawn a fresh read-only reviewer (with no author bias) to inspect `git diff develop...HEAD` against `.agents/review/checklist.md`.
- Fix all `Blocker` and `Major` findings, then re-run `.\scripts\verify.ps1`.

## Step 6: Gate 2 — Open PR & Merge into `develop`
1. Commit cleanly (no AI attribution) and push the feature branch.
2. Open a PR targeting `develop` (`--base develop`) with `Closes #<N>` and a concise summary of changes, verification results, and pre-PR review outcome.
3. Verify the PR is `MERGEABLE` (`gh pr view <PR> --json mergeable,mergeStateStatus`). If `develop` moved and caused conflicts, rebase onto `origin/develop`, resolve conflicts, re-run `.\scripts\verify.ps1`, and push with `--force-with-lease`.
4. Do not stop before the PR is cleanly merged into `develop`: once `.\scripts\verify.ps1` passes on the latest commit, independent code review is `APPROVED FOR PR`, and the PR is `MERGEABLE`, run `gh pr merge <PR> --squash --delete-branch`.
5. Close the issue (`gh issue close <N> --comment "Closed: merged into develop via #<PR>."`) and remove `status:in-progress` / `status:in-review` labels.
6. If targeting `master` (milestone promotion), run `gh pr checks <PR> --watch` until all CI jobs are green, swap label to `status:in-review`, and stop for human merge (**never** auto-merge into `master`).

## Splitting Work Across Google (Gemini) & Claude Quotas
Because all rules and checklists live in plain Markdown inside the repo (`AGENTS.md`, `CLAUDE.md`, `.agents/`), both providers produce identical quality:
- **Pattern 1 (Cross-Vendor Review — Best Quality):** Implement Steps 1–4 on one model family (e.g. Gemini Pro), then run Step 5 (`code-review`) on the other model family (e.g. Claude Sonnet/Opus) — or vice versa. This uses both usage limits *and* removes single-model blind spots.
- **Pattern 2 (Alternate per Issue):** Implement one issue on Gemini, the next on Claude, keeping quality consistent through `verify.ps1` and `.agents/review/checklist.md`.
- **Pattern 3 (Parallel `/swarm`):** When running `/swarm` on independent issues or a build + review pair, pin workers to different models via the swarm model setting.
