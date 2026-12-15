<#
.SYNOPSIS
    Runs all RideShare mechanical verification checks locally (matching GitHub Actions CI).
.EXAMPLE
    .\scripts\verify.ps1
    .\scripts\verify.ps1 -Scope backend
    .\scripts\verify.ps1 -Scope backend -UsePostgres -CheckCoverage
    .\scripts\verify.ps1 -Scope web
    .\scripts\verify.ps1 -FullStackE2E
#>
param(
    [ValidateSet("all", "backend", "web")]
    [string]$Scope = "all",
    [switch]$SkipE2E,
    [switch]$UsePostgres,
    [switch]$CheckCoverage,
    [switch]$FullStackE2E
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
    $pgContainerName = $null
    $prevTestPgConn = $env:TEST_POSTGRES_CONNECTION
    $coverageDir = $null

    if ($UsePostgres) {
        $prevEap = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        docker info --format "{{.ServerVersion}}" *> $null
        $dockerExit = $LASTEXITCODE
        $ErrorActionPreference = $prevEap
        if ($dockerExit -ne 0) {
            throw "Docker daemon is not running or unreachable. Start Docker Desktop to use -UsePostgres."
        }
        $pgContainerName = "rideshare-verify-pg-$(Get-Random)"
        Invoke-Step "Backend: Start ephemeral PostgreSQL 16 container ($pgContainerName)" {
            $prevEap = $ErrorActionPreference
            $ErrorActionPreference = "Continue"
            docker run -d --rm --name $pgContainerName `
                -e POSTGRES_DB=ridesharedb `
                -e POSTGRES_USER=postgres `
                -e POSTGRES_PASSWORD=verify_test_password `
                -p 127.0.0.1:15432:5432 `
                --tmpfs /var/lib/postgresql/data `
                postgres:16-alpine | Out-Null
            $ErrorActionPreference = $prevEap
        }
        $ready = $false
        for ($i = 0; $i -lt 30; $i++) {
            $prevEap = $ErrorActionPreference
            $ErrorActionPreference = "Continue"
            docker exec $pgContainerName pg_isready -U postgres -d ridesharedb *> $null
            $pgReadyExit = $LASTEXITCODE
            $ErrorActionPreference = $prevEap
            if ($pgReadyExit -eq 0) { $ready = $true; break }
            Start-Sleep -Seconds 1
        }
        if (-not $ready) {
            $prevEap = $ErrorActionPreference
            $ErrorActionPreference = "Continue"
            docker rm -f $pgContainerName *> $null
            $ErrorActionPreference = $prevEap
            throw "Ephemeral PostgreSQL container did not become ready in time."
        }
        $env:TEST_POSTGRES_CONNECTION = "Host=127.0.0.1;Port=15432;Database=ridesharedb;Username=postgres;Password=verify_test_password"
    }

    Push-Location (Join-Path $repoRoot "backend")
    try {
        Invoke-Step "Backend: dotnet format --verify-no-changes" {
            dotnet format RideShare.sln --verify-no-changes --exclude src/RideShare.Infrastructure/Persistence/Migrations
        }
        Invoke-Step "Backend: dotnet build (0 warnings)" {
            dotnet build RideShare.sln --configuration Release
        }
        if ($CheckCoverage) {
            $coverageDir = Join-Path ([System.IO.Path]::GetTempPath()) "rideshare-coverage-$(Get-Random)"
            Invoke-Step "Backend: dotnet test with Coverlet coverage$(if ($UsePostgres) { ' (PostgreSQL 16)' } else { '' })" {
                dotnet test RideShare.sln --configuration Release --no-build --verbosity minimal --collect:"XPlat Code Coverage" --results-directory $coverageDir
            }
            Invoke-Step "Backend: Coverage ratchet check" {
                & (Join-Path $PSScriptRoot "check-coverage.ps1") -ResultsDir $coverageDir
            }
        } else {
            Invoke-Step "Backend: dotnet test$(if ($UsePostgres) { ' (PostgreSQL 16)' } else { '' })" {
                dotnet test RideShare.sln --configuration Release --no-build --verbosity minimal
            }
        }
    } finally {
        Pop-Location
        if ($coverageDir -and (Test-Path $coverageDir)) {
            Remove-Item $coverageDir -Recurse -Force -ErrorAction SilentlyContinue
        }
        if ($pgContainerName) {
            Write-Host "`n==> Backend: Stopping ephemeral PostgreSQL container ($pgContainerName)" -ForegroundColor Cyan
            docker rm -f $pgContainerName *> $null
            if ($null -eq $prevTestPgConn) {
                Remove-Item Env:TEST_POSTGRES_CONNECTION -ErrorAction SilentlyContinue
            } else {
                $env:TEST_POSTGRES_CONNECTION = $prevTestPgConn
            }
        }
    }

    Push-Location $repoRoot
    try {
        Invoke-Step "Contracts: OpenAPI contract invariants check" {
            node ./scripts/check-openapi-contract.mjs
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

if ($FullStackE2E) {
    Invoke-Step "Full-Stack E2E (Docker PostgreSQL 16 + Mailpit + API + Web + Playwright)" {
        & (Join-Path $PSScriptRoot "test-e2e-fullstack.ps1")
    }
}

Write-Host "`nAll mechanical checks passed ($Scope)!" -ForegroundColor Green
