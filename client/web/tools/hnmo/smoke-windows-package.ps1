# Verify startup and packed assets on Windows using a fresh save folder.
param(
    [Parameter(Mandatory = $true)]
    [string]$PackageDir
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$pgVersionFile = Join-Path $PackageDir "save\database\PG_VERSION"
$deadline = (Get-Date).AddSeconds(720)
$ready = $false

while ((Get-Date) -lt $deadline) {
    try {
        $web = Invoke-WebRequest -Uri "http://127.0.0.1:8080/index.html" -UseBasicParsing -TimeoutSec 3
        $admin = Invoke-WebRequest -Uri "http://127.0.0.1:8095/" -UseBasicParsing -TimeoutSec 3
        if ($web.StatusCode -eq 200 -and $admin.StatusCode -eq 200 -and (Test-Path $pgVersionFile)) {
            $ready = $true
            break
        }
    } catch {
        Start-Sleep -Seconds 2
    }
}

if (-not $ready) {
    $logsDir = Join-Path $PackageDir "save\logs"
    if (Test-Path $logsDir) {
        Get-ChildItem -Path $logsDir -Filter "*.log" | ForEach-Object {
            Write-Host "=== $($_.Name) ==="
            Get-Content -Tail 50 $_.FullName
        }
    }
    throw "HNMO did not start within 720s."
}

$pgVersion = (Get-Content -Raw $pgVersionFile).Trim()
if ($pgVersion -ne "16") {
    throw "Expected PostgreSQL 16, got '$pgVersion'."
}

$pgBin = Join-Path $PackageDir "postgres\win-x64\bin"
& (Join-Path $pgBin "pg_ctl.exe") status -D (Join-Path $PackageDir "save\database")
if ($LASTEXITCODE -ne 0) { throw "pg_ctl status failed." }
& (Join-Path $pgBin "pg_dump.exe") --version
if ($LASTEXITCODE -ne 0) { throw "pg_dump --version failed." }

# Verify World74/World75 login/character stage assets and seasons.json
$seasons = Invoke-RestMethod -Uri "http://127.0.0.1:8080/data/seasons.json" -TimeoutSec 5
if (-not $seasons.s6) { throw "/data/seasons.json missing s6=true." }

foreach ($asset in @(
    "http://127.0.0.1:8080/data/World74/EncTerrain74.map",
    "http://127.0.0.1:8080/data/World75/EncTerrain75.map"
)) {
    $resp = Invoke-WebRequest -Uri $asset -UseBasicParsing -TimeoutSec 5
    if ($resp.StatusCode -ne 200) { throw "Missing packed asset: $asset" }
}

# Clean shutdown via loopback endpoint
Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:8080/api/control/shutdown" -TimeoutSec 5 | Out-Null
Write-Host "Windows package smoke test passed."
