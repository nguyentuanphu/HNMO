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
  [string] $CrtDir = '',
  [switch] $SkipObfuscar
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
$leaveOut = @('*.pdb', '*.map', '*.lib', '*.exp', '*.ilk', 'hnmo_s9_import.exe', 'Data_S9.same-as-Data.txt', 'config.ini', 'config.ini.template', 'HNMOIcon.png', 'HNMO.ico')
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

# Static CRT (/MT) needs no loose CRT DLLs; only copy if CrtDir is explicitly provided.
if ($CrtDir) {
  $dlls = @(Get-ChildItem -LiteralPath $CrtDir -File -Filter '*.dll')
  if ($dlls.Count -gt 0) { Copy-Item -LiteralPath $dlls.FullName -Destination $gameDir -Force }
}

Copy-Item -LiteralPath $LauncherExe -Destination (Join-Path $Out 'HNMO.exe')
$launcherDir = Split-Path -Parent $LauncherExe
$looseLauncherDll = Join-Path $launcherDir 'HNMO.dll'
if (-not $SkipObfuscar -and $env:HNMO_SKIP_OBFUSCAR -ne '1' -and (Test-Path -LiteralPath $looseLauncherDll -PathType Leaf)) {
  $node = Get-Command node -ErrorAction SilentlyContinue
  $obfRunner = Join-Path $PSScriptRoot 'run-obfuscar.mjs'
  $obfCfg = Join-Path $PSScriptRoot 'obfuscar-client.xml.in'
  if ($node -and (Test-Path -LiteralPath $obfRunner -PathType Leaf) -and (Test-Path -LiteralPath $obfCfg -PathType Leaf)) {
    $stage = Join-Path ([System.IO.Path]::GetTempPath()) ("hnmo-client-obf-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stage | Out-Null
    try {
      Copy-Item -Path (Join-Path $launcherDir '*') -Destination $stage -Recurse -Force
      & $node.Source $obfRunner --config $obfCfg --in-dir $stage --desktop
      if ($LASTEXITCODE -ne 0) { throw "ClientLauncher Obfuscar failed ($LASTEXITCODE)." }
      Copy-Item -Path (Join-Path $stage '*') -Destination $Out -Recurse -Force -Exclude 'HNMO.exe'
      Copy-Item -LiteralPath (Join-Path $stage 'HNMO.dll') -Destination (Join-Path $Out 'HNMO.dll') -Force
    } finally {
      Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
    }
  }
}
Set-Content -LiteralPath (Join-Path $Out 'version.txt') -Value $Version -Encoding ascii -NoNewline

# Drop editor/OS leftovers that Main.exe never opens (Thumbs.db, desktop.ini, .psd, .attbak, .xcf, .pdn, .bak, .orig, .tmp).
foreach ($dataDir in @((Join-Path $Out 'Data'), (Join-Path $Out 'Data_S9'))) {
  if (Test-Path -LiteralPath $dataDir -PathType Container) {
    Get-ChildItem -LiteralPath $dataDir -Recurse -File -Force |
      Where-Object {
        $_.Name -in @('Thumbs.db', 'desktop.ini', 'descript.ion', '.DS_Store') -or
        $_.Extension -in @('.psd', '.attbak', '.xcf', '.pdn', '.bak', '.orig', '.tmp')
      } |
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

# Subset Latin/UI fonts to EN+VI Unicode ranges when fonttools (pyftsubset) is available.
# Exclude CJK/Hangul fonts so their glyphs are not stripped.
$pyftsubset = Get-Command pyftsubset -ErrorAction SilentlyContinue
if ($pyftsubset -and (Test-Path -LiteralPath (Join-Path $Out 'fonts') -PathType Container)) {
  $ttfFiles = @(Get-ChildItem -LiteralPath (Join-Path $Out 'fonts') -Recurse -File -Filter '*.ttf')
  foreach ($ttf in $ttfFiles) {
    $baseLower = $ttf.Name.ToLowerInvariant()
    if ($baseLower -match '^(nanum|notosanscjk|notoserifcjk|notosansjp|notosanskr|notosanssc|notosanstc|sourcehansans|sourcehanserif)' -or
        $baseLower -match '(cjk|hangul)') {
      continue
    }
    $sub = "$($ttf.FullName).sub"
    & $pyftsubset.Source $ttf.FullName "--unicodes=U+0020-007E,U+00A0-024F,U+1E00-1EFF,U+2000-206F,U+20AC" "--output-file=$sub"
    if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $sub)) {
      Move-Item -LiteralPath $sub -Destination $ttf.FullName -Force
    } elseif (Test-Path -LiteralPath $sub) {
      Remove-Item -LiteralPath $sub -Force
    }
  }
}

# Fail before C3 packing so a stray config.ini or client.ini (e.g. Data\config.ini) cannot be packed into hnmo.pak.
$strayConfigsBeforePack = @(Get-ChildItem -LiteralPath $Out -Recurse -File -Force | Where-Object { $_.Name -in @('config.ini', 'client.ini') })
if ($strayConfigsBeforePack.Count -gt 0) {
  throw ("Loose config.ini or client.ini must not ship in the client folder (settings live in %APPDATA%\HNMO\client.ini): " + (($strayConfigsBeforePack | ForEach-Object { $_.FullName }) -join ', '))
}

# Copy font licence and notice files to licenses\ before fonts\ is packed and removed.
# Preserve relative paths under licenses\ and fail closed on destination collisions.
$fontsDir = Join-Path $Out 'fonts'
$licensesDir = Join-Path $Out 'licenses'
if (Test-Path -LiteralPath $fontsDir -PathType Container) {
  $licenseFiles = @(Get-ChildItem -LiteralPath $fontsDir -Recurse -File -Force | Where-Object {
    $n = $_.Name.ToLowerInvariant()
    $n -eq 'ofl.txt' -or $n.StartsWith('license') -or $n.StartsWith('notice') -or
      $n.EndsWith('-license') -or $n.EndsWith('-license.txt') -or
      $n.EndsWith('-notice') -or $n.EndsWith('-notice.txt')
  })
  if ($licenseFiles.Count -gt 0) {
    New-Item -ItemType Directory -Path $licensesDir -Force | Out-Null
    $fontsRoot = [System.IO.Path]::GetFullPath($fontsDir).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    foreach ($lic in $licenseFiles) {
      $licFull = [System.IO.Path]::GetFullPath($lic.FullName)
      if (-not $licFull.StartsWith($fontsRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Font licence file escaped fonts directory: $($lic.FullName)"
      }
      $relLic = $licFull.Substring($fontsRoot.Length)
      $destLic = Join-Path $licensesDir $relLic
      $destDir = Split-Path -Parent $destLic
      if (-not (Test-Path -LiteralPath $destDir -PathType Container)) {
        New-Item -ItemType Directory -Path $destDir -Force | Out-Null
      }
      if (Test-Path -LiteralPath $destLic -PathType Leaf) {
        throw "Duplicate font licence destination path: $relLic"
      }
      Copy-Item -LiteralPath $lic.FullName -Destination $destLic
    }
    $consolidateScript = Join-Path $PSScriptRoot 'consolidate-licenses.mjs'
    if ((Test-Path -LiteralPath $consolidateScript -PathType Leaf) -and (Get-Command node -ErrorAction SilentlyContinue)) {
      & node $consolidateScript --in-dir $licensesDir --out-file (Join-Path $licensesDir 'THIRD-PARTY-LICENSES.txt') --prune
      if ($LASTEXITCODE -ne 0) { throw "consolidate-licenses.mjs failed with exit code $LASTEXITCODE" }
    }
  }
}

# Measure before C3 packing
$beforeFiles = @(Get-ChildItem -LiteralPath $Out -Recurse -File)
$beforeCount = $beforeFiles.Count
$beforeBytes = ($beforeFiles | Measure-Object -Property Length -Sum).Sum

# C3: Pack Data, Data_S9, shaders, and fonts into Data\hnmo.pak + Data\hnmo.pak.manifest.json
$python = Get-Command python3 -ErrorAction SilentlyContinue
if (-not $python) { $python = Get-Command python -ErrorAction SilentlyContinue }
$packScript = Join-Path $PSScriptRoot 'pack-client-data.py'
if (-not $python) { throw 'python3 (or python) is required to pack Data\hnmo.pak.' }
if (-not (Test-Path -LiteralPath $packScript -PathType Leaf)) { throw "Missing packer script: $packScript" }
$pakPath = Join-Path $Out 'Data\hnmo.pak'
$pakManifest = Join-Path $Out 'Data\hnmo.pak.manifest.json'
& $python.Source $packScript pack --client-dir $Out --out-pak $pakPath --out-manifest $pakManifest
if ($LASTEXITCODE -ne 0) { throw "pack-client-data.py failed ($LASTEXITCODE)." }

# Remove loose Data, Data_S9, shaders, and fonts files now inside hnmo.pak
foreach ($d in @('Data_S9', 'shaders', 'fonts')) {
  $p = Join-Path $Out $d
  if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force }
}
Get-ChildItem -LiteralPath (Join-Path $Out 'Data') -Force |
  Where-Object { $_.Name -notin @('hnmo.pak', 'hnmo.pak.manifest.json', 'hnmo.pak.manifest.json.sig') } |
  Remove-Item -Recurse -Force

$afterFiles = @(Get-ChildItem -LiteralPath $Out -Recurse -File)
$afterCount = $afterFiles.Count
$afterBytes = ($afterFiles | Measure-Object -Property Length -Sum).Sum
Write-Host ("C2/C3 before->after: {0} files ({1:N1} MB) -> {2} files ({3:N1} MB)" -f $beforeCount, ($beforeBytes / 1MB), $afterCount, ($afterBytes / 1MB))

$readme = @"
HNMO desktop client $Version (Windows 10/11, 64-bit)

1. Extract this folder anywhere you can write to (for example Documents\HNMO-client), not into Program Files.
2. Open "HNMO.exe".
   - Downloaded from a server's website: that server is already chosen. Select Play.
   - Downloaded from hnmo.au: open the server menu (...) -> Add server and enter the server's website URL
     (for example https://play.example.com or http://192.168.1.10:8080), then select Play.
3. Log in with the account you made on the server's website.

Settings (window size, sound, language) are in the launcher's Options and in %APPDATA%\HNMO\client.ini.
Errors are written to HNMO-error.log in this folder; attach it when you report a problem.

You can also play in a web browser on the server's website, without installing anything.

HNMO desktop client $Version (Windows 10/11, 64-bit) — Tiếng Việt

1. Giải nén thư mục này vào nơi bạn có quyền ghi (ví dụ Documents\HNMO-client), không đặt trong Program Files.
2. Mở "HNMO.exe".
   - Tải từ trang web của server: server đó đã được chọn sẵn. Bấm Vào game (Play).
   - Tải từ hnmo.au: mở menu server (...) -> Thêm server và nhập địa chỉ trang web của server
     (ví dụ https://play.example.com hoặc http://192.168.1.10:8080), rồi bấm Vào game (Play).
3. Đăng nhập bằng tài khoản bạn đã tạo trên trang web của server.

Cài đặt (kích thước cửa sổ, âm thanh, ngôn ngữ) nằm trong mục Tùy chọn của launcher và tại %APPDATA%\HNMO\client.ini.
Nhật ký lỗi được ghi vào HNMO-error.log trong thư mục này; hãy gửi kèm tệp này khi báo lỗi.

Bạn cũng có thể chơi ngay trên trình duyệt tại trang web của server mà không cần cài đặt gì thêm.
"@
Set-Content -LiteralPath (Join-Path $Out 'README.txt') -Value $readme -Encoding utf8
$readmeWritten = Get-Content -LiteralPath (Join-Path $Out 'README.txt') -Raw -Encoding UTF8
if ($readmeWritten -notmatch 'HNMO desktop client' -or $readmeWritten -notmatch 'Tiếng Việt') {
  throw 'Client README.txt must contain both English and Vietnamese sections.'
}

# What the client cannot start without.
$required = @('game\HNMO-game.exe', 'HNMO.exe', 'Data\hnmo.pak', 'Data\hnmo.pak.manifest.json', 'README.txt', 'version.txt')
foreach ($name in $required) {
  if (-not (Test-Path -LiteralPath (Join-Path $Out $name) -PathType Leaf)) { throw "Missing in the client folder: $name" }
}
foreach ($name in @('Data', 'licenses')) {
  if (-not (Test-Path -LiteralPath (Join-Path $Out $name) -PathType Container)) { throw "Missing folder in the client folder: $name" }
}
if (Test-Path -LiteralPath (Join-Path $Out 'fonts')) { throw 'Loose fonts\ folder must not ship outside Data\hnmo.pak.' }
$forbiddenLoose = @(Get-ChildItem -LiteralPath $Out -Recurse -Force | Where-Object {
  ($_.PSIsContainer -and $_.Name -ieq 'fonts') -or
  (-not $_.PSIsContainer -and ($_.Extension -in @('.ttf', '.otf') -or $_.Name -in @('HNMOIcon.png', 'HNMO.ico')))
})
if ($forbiddenLoose.Count -gt 0) {
  $names = ($forbiddenLoose | ForEach-Object { $_.FullName }) -join ', '
  throw "Forbidden loose font or icon files in client folder: $names"
}
if (Test-Path -LiteralPath (Join-Path $Out 'hnmo-server.json')) { throw 'The general client must not carry a server profile.' }
$strayConfigs = @(Get-ChildItem -LiteralPath $Out -Recurse -File -Force | Where-Object { $_.Name -in @('config.ini', 'client.ini') })
if ($strayConfigs.Count -gt 0) {
  throw ("Loose config.ini or client.ini must not ship in the client folder (settings live in %APPDATA%\HNMO\client.ini): " + (($strayConfigs | ForEach-Object { $_.FullName }) -join ', '))
}

$files = @(Get-ChildItem -LiteralPath $Out -Recurse -File)
$bytes = ($files | Measure-Object -Property Length -Sum).Sum
Write-Host ("HNMO desktop client {0}: {1} files, {2:N0} MB" -f $Version, $files.Count, ($bytes / 1MB))
