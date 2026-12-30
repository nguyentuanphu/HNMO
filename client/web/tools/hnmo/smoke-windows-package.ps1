# Verify startup and packed assets on Windows using a fresh save folder.
param(
    [Parameter(Mandatory = $true)]
    [string]$PackageDir
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$appRoot = if (Test-Path -LiteralPath (Join-Path $PackageDir "app")) { Join-Path $PackageDir "app" } else { $PackageDir }
$dataRoot = if (Test-Path -LiteralPath (Join-Path $PackageDir "data")) { Join-Path $PackageDir "data" } else { Join-Path $PackageDir "save" }

if (Test-Path -LiteralPath (Join-Path $PackageDir "app")) {
    $topEntries = @(Get-ChildItem -LiteralPath $PackageDir -Force | Select-Object -ExpandProperty Name | Sort-Object)
    foreach ($required in @("HNMO Server.exe", "app", "data")) {
        if ($topEntries -notcontains $required) {
            throw "Clean 1.1.0 root missing '$required'. Found: $($topEntries -join ', ')"
        }
    }
    foreach ($forbidden in @("Start HNMO.bat", "manifest.json", "version.json", "README.txt")) {
        if ($topEntries -contains $forbidden) {
            throw "Clean 1.1.0 root must not contain '$forbidden' at top level."
        }
    }
}

$pgWinBin = Join-Path $appRoot "postgres\bin"
foreach ($dll in @("vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll")) {
    $dllPath = Join-Path $pgWinBin $dll
    if (-not (Test-Path -LiteralPath $dllPath -PathType Leaf)) {
        throw "Missing required VC++ runtime DLL in package: $dllPath"
    }
}

$pgVersionFile = if (Test-Path -LiteralPath (Join-Path $dataRoot "pgdata\PG_VERSION")) {
    Join-Path $dataRoot "pgdata\PG_VERSION"
} else {
    Join-Path $PackageDir "save\database\PG_VERSION"
}
$deadline = (Get-Date).AddSeconds(720)
$ready = $false

while ((Get-Date) -lt $deadline) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $web = Invoke-WebRequest -Uri "http://127.0.0.1:8080/index.html" -UseBasicParsing -TimeoutSec 5
        $adminStatus = $null
        $adminLocation = $null
        $adminErr = $null
        try {
            $admin = Invoke-WebRequest -Uri "http://127.0.0.1:8095/" -UseBasicParsing -TimeoutSec 5 -MaximumRedirection 0 -SkipHttpErrorCheck
            $adminStatus = $admin.StatusCode
            $adminLocation = $admin.Headers["Location"]
        } catch {
            $adminErr = $_.Exception.Message
            if ($_.Exception.Response) {
                $adminStatus = [int]$_.Exception.Response.StatusCode
                $adminLocation = $_.Exception.Response.Headers.Location
            }
        }
        $sw.Stop()
        Write-Host ("probe web={0} adminStatus={1} location={2} latencyMs={3} err={4}" -f $web.StatusCode, $adminStatus, $adminLocation, $sw.ElapsedMilliseconds, $adminErr)
        if ($web.StatusCode -eq 200 -and $adminStatus -ne $null -and $adminStatus -lt 500 -and (Test-Path $pgVersionFile)) {
            $ready = $true
            break
        }
    } catch {
        $sw.Stop()
        Write-Host ("probe failed latencyMs={0} err={1}" -f $sw.ElapsedMilliseconds, $_.Exception.Message)
    }
    Start-Sleep -Seconds 2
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

# Clean shutdown via loopback endpoint (with the host secret HNMO writes to the save folder at each start)
$smokeHeaders = @{}
$smokeTokenFile = Join-Path $PackageDir 'save\host-setup.token'
if (Test-Path $smokeTokenFile) { $smokeHeaders['X-HNMO-Host-Token'] = (Get-Content $smokeTokenFile -Raw).Trim() }
$shutdownResp = Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:8080/api/control/shutdown" -Headers $smokeHeaders -TimeoutSec 25
if (-not ($shutdownResp.ok -eq $true -and $shutdownResp.realmsSaved -eq $true -and $shutdownResp.allRealmsExited -eq $true -and $shutdownResp.databaseStopped -eq $true)) {
    $details = $shutdownResp | ConvertTo-Json -Compress
    throw "Clean shutdown did not confirm realmsSaved/allRealmsExited/databaseStopped: $details"
}
Write-Host "Windows package smoke test passed."
