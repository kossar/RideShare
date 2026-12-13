<#
.SYNOPSIS
    Spins up an ephemeral PostgreSQL 16 + Mailpit + RideShare.API + Web (Nginx) stack
    via Docker Compose, runs full-stack Playwright E2E tests against it, and tears down cleanly.
.EXAMPLE
    .\scripts\test-e2e-fullstack.ps1
    .\scripts\test-e2e-fullstack.ps1 -NoBuild
    .\scripts\test-e2e-fullstack.ps1 -KeepStack
#>
param(
    [switch]$NoBuild,
    [switch]$KeepStack,
    [int]$WebPort = 18080,
    [int]$MailpitPort = 18025
)

$ErrorActionPreference = "Stop"
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$composeFile = Join-Path $repoRoot "docker-compose.e2e.yml"
$projectName = "rideshare-e2e"

# Prefer Node 22+ from nvm-windows if installed
if ($env:NVM_HOME -and (Test-Path $env:NVM_HOME)) {
    $node22Dir = Get-ChildItem -Path $env:NVM_HOME -Directory -Filter "v22.*" -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending |
        Select-Object -First 1
    if ($node22Dir -and (Test-Path (Join-Path $node22Dir.FullName "node.exe"))) {
        $env:PATH = "$($node22Dir.FullName);$env:PATH"
    }
}

function Invoke-Docker {
    param([string[]]$DockerArgs, [switch]$Quiet)
    $prev = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        if ($Quiet) {
            & docker @DockerArgs *> $null
        } else {
            & docker @DockerArgs | Out-Host
        }
        return $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prev
    }
}

# Verify Docker daemon is reachable
if ((Invoke-Docker @("info", "--format", "{{.ServerVersion}}") -Quiet) -ne 0) {
    throw "Docker daemon is not running or unreachable. Start/update Docker Desktop and retry."
}

$env:E2E_WEB_PORT = "$WebPort"
$env:E2E_MAILPIT_PORT = "$MailpitPort"
$env:E2E_BASE_URL = "http://127.0.0.1:$WebPort"
$env:E2E_MAILPIT_URL = "http://127.0.0.1:$MailpitPort"

try {
    Write-Host "`n==> Starting ephemeral full-stack E2E environment (Postgres 16 + Mailpit + API + Web)" -ForegroundColor Cyan
    $upArgs = @("compose", "-p", $projectName, "-f", $composeFile, "up", "-d")
    if (-not $NoBuild) {
        $upArgs += "--build"
    }

    if ((Invoke-Docker $upArgs) -ne 0) {
        Write-Host "`n==> Compose startup failed; dumping container logs:" -ForegroundColor Yellow
        [void](Invoke-Docker @("compose", "-p", $projectName, "-f", $composeFile, "logs", "--tail=100"))
        throw "Failed to start full-stack E2E containers."
    }

    Write-Host "`n==> Waiting for Web, API (/health), and Mailpit to become ready..." -ForegroundColor Cyan
    $ready = $false
    for ($i = 0; $i -lt 90; $i++) {
        try {
            $health = Invoke-WebRequest -Uri "$($env:E2E_BASE_URL)/health" -UseBasicParsing -TimeoutSec 3
            $mailpit = Invoke-WebRequest -Uri "$($env:E2E_MAILPIT_URL)/api/v1/info" -UseBasicParsing -TimeoutSec 3
            if ($health.StatusCode -eq 200 -and $mailpit.StatusCode -eq 200) {
                $ready = $true
                break
            }
        } catch {
            # Still starting up
        }
        Start-Sleep -Seconds 2
    }
    if (-not $ready) {
        Write-Host "`n==> Stack did not become healthy in time; dumping container logs:" -ForegroundColor Yellow
        [void](Invoke-Docker @("compose", "-p", $projectName, "-f", $composeFile, "logs", "--tail=100"))
        throw "Full-stack E2E environment did not become healthy within 180s."
    }

    Write-Host "`n==> Running full-stack Playwright E2E tests against $($env:E2E_BASE_URL)" -ForegroundColor Cyan
    Push-Location (Join-Path $repoRoot "web")
    try {
        npm run test:e2e:fullstack
        $pwExit = $LASTEXITCODE
        if ($pwExit -ne 0) {
            Write-Host "`n==> Full-stack E2E failed; dumping API logs:" -ForegroundColor Yellow
            [void](Invoke-Docker @("compose", "-p", $projectName, "-f", $composeFile, "logs", "--tail=100", "api"))
            throw "Full-stack Playwright E2E tests failed with exit code $pwExit."
        }
    } finally {
        Pop-Location
    }

    Write-Host "`nFull-stack PostgreSQL E2E suite passed!" -ForegroundColor Green
} finally {
    if (-not $KeepStack) {
        Write-Host "`n==> Tearing down ephemeral E2E stack" -ForegroundColor Cyan
        [void](Invoke-Docker @("compose", "-p", $projectName, "-f", $composeFile, "down", "-v", "--remove-orphans"))
    } else {
        Write-Host "`n==> Keeping E2E stack running (-KeepStack). Tear down with: docker compose -p $projectName -f docker-compose.e2e.yml down -v" -ForegroundColor Yellow
    }
}
