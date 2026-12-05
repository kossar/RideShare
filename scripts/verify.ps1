<#
.SYNOPSIS
    Runs all RideShare mechanical verification checks locally (matching GitHub Actions CI).
.EXAMPLE
    .\scripts\verify.ps1
    .\scripts\verify.ps1 -Scope backend
    .\scripts\verify.ps1 -Scope web
#>
param(
    [ValidateSet("all", "backend", "web")]
    [string]$Scope = "all",
    [switch]$SkipE2E
)

$ErrorActionPreference = "Stop"
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")

# Prefer local user-scoped .NET SDK if installed (e.g. .NET 6/10 via dotnet-install.ps1)
$userDotnet = Join-Path $env:USERPROFILE ".dotnet"
if (Test-Path (Join-Path $userDotnet "dotnet.exe")) {
    $env:DOTNET_ROOT = $userDotnet
    $env:PATH = "$userDotnet;$env:PATH"
}

# Prefer Node 22+ from nvm-windows if installed and active node is older
if ($env:NVM_HOME -and (Test-Path $env:NVM_HOME)) {
    $node22Dir = Get-ChildItem -Path $env:NVM_HOME -Directory -Filter "v22.*" -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending |
        Select-Object -First 1
    if ($node22Dir -and (Test-Path (Join-Path $node22Dir.FullName "node.exe"))) {
        $env:PATH = "$($node22Dir.FullName);$env:PATH"
    }
}

function Invoke-Step {
    param([string]$Title, [scriptblock]$Action)
    Write-Host "`n==> $Title" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -ne 0) {
        throw "Step failed with exit code ${LASTEXITCODE}: $Title"
    }
}

if ($Scope -in @("all", "backend")) {
    Push-Location (Join-Path $repoRoot "backend")
    try {
        Invoke-Step "Backend: dotnet format --verify-no-changes" {
            dotnet format RideShare.sln --verify-no-changes --exclude src/RideShare.Infrastructure/Persistence/Migrations
        }
        Invoke-Step "Backend: dotnet build (0 warnings)" {
            dotnet build RideShare.sln --configuration Release
        }
        Invoke-Step "Backend: dotnet test" {
            dotnet test RideShare.sln --configuration Release --no-build --verbosity minimal
        }
    } finally {
        Pop-Location
    }
}

if ($Scope -in @("all", "web")) {
    Push-Location (Join-Path $repoRoot "web")
    try {
        Invoke-Step "Web: Prettier format:check" { npm run format:check }
        Invoke-Step "Web: ESLint" { npm run lint }
        Invoke-Step "Web: TypeScript typecheck" { npm run typecheck }
        Invoke-Step "Web: Unit tests" { npm run test:ci }
        Invoke-Step "Web: Production build" { npm run build }
        if (-not $SkipE2E) {
            Invoke-Step "Web: Browser E2E smoke tests (Playwright)" { npm run test:e2e }
        }
    } finally {
        Pop-Location
    }
}

Write-Host "`nAll mechanical checks passed ($Scope)!" -ForegroundColor Green
