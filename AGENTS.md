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

## 3. Autonomous Issue-to-PR Loop
When triggered (manually or on a recurring schedule):
1. **Check open PRs first** (`gh pr list --state open` excluding `app/dependabot`):
   - If an open PR has **failing CI checks** or **unaddressed review comments**, fix them on that PR branch, re-run `scripts/verify.ps1`, and push.
   - If an open PR is **green and awaiting human review/merge**, stop and do nothing (do not start a second overlapping PR unless explicitly asked to work in parallel).
2. **Pick the next ready issue** using `.\scripts\next-issue.ps1` (selects the highest-priority `status:ready` issue in the lowest open milestone: `P0-critical` > `P1-high` > `P2-medium`).
3. **Claim & branch**:
   - Swap label: `status:ready` → `status:in-progress`.
   - Sync `develop` (`git checkout develop && git pull origin develop`) and create branch `issue-<N>-<short-slug>`.
4. **Implement strictly within ticket scope**:
   - Satisfy every acceptance criterion in the issue body.
   - Add unit/integration regression tests for every bug fix or security change.
   - Never commit secrets, passwords, API keys, or debug `console.log` statements.
5. **Run mechanical verification locally BEFORE pushing**:
   - Windows: `.\scripts\verify.ps1` (or `-Scope backend` / `-Scope web`)
   - Linux/macOS: `./scripts/verify.sh`
   - Do **not** open a PR if any local check fails. Code exit codes judge pass/fail — a skipped check is never "passed".
6. **Run independent pre-PR code review**:
   - Follow `.agents/skills/code-review/SKILL.md` against `.agents/review/checklist.md` using a fresh read-only reviewer (subagent or alternate model).
   - Fix all `Blocker` and `Major` findings and re-run `scripts/verify.ps1` before pushing.
7. **Open PR & verify**:
   - Push branch and open a PR targeting `develop` with `Closes #<N>` in the body.
   - Note: GitHub Actions CI is intentionally scoped to PRs targeting `master` (milestone promotions) to conserve Actions minutes; normal ticket PRs into `develop` rely on local `.\scripts\verify.ps1` + independent code review. If the PR targets `master`, watch GitHub Actions checks (`gh pr checks <PR> --watch`) and fix any CI failure immediately.
   - Once ready, swap label: `status:in-progress` → `status:in-review`.
8. **Never push directly to `master` or `develop`** and **never self-merge** unless the human explicitly authorized auto-merge.
   - Never include AI attribution in commit messages or PR descriptions.

## 4. Merge & Milestone Promotion Strategy
- **Day-to-day tickets (`issue-*` → `develop`)**: Use **Squash and merge** (`1 issue = 1 clean commit on develop`). Because GitHub only auto-closes `Closes #<N>` on merge into the default branch (`master`), close the issue or wait for the milestone merge into `master` as preferred.
- **Milestone promotion (`develop` → `master`)**: When a milestone is complete, open a PR from `develop` → `master` (regular merge commit, not squash, so `develop` stays in sync with `master`). This triggers the full GitHub Actions CI suite once for the milestone.
- **Docker image releases (`ghcr.io`)**: Push a semver tag (`v*.*.*`) on `master` or trigger `release.yml` manually via `workflow_dispatch`.
- After a merge to `master`, GitHub Actions (`issue-queue.yml`) cleans up `status:in-review` on closed issues and logs the next ready issue in the queue.
