<#
.SYNOPSIS
    Inspects the RideShare GitHub queue to determine the next action for an autonomous agent.
.DESCRIPTION
    1. Checks for open non-Dependabot PRs (returns WAIT or FIX_PR).
    2. If no PRs are open, selects the highest-priority `status:ready` issue in the lowest open milestone.
#>
param(
    [string]$Repo = "kossar/RideShare",
    [switch]$Json
)

$ErrorActionPreference = "Stop"

# 1. Check open non-Dependabot PRs
$openPrsRaw = gh pr list -R $Repo --state open --json number,title,headRefName,baseRefName,author,mergeable,mergeStateStatus,reviewDecision,statusCheckRollup
$openPrs = @((($openPrsRaw | ConvertFrom-Json) | Where-Object { $_.author.login -ne "app/dependabot" }))

if ($openPrs.Count -gt 0) {
    $evaluated = foreach ($pr in $openPrs) {
        $failed = @($pr.statusCheckRollup | Where-Object { $_.conclusion -eq "FAILURE" -or $_.conclusion -eq "ERROR" })
        $hasConflict = ($pr.mergeable -eq "CONFLICTING" -or $pr.mergeStateStatus -eq "DIRTY")
        $changesRequested = ($pr.reviewDecision -eq "CHANGES_REQUESTED")
        $reasons = @()
        if ($hasConflict) { $reasons += "merge_conflicts" }
        if ($failed.Count -gt 0) { $reasons += "failed_checks" }
        if ($changesRequested) { $reasons += "changes_requested" }

        [ordered]@{
            action = if ($reasons.Count -gt 0) { "FIX_PR" } else { "WAIT_FOR_MERGE" }
            prNumber = $pr.number
            prTitle = $pr.title
            branch = $pr.headRefName
            baseBranch = $pr.baseRefName
            mergeable = $pr.mergeable
            mergeStateStatus = $pr.mergeStateStatus
            reviewDecision = $pr.reviewDecision
            failedChecks = $failed.Count
            reasons = $reasons
        }
    }

    # Prioritize any PR that requires fixes over PRs simply awaiting merge
    $selected = @($evaluated | Where-Object { $_.action -eq "FIX_PR" }) | Select-Object -First 1
    if (-not $selected) {
        $selected = $evaluated | Select-Object -First 1
    }

    if ($Json) { $selected | ConvertTo-Json -Depth 4; exit 0 }
    Write-Host "ACTION: $($selected.action)" -ForegroundColor Yellow
    Write-Host "  PR #$($selected.prNumber): $($selected.prTitle) ($($selected.branch) -> $($selected.baseBranch))"
    if ($selected.reasons.Count -gt 0) {
        Write-Host "  Reasons: $($selected.reasons -join ', ')" -ForegroundColor Red
    }
    exit 0
}

# 2. Find next status:ready issue ordered by Milestone title (M0 < M1 < M2 < M3), then Priority (P0 < P1 < P2), then issue number
$issuesRaw = gh issue list -R $Repo --state open --label "status:ready" --limit 50 --json number,title,milestone,labels,url
$issues = $issuesRaw | ConvertFrom-Json

if (-not $issues -or $issues.Count -eq 0) {
    $result = [ordered]@{ action = "IDLE"; message = "No status:ready issues found." }
    if ($Json) { $result | ConvertTo-Json; exit 0 }
    Write-Host "ACTION: IDLE (no status:ready issues found)" -ForegroundColor Gray
    exit 0
}

function Get-PriorityRank($labels) {
    $names = @($labels | ForEach-Object { $_.name })
    if ($names -contains "priority:P0-critical") { return 0 }
    if ($names -contains "priority:P1-high") { return 1 }
    if ($names -contains "priority:P2-medium") { return 2 }
    return 9
}

$next = $issues | Sort-Object `
    @{ Expression = { if ($_.milestone) { $_.milestone.title } else { "ZZZ" } } }, `
    @{ Expression = { Get-PriorityRank $_.labels } }, `
    @{ Expression = { $_.number } } | Select-Object -First 1

$result = [ordered]@{
    action = "PICK_ISSUE"
    issueNumber = $next.number
    title = $next.title
    milestone = if ($next.milestone) { $next.milestone.title } else { $null }
    url = $next.url
}

if ($Json) { $result | ConvertTo-Json -Depth 4; exit 0 }
Write-Host "ACTION: PICK_ISSUE" -ForegroundColor Green
Write-Host "  Issue #$($next.number): $($next.title)"
Write-Host "  Milestone: $($result.milestone)"
Write-Host "  URL: $($next.url)"
