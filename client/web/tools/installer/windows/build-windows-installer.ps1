[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$SourceDir,

    [Parameter(Mandatory = $true)]
    [string]$OutDir,

    [string]$Version = '1.1.0',

    [string]$IssPath = '',

    [switch]$DryRun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrWhiteSpace($IssPath)) {
    $IssPath = Join-Path $scriptDir 'hnmo-server.iss'
}

if (-not (Test-Path -LiteralPath $IssPath -PathType Leaf)) {
    throw "Inno Setup script not found: $IssPath"
}

if (-not (Test-Path -LiteralPath $SourceDir -PathType Container)) {
    throw "SourceDir not found: $SourceDir"
}

$resolvedSource = (Resolve-Path -LiteralPath $SourceDir).Path
$requiredLauncherFiles = @(
    'HNMO Server.exe',
    'HNMO Server.dll',
    'HNMO Server.runtimeconfig.json',
    'HNMO Server.deps.json'
)
$missingFiles = @($requiredLauncherFiles | Where-Object { -not (Test-Path -LiteralPath (Join-Path $resolvedSource $_) -PathType Leaf) })
$appDir = Join-Path $resolvedSource 'app'
if ($missingFiles.Count -gt 0 -or -not (Test-Path -LiteralPath $appDir -PathType Container)) {
    $missingParts = @($missingFiles)
    if (-not (Test-Path -LiteralPath $appDir -PathType Container)) {
        $missingParts += 'app\'
    }
    throw "SourceDir must contain 'HNMO Server.exe', its sidecar files, and 'app\\'. Missing: $($missingParts -join ', ') in $resolvedSource"
}

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$resolvedOut = (Resolve-Path -LiteralPath $OutDir).Path
$resolvedIss = (Resolve-Path -LiteralPath $IssPath).Path

$isccArgs = @(
    "/DSourceDir=$resolvedSource",
    "/DOutputDir=$resolvedOut",
    "/DAppVersion=$Version",
    $resolvedIss
)

if ($DryRun) {
    Write-Output ("DRY-RUN: ISCC.exe " + ($isccArgs -join ' '))
    exit 0
}

$iscc = $env:HNMO_ISCC_PATH
if ([string]::IsNullOrWhiteSpace($iscc) -or -not (Test-Path -LiteralPath $iscc -PathType Leaf)) {
    $cmd = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($cmd) {
        $iscc = $cmd.Source
    }
}

if ([string]::IsNullOrWhiteSpace($iscc) -or -not (Test-Path -LiteralPath $iscc -PathType Leaf)) {
    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    )
    $iscc = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
}

if ([string]::IsNullOrWhiteSpace($iscc) -or -not (Test-Path -LiteralPath $iscc -PathType Leaf)) {
    throw 'Inno Setup compiler (ISCC.exe) not found. Install Inno Setup 6 or set HNMO_ISCC_PATH.'
}

& $iscc @isccArgs
if ($LASTEXITCODE -ne 0) {
    throw "ISCC exited with code $LASTEXITCODE"
}

$setupExe = Join-Path $resolvedOut 'HNMO-Server-Setup.exe'
if (-not (Test-Path -LiteralPath $setupExe -PathType Leaf)) {
    throw "Expected installer output not found: $setupExe"
}

Write-Output "Created $setupExe"
