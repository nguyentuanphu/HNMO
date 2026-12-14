# Assembles the HNMO desktop client for Windows (owner, 2026-12-09: a download of its own, HNMO-client.zip, next to
# HNMO.zip): Main.exe and what it loads, the game files (Data, and Data_S9 with the files Season 9 adds or changes),
# and the launcher, which players open. Run by the package workflow on Windows after the player build
# (cmake --preset windows-x64; cmake --build --preset windows-x64-release) and the launcher publish.
#
#   package-client.ps1 -BuildDir <client/out/build/windows-x64/src/Release> -LauncherExe <published launcher .exe>
#                      -Version <1.0.6> -Out <folder to create, e.g. HNMO-client>
#
# The folder holds no hnmo-server.json: the launcher then lets the player choose the server. A server's own website
# offers the same files with its address added (see docs/deploy/vps.md, "Desktop clients").
param(
  [Parameter(Mandatory)] [string] $BuildDir,
  [Parameter(Mandatory)] [string] $LauncherExe,
  [Parameter(Mandatory)] [string] $Version,
  [Parameter(Mandatory)] [string] $Out,
  [string] $CrtDir = ''
)
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath (Join-Path $BuildDir 'Main.exe') -PathType Leaf)) { throw "Main.exe is not in $BuildDir." }
if (-not (Test-Path -LiteralPath $LauncherExe -PathType Leaf)) { throw "The launcher $LauncherExe is missing." }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version '$Version' is not like 1.0.6." }
if (Test-Path -LiteralPath $Out) { throw "$Out already exists." }
New-Item -ItemType Directory -Path $Out | Out-Null

$gameDir = Join-Path $Out 'game'
New-Item -ItemType Directory -Path $gameDir | Out-Null

# Build by-products and developer tools stay out: symbols, the linker map, the static library, the Season 9 import tool,
# and the list of Season 9 files that are the same as Season 6.3's (only the repository needs it).
$leaveOut = @('*.pdb', '*.map', '*.lib', '*.exp', '*.ilk', 'hnmo_s9_import.exe', 'Data_S9.same-as-Data.txt', 'config.ini.template')
foreach ($item in Get-ChildItem -LiteralPath $BuildDir -Force) {
  $skip = $false
  foreach ($pattern in $leaveOut) { if ($item.Name -like $pattern) { $skip = $true; break } }
  if ($skip) { continue }
  if ($item.Name -ieq 'Main.exe') {
    Copy-Item -LiteralPath $item.FullName -Destination (Join-Path $gameDir 'HNMO-game.exe') -Force
  } elseif (-not $item.PSIsContainer -and $item.Extension -in @('.dll', '.exe')) {
    Copy-Item -LiteralPath $item.FullName -Destination $gameDir -Force
  } else {
    Copy-Item -LiteralPath $item.FullName -Destination $Out -Recurse -Force
  }
}

# The Microsoft C++ runtime beside HNMO-game.exe, so players need not install the Visual C++ Redistributable.
if ($CrtDir) {
  $dlls = @(Get-ChildItem -LiteralPath $CrtDir -File -Filter '*.dll')
  if ($dlls.Count -eq 0) { throw "No runtime DLLs in $CrtDir." }
  Copy-Item -LiteralPath $dlls.FullName -Destination $gameDir -Force
}

Copy-Item -LiteralPath $LauncherExe -Destination (Join-Path $Out 'HNMO Launcher.exe')
Set-Content -LiteralPath (Join-Path $Out 'version.txt') -Value $Version -Encoding ascii -NoNewline

# Drop editor/OS leftovers that Main.exe never opens (Thumbs.db, .psd, .pdn, .bak, .orig, .tmp).
foreach ($dataDir in @((Join-Path $Out 'Data'), (Join-Path $Out 'Data_S9'))) {
  if (Test-Path -LiteralPath $dataDir -PathType Container) {
    Get-ChildItem -LiteralPath $dataDir -Recurse -File |
      Where-Object { $_.Name -ieq 'Thumbs.db' -or $_.Extension -in @('.psd', '.pdn', '.bak', '.orig', '.tmp') } |
      Remove-Item -Force
  }
}

