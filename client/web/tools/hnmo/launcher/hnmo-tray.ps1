# Runs HNMO without a console window and keeps its icon next to the clock.
# Double-click: open the game. Right-click: Open the game / Open the admin panel / Show the log / Stop HNMO.
param([switch]$SkipUiLoop)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$root = Split-Path -Parent $PSScriptRoot
$vi = (Get-Culture).TwoLetterISOLanguageName -eq 'vi'
function T([string]$en, [string]$viText) { if ($vi) { $viText } else { $en } }
function Show-TrayWarning([string]$en, [string]$viText) {
  $msg = T $en $viText
  if ($env:HNMO_TRAY_HEADLESS -eq '1') {
    [Console]::Error.WriteLine($msg)
    return
  }
  [void][System.Windows.Forms.MessageBox]::Show($msg, 'HNMO', 'OK', 'Warning')
}
function Fail([string]$en, [string]$viText) {
  $msg = T $en $viText
  if ($env:HNMO_TRAY_HEADLESS -eq '1') {
    throw $msg
  }
  [void][System.Windows.Forms.MessageBox]::Show($msg, 'HNMO', 'OK', 'Error')
  exit 1
}

function Get-Ports {
  $wp = 8080; $ap = 8095
  $sf = Join-Path $root 'save\hnmo-settings.json'
  if (Test-Path $sf) {
    try {
      $s = Get-Content $sf -Raw | ConvertFrom-Json
      if ($s.WebPort) { $wp = [int]$s.WebPort }
      if ($s.AdminPort) { $ap = [int]$s.AdminPort }
    } catch { }
  }
  return @{ Web = $wp; Admin = $ap }
}

