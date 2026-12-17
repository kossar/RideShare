# RideShare Agent Playbook (`AGENTS.md`)

Every automated coding agent working on `kossar/RideShare` MUST follow these mechanical rules without exception.

## 1. Repository Layout & Scoped Rules
- `/backend` — .NET 10 Web API & tests (`RideShare.sln`) → read `backend/AGENTS.md`
- `/web` — React + TypeScript + Vite frontend → read `web/AGENTS.md`
- `/contracts` — OpenAPI spec (`openapi.json`) used to generate `web/src/api/generated.ts`
- `/docs/adr` — Architecture Decision Records (read before making structural changes)
- `/scripts` — Local mechanical verification (`verify.ps1`, `verify.sh`), contract generation (`generate-contracts.ps1`, `generate-contracts.sh`), and queue helpers (`next-issue.ps1`)
- `/.agents` — Security rules (`.agents/rules/security.md`), review checklist (`.agents/review/checklist.md`), and workflow skills (`.agents/skills/`)

Every rule lives in **one** file. Do not copy rules into prompts or duplicate them across docs.

## 2. Ticket State Machine (`status:*` Labels)
| Label | Meaning |
| --- | --- |
| `status:ready` | Eligible for an agent to pick up (all prerequisites merged) |
| `status:in-progress` | Actively being implemented on a feature branch |
| `status:in-review` | PR is open with local verification passing (and CI passing if targeting `master`), awaiting human merge |
| `status:blocked` | Waiting on another issue or human decision — **do not pick up** |
| `status:needs-review` | Proposed feature, ADR, or UX improvement awaiting human approval before moving to `status:ready` |

### Issue Creation & Swarm Milestone Policy
Every agent, **audit swarm**, or **feature swarm** creating GitHub issues MUST:
1. **Always assign a milestone** — never leave newly filed issues unmilestoned:
   - **Audit / hardening swarms** (`type:security`, `type:bug`, `type:perf`, `type:harness`): assign to the current active audit/hardening milestone (e.g., `M11.5: Pre-Mobile Audit, Security & Bug Fixes`), or create a new `M<N>.5` hardening milestone if none is open.
   - **Feature / UX swarms** (`type:feature`): assign to the matching open roadmap milestone (e.g., `M11.6`, `M12`, `M13`, `M14`), or create a new milestone if the batch starts a distinct initiative.
2. **Always apply `type:*`, `priority:*`, `area:*`, and `status:*` labels** (`status:ready` for verified bugs/security/perf fixes; `status:needs-review` for unapproved feature proposals or ADRs).

## 3. Autonomous Issue-to-PR Loop
When triggered (manually or on a recurring schedule):
1. **Check open PRs first** (`gh pr list --state open --json number,title,headRefName,baseRefName,author,mergeable,mergeStateStatus,reviewDecision,statusCheckRollup` excluding `app/dependabot`, or run `.\scripts\next-issue.ps1`):
   - If an open PR has **merge conflicts (`CONFLICTING`/`DIRTY`)**, **failing CI checks**, or **unaddressed review comments (`CHANGES_REQUESTED`)**, fix them on that PR branch (rebase onto `origin/<base>` if needed), re-run `scripts/verify.ps1`, and push.
   - If an open PR targeting `master` is **green and awaiting human review/merge**, stop and do nothing (do not start a second overlapping PR unless explicitly asked to work in parallel).
2. **Pick the next ready issue** using `.\scripts\next-issue.ps1` (always prioritizes critical/high security & bug fixes first across all milestones: `P0 security/bug` → `P0 other` → `P1 security/bug` → lowest numeric milestone → priority → type → lowest issue number).
3. **Claim & branch**:
   - Swap label: `status:ready` → `status:in-progress`.
   - Sync `develop` (`git checkout develop && git pull origin develop`) and create branch `issue-<N>-<short-slug>`.
4. **Implement strictly within ticket scope**:
   - Satisfy every acceptance criterion in the issue body.
   - Add unit/integration regression tests for every bug fix or security change.
   - Never commit secrets, passwords, API keys, or debug `console.log` statements.
5. **Run mechanical verification locally BEFORE pushing**:
   - While iterating, use scoped checks (`.\scripts\verify.ps1 -Scope backend` or `.\scripts\verify.ps1 -Scope web -SkipE2E`) to avoid redundant full-suite runs; run the full required suite once right before code review/PR.
   - Windows: `.\scripts\verify.ps1` (or `-Scope backend` / `-Scope web`)
   - Linux/macOS: `./scripts/verify.sh`
   - Do **not** open a PR if any local check fails. Code exit codes judge pass/fail — a skipped check is never "passed".
6. **Run independent pre-PR code review**:
   - Follow `.agents/skills/code-review/SKILL.md` against `.agents/review/checklist.md` using a fresh read-only reviewer (subagent or alternate model).
   - Fix all `Blocker` and `Major` findings and re-run `scripts/verify.ps1` before pushing.
7. **Open PR, verify mergeability, & merge into `develop`**:
   - **Every PR must be linked to a GitHub issue** (`Closes #<N>` in the PR body) — never open an unlinked PR. If no issue exists yet, create and milestone it first.
   - Push branch and open a PR targeting `develop` with `Closes #<N>` in the body.
   - Note: GitHub Actions CI is intentionally scoped to PRs targeting `master` (milestone promotions) to conserve Actions minutes; normal ticket PRs into `develop` rely on local `.\scripts\verify.ps1` + independent code review.
   - **Do not stop before a `develop` ticket PR is cleanly merged**:
     1. Check `gh pr view <PR> --json mergeable,mergeStateStatus`. If `develop` advanced and caused conflicts (`CONFLICTING`/`DIRTY`), rebase onto `origin/develop`, resolve conflicts, re-run `.\scripts\verify.ps1`, and push with `--force-with-lease`.
     2. Once `.\scripts\verify.ps1` exits `0` on the pushed commit, independent code review is `APPROVED FOR PR` (0 Blocker / 0 Major), and the PR is `MERGEABLE`, squash-merge it into `develop`: `gh pr merge <PR> --squash --delete-branch`.
     3. Immediately close the issue (`gh issue close <N> --comment "Closed: merged into develop via #<PR>."`) and remove `status:in-progress` / `status:in-review` labels.
   - If the PR targets **`master`** (milestone promotion), watch GitHub Actions checks (`gh pr checks <PR> --watch`), fix any CI failure immediately, swap label to `status:in-review`, and **stop for human review/merge**.
8. **Branch protection & attribution**:
   - **Never commit or push directly to `master`, `main`, or `develop`** (enforced locally by `.husky/pre-commit` and `.husky/pre-push`).
   - **Never auto-merge into `master`** — `master` merges are strictly human-gated.
   - Never include AI attribution in commit messages or PR descriptions.

## 4. Merge & Milestone Promotion Strategy
- **Day-to-day tickets (`issue-*` → `develop`)**: The implementing agent completes **Squash and merge** (`1 issue = 1 clean commit on develop`) after `.\scripts\verify.ps1` + independent code review pass, then closes the issue and strips `status:*` labels.
- **Milestone promotion (`develop` → `master`)**: When a milestone is complete, open a PR from `develop` → `master` (regular merge commit, not squash, so `develop` stays in sync with `master`). This triggers the full GitHub Actions CI suite once for the milestone and awaits human merge.
- **Docker image releases (`ghcr.io`)**: Push a semver tag (`v*.*.*`) on `master` or trigger `release.yml` manually via `workflow_dispatch`.
- After a merge to `master`, GitHub Actions (`issue-queue.yml`) cleans up `status:in-review` on closed issues and logs the next ready issue in the queue.