# Compress sound effects (.wav -> .ogg Vorbis) when ffmpeg is available; MiniAudioBackend falls back to .ogg.
$ffmpeg = Get-Command ffmpeg -ErrorAction SilentlyContinue
if (-not $ffmpeg -and $env:GITHUB_ACTIONS -eq 'true' -and (Get-Command choco -ErrorAction SilentlyContinue)) {
  choco install ffmpeg -y --no-progress | Out-Null
  $env:Path = [System.Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [System.Environment]::GetEnvironmentVariable('Path', 'User')
  $ffmpeg = Get-Command ffmpeg -ErrorAction SilentlyContinue
}
if ($ffmpeg) {
  $wavFiles = @()
  foreach ($soundDir in @((Join-Path $Out 'Data\Sound'), (Join-Path $Out 'Data_S9\Sound'))) {
    if (Test-Path -LiteralPath $soundDir -PathType Container) {
      $wavFiles += @(Get-ChildItem -LiteralPath $soundDir -Recurse -File -Filter '*.wav')
    }
  }
  $converted = 0
  foreach ($wav in $wavFiles) {
    $oggPath = [System.IO.Path]::ChangeExtension($wav.FullName, '.ogg')
    & $ffmpeg.Source -nostdin -v error -y -i $wav.FullName -c:a libvorbis -q:a 3 $oggPath
    if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $oggPath) -and (Get-Item -LiteralPath $oggPath).Length -gt 0) {
      Remove-Item -LiteralPath $wav.FullName -Force
      $converted++
    } elseif (Test-Path -LiteralPath $oggPath) {
      Remove-Item -LiteralPath $oggPath -Force
    }
  }
  Write-Host ("Converted {0}/{1} WAV sound effects to OGG Vorbis" -f $converted, $wavFiles.Count)
}

$readme = @"
HNMO desktop client $Version (Windows 10/11, 64-bit)

1. Extract this folder anywhere you can write to (for example Documents\HNMO-client), not into Program Files.
2. Open "HNMO Launcher.exe".
   - Downloaded from a server's website: that server is already chosen. Select Play.
   - Downloaded from hnmo.au: enter the server's address and port (the server's website shows them; the port is
     usually 44406), then select Play.
3. Log in with the account you made on the server's website.

Settings (window size, sound, language) are in the launcher's Options and in config.ini.
Errors are written to HNMO-error.log in this folder; attach it when you report a problem.

You can also play in a web browser on the server's website, without installing anything.
"@
Set-Content -LiteralPath (Join-Path $Out 'README.txt') -Value $readme -Encoding utf8

# What the client cannot start without.
$required = @('game\HNMO-game.exe', 'HNMO Launcher.exe', 'game\HNMO.Client.Library.dll', 'config.ini', 'README.txt', 'version.txt')
foreach ($name in $required) {
  if (-not (Test-Path -LiteralPath (Join-Path $Out $name) -PathType Leaf)) { throw "Missing in the client folder: $name" }
}
foreach ($name in @('Data', 'Data_S9', 'shaders', 'fonts')) {
  if (-not (Test-Path -LiteralPath (Join-Path $Out $name) -PathType Container)) { throw "Missing folder in the client folder: $name" }
}
foreach ($name in @('Data\Local', 'Data\Interface', 'Data_S9\Item')) {
  if (-not (Test-Path -LiteralPath (Join-Path $Out $name) -PathType Container)) { throw "Missing game files: $name" }
}
if (Test-Path -LiteralPath (Join-Path $Out 'hnmo-server.json')) { throw 'The general client must not carry a server profile.' }

$files = @(Get-ChildItem -LiteralPath $Out -Recurse -File)
$bytes = ($files | Measure-Object -Property Length -Sum).Sum
Write-Host ("HNMO desktop client {0}: {1} files, {2:N0} MB" -f $Version, $files.Count, ($bytes / 1MB))