function Stop-HnmoTree([System.Diagnostics.Process]$proc, [int]$wp) {
  $uri = "http://127.0.0.1:$wp/api/control/shutdown"
  # The control API needs the host secret HNMO writes to the save folder at each start.
  $headers = @{}
  $tokenFile = Join-Path $root 'save\host-setup.token'
  if (Test-Path $tokenFile) { try { $headers['X-HNMO-Host-Token'] = (Get-Content $tokenFile -Raw).Trim() } catch { } }

  $statusCode = 0
  $body = ''
  $timedOut = $false
  try {
    $req = [System.Net.HttpWebRequest]::Create($uri)
    $req.Method = 'POST'
    $req.Timeout = 30000
    $req.ReadWriteTimeout = 30000
    $req.Proxy = $null
    $req.ContentLength = 0
    foreach ($k in $headers.Keys) {
      $req.Headers[$k] = $headers[$k]
    }
    $resp = $req.GetResponse()
    try {
      $statusCode = [int]$resp.StatusCode
      $sr = New-Object System.IO.StreamReader($resp.GetResponseStream(), [System.Text.Encoding]::UTF8)
      $body = $sr.ReadToEnd()
      $sr.Dispose()
    } finally {
      $resp.Dispose()
    }
  } catch [System.Net.WebException] {
    $we = $_.Exception
    if ($we.Status -eq [System.Net.WebExceptionStatus]::Timeout) {
      $timedOut = $true
    }
    if ($null -ne $we.Response -and $we.Response -is [System.Net.HttpWebResponse]) {
      $errResp = $we.Response
      try {
        $statusCode = [int]$errResp.StatusCode
        $sr = New-Object System.IO.StreamReader($errResp.GetResponseStream(), [System.Text.Encoding]::UTF8)
        $body = $sr.ReadToEnd()
        $sr.Dispose()
      } finally {
        $errResp.Dispose()
      }
    }
  } catch { }

  $parsed = $null
  if (-not [string]::IsNullOrWhiteSpace($body)) {
    try { $parsed = $body | ConvertFrom-Json } catch { }
  }
  $detail = $null
  if ($null -ne $parsed) {
    if ($vi -and $parsed.summaryVi) { $detail = [string]$parsed.summaryVi }
    elseif ($parsed.summaryEn) { $detail = [string]$parsed.summaryEn }
    elseif ($parsed.error) { $detail = [string]$parsed.error }
    elseif ($parsed.message) { $detail = [string]$parsed.message }
  } elseif (-not [string]::IsNullOrWhiteSpace($body)) {
    $detail = $body.Trim()
  }

  # Honor HTTP 409 (or explicit ok=false shutdown error): do NOT taskkill realms mid-save.
  if ($statusCode -eq 409 -or ($statusCode -ge 200 -and $statusCode -lt 300 -and $null -ne $parsed -and $parsed.ok -eq $false)) {
    $enMsg = if ($detail) { "HNMO could not stop safely (HTTP $statusCode): $detail" } else { "HNMO could not stop safely (HTTP $statusCode)." }
    $viMsg = if ($detail) { "HNMO không thể tắt an toàn (HTTP $statusCode): $detail" } else { "HNMO không thể tắt an toàn (HTTP $statusCode)." }
    Show-TrayWarning $enMsg $viMsg
    return [pscustomobject]@{ Ok = $false; HttpStatus = $statusCode; Aborted = $true; Message = $(if ($detail) { $detail } else { $enMsg }) }
  }

  if ($statusCode -eq 200 -or $timedOut) {
    if ($null -ne $proc) { $null = $proc.WaitForExit(8000) }
  }

  if ($null -ne $proc -and -not $proc.HasExited) {
    try { & taskkill.exe /F /T /PID $proc.Id 2>$null | Out-Null } catch { }
    try { if (-not $proc.HasExited) { $proc.Kill() } } catch { }
  }

  $errors = New-Object System.Collections.Generic.List[string]
  if ($timedOut) {
    $errors.Add('Shutdown request timed out after 30s; fallback cleanup ran.')
  }

  # Clean up any child game server (Season 6.3, Season 9, Arena, Classic) or PostgreSQL instance left behind if killed mid-startup.
  $pidFiles = New-Object System.Collections.Generic.List[string]
  foreach ($pidRel in @('save\server.pid', 'save\server-s6.pid', 'save\server-s9.pid', 'save\server-arena.pid', 'save\server-classic.pid')) {
    $candidate = Join-Path $root $pidRel
    if ((Test-Path $candidate) -and -not $pidFiles.Contains($candidate)) {
      $pidFiles.Add($candidate)
    }
  }
  $saveRoot = Join-Path $root 'save'
  if (Test-Path $saveRoot) {
    foreach ($f in (Get-ChildItem -LiteralPath $saveRoot -Filter 'server-*.pid' -File -ErrorAction SilentlyContinue)) {
      if (-not $pidFiles.Contains($f.FullName)) {
        $pidFiles.Add($f.FullName)
      }
    }
  }

  foreach ($serverPidFile in $pidFiles) {
    if (Test-Path $serverPidFile) {
      try {
        $parts = (Get-Content $serverPidFile -Raw).Trim() -split '\s+'
        $stillAlive = $false
        if ($parts.Length -ge 1 -and ($parts[0] -as [int])) {
          $targetPid = [int]$parts[0]
          Stop-Process -Id $targetPid -Force -ErrorAction SilentlyContinue
          $aliveProc = Get-Process -Id $targetPid -ErrorAction SilentlyContinue
          if ($null -ne $aliveProc) {
            $stillAlive = $true
            $errors.Add("Process $targetPid ($serverPidFile) stayed running.")
          }
        }
        if (-not $stillAlive) {
          Remove-Item $serverPidFile -Force -ErrorAction SilentlyContinue
        }
      } catch {
        $errors.Add("Failed reading $serverPidFile`: $($_.Exception.Message)")
      }
    }
  }

  $pgCtl = @('postgres\win-x64\bin\pg_ctl.exe', 'postgres\bin\pg_ctl.exe') |
    ForEach-Object { Join-Path $root $_ } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1
  if ($pgCtl) {
    foreach ($dbRel in @('save\database', 'save\db')) {
      $dbDir = Join-Path $root $dbRel
      if (Test-Path (Join-Path $dbDir 'postmaster.pid')) {
        try {
          $pgOut = (& $pgCtl stop -D $dbDir -m fast -w -t 8 2>&1) -join "`n"
          $pgRc = $LASTEXITCODE
          if ($pgRc -ne 0 -or (Test-Path (Join-Path $dbDir 'postmaster.pid'))) {
            $errors.Add("pg_ctl stop failed (exit $pgRc) for $dbRel`: $pgOut")
          }
        } catch {
          $errors.Add("pg_ctl stop failed for $dbRel`: $($_.Exception.Message)")
        }
      }
    }
  }

  if ($errors.Count -gt 0) {
    $combined = $errors -join ' '
    Show-TrayWarning "HNMO did not stop cleanly: $combined" "HNMO tắt chưa hoàn tất: $combined"
    return [pscustomobject]@{ Ok = $false; HttpStatus = $statusCode; Aborted = $false; Message = $combined }
  }

  return [pscustomobject]@{ Ok = $true; HttpStatus = $statusCode; Aborted = $false; Message = $null }
}

if ($SkipUiLoop) {
  return
}

$ports = Get-Ports
$webPort = $ports.Web
$adminPort = $ports.Admin

