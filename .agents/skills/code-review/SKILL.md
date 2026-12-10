---
name: code-review
description: >-
  Independent pre-PR code review against .agents/review/checklist.md using a
  fresh read-only reviewer without author context. Use at the end of ticket
  development before opening or updating a PR.
---

# Independent Pre-PR Code Review (`code-review`)

Run this review after `.\scripts\verify.ps1` passes and before opening the PR.

## Why Independent?
The agent that wrote the code has confirmation bias. Always delegate the review to a **fresh read-only subagent** (e.g. `research` subagent) or a **different model provider** (Claude reviewing Gemini's diff, or Gemini reviewing Claude's diff) that only sees the issue requirements, the diff, and the rules.

## Review Procedure
1. **Collect inputs** (do not pass the author's rationalizations):
   - Issue acceptance criteria (`gh issue view <N>`)
   - Changed files (`git diff --stat develop...HEAD`)
   - Full diff (`git diff develop...HEAD`)
   - Canonical rules (`backend/AGENTS.md`, `web/AGENTS.md`, `.agents/rules/security.md`)
   - Checklist (`.agents/review/checklist.md`)
2. **Run fresh read-only review** with this prompt structure:
   - Role: `Pre-PR Code Reviewer`
   - Task: Review `git diff develop...HEAD` against `.agents/review/checklist.md` and the issue acceptance criteria. Read full surrounding files when needed to verify ownership checks, EF projections, or React state behavior.
   - Rules for the reviewer:
     - Cite the exact checklist ID (`[SEC-02]`, `[BE-02]`, `[FE-03]`, etc.) and `file:line` for every finding.
     - Classify each finding as **Blocker** (must fix before PR), **Major** (should fix before PR), or **Minor** (optional polish).
     - Do **not** report formatting/lint nits already enforced by Prettier/ESLint/.NET analyzers.
     - If no Blocker or Major issues exist, state `APPROVED FOR PR`.
3. **Act on findings (Author):**
   - Fix every **Blocker** and **Major** finding (or document why a finding is a false positive with evidence from the code).
   - Re-run `.\scripts\verify.ps1` after any review fix.
   - Include a one-line summary of the pre-PR review outcome in the PR description.
