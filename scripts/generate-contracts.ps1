<#
.SYNOPSIS
    Exports contracts/openapi.json from backend/API and regenerates web/src/api/generated.ts.
.EXAMPLE
    .\scripts\generate-contracts.ps1
    .\scripts\generate-contracts.ps1 -NoBuild
#>
param(
    [switch]$NoBuild
)

$ErrorActionPreference = "Stop"
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")

# Prefer local user-scoped .NET SDK if installed
$userDotnet = Join-Path $env:USERPROFILE ".dotnet"
if (Test-Path (Join-Path $userDotnet "dotnet.exe")) {
    $env:DOTNET_ROOT = $userDotnet
    $env:PATH = "$userDotnet;$env:PATH"
}

# Prefer Node 22+ from nvm-windows if installed
if ($env:NVM_HOME -and (Test-Path $env:NVM_HOME)) {
    $node22Dir = Get-ChildItem -Path $env:NVM_HOME -Directory -Filter "v22.*" -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending |
        Select-Object -First 1
    if ($node22Dir -and (Test-Path (Join-Path $node22Dir.FullName "node.exe"))) {
        $env:PATH = "$($node22Dir.FullName);$env:PATH"
    }
}

$apiProject = Join-Path $repoRoot "backend\src\RideShare.API\RideShare.API.csproj"
$openApiPath = Join-Path $repoRoot "contracts\openapi.json"

if (-not $NoBuild) {
    Write-Host "==> Building backend API (Release)" -ForegroundColor Cyan
    dotnet build $apiProject --configuration Release
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed" }
}

Write-Host "==> Exporting OpenAPI spec to contracts/openapi.json" -ForegroundColor Cyan
$prevJwtKey = $env:JWT__Key
if (-not $env:JWT__Key) {
    $env:JWT__Key = "00000000000000000000000000000000"
}
try {
    dotnet run --project $apiProject --configuration Release --no-build --no-launch-profile -- --export-openapi $openApiPath
    if ($LASTEXITCODE -ne 0) { throw "OpenAPI export failed" }
} finally {
    if ($null -eq $prevJwtKey) {
        Remove-Item Env:\JWT__Key -ErrorAction SilentlyContinue
    } else {
        $env:JWT__Key = $prevJwtKey
    }
}

Write-Host "==> Generating TypeScript API types (web/src/api/generated.ts)" -ForegroundColor Cyan
Push-Location (Join-Path $repoRoot "web")
try {
    npm run generate:api
    if ($LASTEXITCODE -ne 0) { throw "openapi-typescript generation failed" }
} finally {
    Pop-Location
}

Write-Host "`nContracts regenerated successfully!" -ForegroundColor Green
