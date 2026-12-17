<#
.SYNOPSIS
    Inspects the RideShare GitHub queue to determine the next action for an autonomous agent.
.DESCRIPTION
    1. Checks for open non-Dependabot PRs (returns WAIT_FOR_MERGE or FIX_PR).
    2. If no PRs are open, selects the next `status:ready` issue with critical security/bug fixes
       always prioritized first across all milestones:
         Tier 0: P0-critical + (type:security or type:bug)
         Tier 1: P0-critical (other types)
         Tier 2: P1-high + (type:security or type:bug)
         Tier 3: All other ready issues
       Within each tier, orders by numeric Milestone (M0 < M1 < ... < M11.5 < M12 < unmilestoned),
       then Priority (P0 < P1 < P2 < P3), then Type (security < bug < perf < harness < feature < refactor < docs),
       then lowest issue number.
#>
param(
    [string]$Repo = "kossar/RideShare",
    [switch]$Json
)

$ErrorActionPreference = "Stop"

function ConvertTo-ItemArray($value) {
    if ($null -eq $value) { return @() }
    if ($value -is [System.Array]) { return $value }
    return @($value)
}

# 1. Check open non-Dependabot PRs
$openPrsRaw = gh pr list -R $Repo --state open --json number,title,headRefName,baseRefName,author,mergeable,mergeStateStatus,reviewDecision,statusCheckRollup | Out-String
$openPrs = @(ConvertTo-ItemArray ($openPrsRaw | ConvertFrom-Json) | Where-Object { $_.author.login -ne "app/dependabot" })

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

# 2. Find next status:ready issue (critical security/bug fixes always first, then milestone + priority + type + issue number)
$issuesRaw = gh issue list -R $Repo --state open --label "status:ready" --limit 200 --json number,title,milestone,labels,url | Out-String
$issues = ConvertTo-ItemArray ($issuesRaw | ConvertFrom-Json)

if (-not $issues -or $issues.Count -eq 0) {
    $result = [ordered]@{ action = "IDLE"; message = "No status:ready issues found." }
    if ($Json) { $result | ConvertTo-Json; exit 0 }
    Write-Host "ACTION: IDLE (no status:ready issues found)" -ForegroundColor Gray
    exit 0
}

function Get-LabelNames($labels) {
    return @($labels | ForEach-Object { $_.name })
}

function Get-PriorityRank($labels) {
    $names = Get-LabelNames $labels
    if ($names -contains "priority:P0-critical") { return 0 }
    if ($names -contains "priority:P1-high") { return 1 }
    if ($names -contains "priority:P2-medium") { return 2 }
    if ($names -contains "priority:P3-low") { return 3 }
    return 9
}

function Get-TypeRank($labels) {
    $names = Get-LabelNames $labels
    if ($names -contains "type:security") { return 0 }
    if ($names -contains "type:bug" -or $names -contains "bug") { return 1 }
    if ($names -contains "type:perf") { return 2 }
    if ($names -contains "type:harness") { return 3 }
    if ($names -contains "type:feature" -or $names -contains "enhancement") { return 4 }
    if ($names -contains "type:refactor") { return 5 }
    if ($names -contains "type:docs" -or $names -contains "documentation") { return 6 }
    return 9
}

function Get-UrgencyTier($labels) {
    $priorityRank = Get-PriorityRank $labels
    $typeRank = Get-TypeRank $labels
    $isBugOrSecurity = ($typeRank -le 1)

    if ($priorityRank -eq 0 -and $isBugOrSecurity) { return 0 }
    if ($priorityRank -eq 0) { return 1 }
    if ($priorityRank -eq 1 -and $isBugOrSecurity) { return 2 }
    return 3
}

function Get-MilestoneSortKey($milestone) {
    if (-not $milestone -or -not $milestone.title) {
        return "9999.9999|ZZZ"
    }

    $title = [string]$milestone.title
    if ($title -match '^M(\d+)(?:\.(\d+))?\b') {
        $major = [int]$Matches[1]
        $minor = if ($Matches[2]) { [int]$Matches[2] } else { 0 }
        return ("{0:D4}.{1:D4}|{2}" -f $major, $minor, $title)
    }

    return "9998.0000|$title"
}

$next = $issues | Sort-Object `
    @{ Expression = { Get-UrgencyTier $_.labels } }, `
    @{ Expression = { Get-MilestoneSortKey $_.milestone } }, `
    @{ Expression = { Get-PriorityRank $_.labels } }, `
    @{ Expression = { Get-TypeRank $_.labels } }, `
    @{ Expression = { [int]$_.number } } | Select-Object -First 1

$result = [ordered]@{
    action = "PICK_ISSUE"
    issueNumber = $next.number
    title = $next.title
    milestone = if ($next.milestone) { $next.milestone.title } else { $null }
    urgencyTier = Get-UrgencyTier $next.labels
    url = $next.url
}

if ($Json) { $result | ConvertTo-Json -Depth 4; exit 0 }
Write-Host "ACTION: PICK_ISSUE" -ForegroundColor Green
Write-Host "  Issue #$($next.number): $($next.title)"
Write-Host "  Milestone: $($result.milestone)"
Write-Host "  Urgency Tier: $($result.urgencyTier)"
Write-Host "  URL: $($next.url)"
