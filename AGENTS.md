# RideShare Agent Playbook (`AGENTS.md`)

Every automated coding agent working on `kossar/RideShare` MUST follow these mechanical rules without exception.

## 1. Repository Layout
- `/backend` — .NET Web API & tests (`RideShare.sln`)
- `/web` — React + TypeScript web frontend
- `/contracts` — OpenAPI specs & generated TypeScript clients
- `/docs/adr` — Architecture Decision Records (read before making structural changes)
- `/scripts` — Local mechanical verification (`verify.ps1`, `verify.sh`) and queue helpers (`next-issue.ps1`)

## 2. Ticket State Machine (`status:*` Labels)
| Label | Meaning |
| --- | --- |
| `status:ready` | Eligible for an agent to pick up (all prerequisites merged) |
| `status:in-progress` | Actively being implemented on a feature branch |
| `status:in-review` | PR is open with CI passing, awaiting human merge |
| `status:blocked` | Waiting on another issue or human decision — **do not pick up** |

## 3. Autonomous Issue-to-PR Loop
When triggered (manually or on a recurring schedule):
1. **Check open PRs first** (`gh pr list --state open` excluding `app/dependabot`):
   - If an open PR has **failing CI checks** or **unaddressed review comments**, fix them on that PR branch, re-run `scripts/verify.ps1`, and push.
   - If an open PR is **green and awaiting human review/merge**, stop and do nothing (do not start a second overlapping PR unless explicitly asked to work in parallel).
2. **Pick the next ready issue** using `.\scripts\next-issue.ps1` (selects the highest-priority `status:ready` issue in the lowest open milestone: `P0-critical` > `P1-high` > `P2-medium`).
3. **Claim & branch**:
   - Swap label: `status:ready` → `status:in-progress`.
   - Sync `master` (`git checkout master && git pull origin master`) and create branch `issue-<N>-<short-slug>`.
4. **Implement strictly within ticket scope**:
   - Satisfy every acceptance criterion in the issue body.
   - Add unit/integration regression tests for every bug fix or security change.
   - Never commit secrets, passwords, API keys, or debug `console.log` statements.
5. **Run mechanical verification locally BEFORE pushing**:
   - Windows: `.\scripts\verify.ps1` (or `-Scope backend` / `-Scope web`)
   - Linux/macOS: `./scripts/verify.sh`
   - Do **not** open a PR if any local check fails.
6. **Open PR & verify CI**:
   - Push branch and open a PR targeting `master` with `Closes #<N>` in the body.
   - Watch GitHub Actions checks (`gh pr checks <PR> --watch`) and fix any CI failure immediately.
   - Once all CI checks are green, swap label: `status:in-progress` → `status:in-review`.
7. **Never push directly to `master`** and **never self-merge** unless the human explicitly authorized auto-merge.

## 4. Merge Strategy
- Use **Squash and merge** for all normal PRs (`1 issue = 1 clean commit on master`).
- After merge, GitHub Actions (`issue-queue.yml`) cleans up `status:in-review` on the closed issue and logs the next ready issue in the queue.
