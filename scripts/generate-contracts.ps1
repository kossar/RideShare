<#
.SYNOPSIS
    Exports contracts/openapi.json from backend/API, regenerates web/src/api/generated.ts,
    and syncs mobile/src/api/generated.ts when /mobile is scaffolded with a generate:api script.
    See docs/adr/ADR-005-mobile-stack.md for the mobile contract codegen layout.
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

# Sync mobile OpenAPI TypeScript types when /mobile is scaffolded (ADR-005).
$mobileDir = Join-Path $repoRoot "mobile"
$mobilePkgJson = Join-Path $mobileDir "package.json"
if (Test-Path $mobilePkgJson) {
    $mobilePkg = Get-Content -Path $mobilePkgJson -Raw | ConvertFrom-Json
    $hasMobileGenerateApi = $null -ne $mobilePkg.scripts -and $null -ne $mobilePkg.scripts.'generate:api' -and -not [string]::IsNullOrWhiteSpace([string]$mobilePkg.scripts.'generate:api')
    if ($hasMobileGenerateApi) {
        Write-Host "==> Generating mobile TypeScript API types (mobile/src/api/generated.ts)" -ForegroundColor Cyan
        Push-Location $mobileDir
        try {
            npm run generate:api
            if ($LASTEXITCODE -ne 0) { throw "mobile openapi-typescript generation failed" }
        } finally {
            Pop-Location
        }
    } else {
        Write-Host "==> Skipping mobile TypeScript API types (mobile/package.json does not define a 'generate:api' script)" -ForegroundColor DarkGray
    }
} else {
    Write-Host "==> Skipping mobile TypeScript API types (/mobile not yet scaffolded; target: mobile/src/api/generated.ts)" -ForegroundColor DarkGray
}

Write-Host "`nContracts regenerated successfully!" -ForegroundColor Green