# The launcher: prefer the bundled runtime with HNMO.dll when available, else the folder's own HNMO.exe.
$web = Join-Path $root 'web'
$exe = Join-Path $web 'HNMO.exe'
$webDll = Join-Path $web 'HNMO.dll'
$runtimeDir = Join-Path $root 'runtime\win-x64'
$dotnet = Join-Path $runtimeDir 'dotnet.exe'
if (Test-Path $runtimeDir) { $env:DOTNET_ROOT = $runtimeDir }
try {
  if ((Test-Path $dotnet) -and (Test-Path $webDll)) {
    $process = Start-Process -FilePath $dotnet -ArgumentList 'HNMO.dll' -WorkingDirectory $web -WindowStyle Hidden -PassThru
  } elseif (Test-Path $exe) {
    $process = Start-Process -FilePath $exe -WorkingDirectory $web -WindowStyle Hidden -PassThru
  } elseif (Test-Path $dotnet) {
    $process = Start-Process -FilePath $dotnet -ArgumentList 'HNMO.dll' -WorkingDirectory $web -WindowStyle Hidden -PassThru
  } else {
    Fail 'HNMO can''t find its program (web\HNMO.exe or runtime\win-x64). Extract HNMO.zip again.' 'HNMO không tìm thấy chương trình (web\HNMO.exe hoặc runtime\win-x64). Hãy giải nén lại HNMO.zip.'
  }
} catch {
  Fail "HNMO couldn't start: $($_.Exception.Message)" "HNMO không khởi động được: $($_.Exception.Message)"
}
# Keeping the handle lets ExitCode be read once the launcher ends (a Start-Process quirk).
$null = $process.Handle

$icon = New-Object System.Windows.Forms.NotifyIcon
try { $icon.Icon = [System.Drawing.Icon]::ExtractAssociatedIcon($(if (Test-Path $exe) { $exe } else { $dotnet })) } catch { $icon.Icon = [System.Drawing.SystemIcons]::Application }
$icon.Text = 'HNMO'
$menu = New-Object System.Windows.Forms.ContextMenuStrip
$script:stopping = $false
function Open-Url([string]$url) { Start-Process $url }
[void]$menu.Items.Add((T 'Open the game' 'Mở game'), $null, { $p = (Get-Ports).Web; Open-Url "http://localhost:$p/" })
[void]$menu.Items.Add((T 'Open the admin panel' 'Mở admin panel'), $null, { $p = (Get-Ports).Admin; Open-Url "http://localhost:$p/" })
[void]$menu.Items.Add((T 'Show the log' 'Xem nhật ký'), $null, { $p = (Get-Ports).Admin; Open-Url "http://localhost:$p/server-log" })
[void]$menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
[void]$menu.Items.Add((T 'Stop HNMO' 'Tắt HNMO'), $null, {
  $answer = [System.Windows.Forms.MessageBox]::Show((T 'Stop the game for everyone?' 'Tắt game cho mọi người?'), 'HNMO', 'YesNo', 'Question')
  if ($answer -ne 'Yes') { return }
  $script:stopping = $true
  $icon.Text = (T 'HNMO is stopping...' 'HNMO đang tắt...')
  $p = (Get-Ports).Web
  $stopOutcome = Stop-HnmoTree $process $p
  if ($stopOutcome -and $stopOutcome.Aborted) {
    $script:stopping = $false
    $icon.Text = 'HNMO'
  }
})
$icon.ContextMenuStrip = $menu
$icon.add_DoubleClick({ $p = (Get-Ports).Web; Open-Url "http://localhost:$p/" })
$icon.Visible = $true
$icon.ShowBalloonTip(5000, 'HNMO', (T 'HNMO is starting. The game opens in your browser; right-click this icon for the admin panel, the log or to stop.' 'HNMO đang khởi động. Game sẽ mở trong trình duyệt; bấm chuột phải vào biểu tượng này để mở admin, xem nhật ký hoặc tắt.'), 'Info')

# Watches the launcher: when it ends, the icon goes; an unexpected end is reported.
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 2000
$timer.add_Tick({
  if (-not $process.HasExited) { return }
  $timer.Stop()
  $icon.Visible = $false
  $icon.Dispose()
  if (-not $script:stopping -and $process.ExitCode -ne 0) {
    $log = Join-Path $root 'save\logs\launcher.log'
    $answer = [System.Windows.Forms.MessageBox]::Show((T "HNMO stopped by itself (code $($process.ExitCode)). Open the log to see why?" "HNMO tự dừng (mã $($process.ExitCode)). Mở nhật ký để xem lý do?"), 'HNMO', 'YesNo', 'Warning')
    if ($answer -eq 'Yes' -and (Test-Path $log)) { Start-Process notepad.exe $log }
  }
  [System.Windows.Forms.Application]::Exit()
})
$timer.Start()
[System.Windows.Forms.Application]::Run()
