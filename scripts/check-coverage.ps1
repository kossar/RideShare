<#
.SYNOPSIS
    Parses and merges Coverlet Cobertura XML files (excluding EF Core Migrations and obj/ generated code)
    and enforces minimum line and branch coverage thresholds (coverage ratchet).
.EXAMPLE
    .\scripts\check-coverage.ps1 -ResultsDir backend\TestResults
    .\scripts\check-coverage.ps1 -ResultsDir backend\TestResults -MinLineCoverage 85 -MinBranchCoverage 70
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$ResultsDir,
    [double]$MinLineCoverage = 85.0,
    [double]$MinBranchCoverage = 70.0
)

$ErrorActionPreference = "Stop"

$coverageFiles = Get-ChildItem -Path $ResultsDir -Recurse -Filter "coverage.cobertura.xml" -ErrorAction SilentlyContinue
if (-not $coverageFiles -or $coverageFiles.Count -eq 0) {
    throw "No coverage.cobertura.xml files found under '$ResultsDir'."
}

$lineHits = @{}
$branchStats = @{}

foreach ($file in $coverageFiles) {
    [xml]$xml = Get-Content -Raw $file.FullName
    foreach ($pkg in $xml.coverage.packages.package) {
        $pkgName = $pkg.name
        foreach ($cls in $pkg.classes.class) {
            $fname = $cls.filename
            if ($fname -match "Migrations|AppDbContextModelSnapshot|\\obj\\|/obj/") {
                continue
            }
            foreach ($line in $cls.lines.line) {
                $key = "$pkgName|$fname|$($line.number)"
                $hits = [int]$line.hits
                if (-not $lineHits.ContainsKey($key) -or $hits -gt $lineHits[$key]) {
                    $lineHits[$key] = $hits
                }
                if ($line.branch -eq "True" -and $line.'condition-coverage' -match "\((\d+)/(\d+)\)") {
                    $cov = [int]$Matches[1]
                    $tot = [int]$Matches[2]
                    if ($branchStats.ContainsKey($key)) {
                        $prev = $branchStats[$key]
                        $branchStats[$key] = @([Math]::Max($prev[0], $cov), [Math]::Max($prev[1], $tot))
                    } else {
                        $branchStats[$key] = @($cov, $tot)
                    }
                }
            }
        }
    }
}

$pkgLines = @{}
$pkgBranches = @{}

foreach ($entry in $lineHits.GetEnumerator()) {
    $pkg = ($entry.Key -split "\|")[0]
    if (-not $pkgLines.ContainsKey($pkg)) { $pkgLines[$pkg] = @(0, 0) }
    $pkgLines[$pkg][1]++
    if ($entry.Value -gt 0) { $pkgLines[$pkg][0]++ }
}

foreach ($entry in $branchStats.GetEnumerator()) {
    $pkg = ($entry.Key -split "\|")[0]
    if (-not $pkgBranches.ContainsKey($pkg)) { $pkgBranches[$pkg] = @(0, 0) }
    $pkgBranches[$pkg][0] += $entry.Value[0]
    $pkgBranches[$pkg][1] += $entry.Value[1]
}

Write-Host "`n=== Backend Code Coverage (excl. Migrations & obj/) ===" -ForegroundColor Cyan
$totLC = 0; $totLT = 0; $totBC = 0; $totBT = 0
foreach ($pkg in ($pkgLines.Keys | Sort-Object)) {
    $lc = $pkgLines[$pkg][0]; $lt = $pkgLines[$pkg][1]
    $bc = if ($pkgBranches.ContainsKey($pkg)) { $pkgBranches[$pkg][0] } else { 0 }
    $bt = if ($pkgBranches.ContainsKey($pkg)) { $pkgBranches[$pkg][1] } else { 0 }
    $totLC += $lc; $totLT += $lt; $totBC += $bc; $totBT += $bt
    $lp = if ($lt -gt 0) { [Math]::Round($lc / $lt * 100, 1) } else { 0 }
    $bp = if ($bt -gt 0) { [Math]::Round($bc / $bt * 100, 1) } else { 0 }
    Write-Host ("  {0,-26} Lines: {1,5}/{2,5} ({3,5:N1}%) | Branches: {4,4}/{5,4} ({6,5:N1}%)" -f $pkg, $lc, $lt, $lp, $bc, $bt, $bp)
}

$totalLinePct = if ($totLT -gt 0) { [Math]::Round($totLC / $totLT * 100, 1) } else { 0 }
$totalBranchPct = if ($totBT -gt 0) { [Math]::Round($totBC / $totBT * 100, 1) } else { 0 }
Write-Host ("  {0,-26} Lines: {1,5}/{2,5} ({3,5:N1}%) | Branches: {4,4}/{5,4} ({6,5:N1}%)" -f "TOTAL", $totLC, $totLT, $totalLinePct, $totBC, $totBT, $totalBranchPct) -ForegroundColor White

$failed = $false
if ($totalLinePct -lt $MinLineCoverage) {
    Write-Host "Coverage ratchet FAILED: Line coverage $totalLinePct% < minimum $MinLineCoverage%." -ForegroundColor Red
    $failed = $true
}
if ($totalBranchPct -lt $MinBranchCoverage) {
    Write-Host "Coverage ratchet FAILED: Branch coverage $totalBranchPct% < minimum $MinBranchCoverage%." -ForegroundColor Red
    $failed = $true
}
if ($failed) {
    exit 1
}

Write-Host "Coverage ratchet passed (>= $MinLineCoverage% lines, >= $MinBranchCoverage% branches)." -ForegroundColor Green
