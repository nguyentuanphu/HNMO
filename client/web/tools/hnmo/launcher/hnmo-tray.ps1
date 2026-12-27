# Runs HNMO without a console window and keeps its icon next to the clock.
# Double-click: open the game. Right-click: Open the game / Open the admin panel / Show the log / Stop HNMO.
param([switch]$SkipUiLoop)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$root = Split-Path -Parent $PSScriptRoot
$script:TrayScriptPath = $PSCommandPath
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
  $wp = 8080; $ap = 8095; $cp = 44406; $dp = 55432
  $sharedMode = ($env:HNMO_HOST_MODE -and $env:HNMO_HOST_MODE.Trim().ToLowerInvariant() -eq 'shared')
  $s6On = $true; $s9On = $false; $arenaOn = $false; $classicOn = $false
  $sf = Join-Path $root 'save\hnmo-settings.json'
  if (Test-Path $sf) {
    try {
      $s = Get-Content $sf -Raw | ConvertFrom-Json
      if ($s.WebPort) { $wp = [int]$s.WebPort }
      if ($s.AdminPort) { $ap = [int]$s.AdminPort }
      if ($s.ConnectServerPort) { $cp = [int]$s.ConnectServerPort }
      if ($s.DatabasePort) { $dp = [int]$s.DatabasePort }
      if ($null -ne $s.StandaloneSharedHostMode) { $sharedMode = [bool]$s.StandaloneSharedHostMode }
      if ($null -ne $s.SeasonSixEnabled) { $s6On = [bool]$s.SeasonSixEnabled }
      if ($null -ne $s.SeasonNineEnabled) { $s9On = [bool]$s.SeasonNineEnabled }
      if ($null -ne $s.ArenaEnabled) { $arenaOn = [bool]$s.ArenaEnabled }
      if ($null -ne $s.ClassicEnabled) { $classicOn = [bool]$s.ClassicEnabled }
    } catch { }
  }
  $arenaActive = $arenaOn -and ($s6On -or $s9On -or $classicOn)
  $enabledRealms = New-Object System.Collections.Generic.List[string]
  $realmAdminPorts = @{}
  if ($s6On) {
    $enabledRealms.Add('s6')
    $realmAdminPorts['s6'] = if ($sharedMode) { $ap + 4 } else { $ap }
  }
  if ($s9On) {
    $enabledRealms.Add('s9')
    $realmAdminPorts['s9'] = $ap + 1
  }
  if ($arenaActive) {
    $enabledRealms.Add('arena')
    $realmAdminPorts['arena'] = $ap + 2
  }
  if ($classicOn) {
    $enabledRealms.Add('classic')
    $realmAdminPorts['classic'] = $ap + 3
  }
  $effectiveAdmin = $ap
  $effectiveConnect = $cp
  if (-not $sharedMode) {
    if (-not $s6On -and $s9On) {
      $effectiveAdmin = $ap + 1
      $effectiveConnect = $cp + 100
    } elseif (-not $s6On -and -not $s9On -and $classicOn) {
      $effectiveAdmin = $ap + 3
      $effectiveConnect = $cp + 300
    }
    # HNMO writes which season runs and its admin port there ("s9 8096"); a season can be on and stay off.
    $pf = Join-Path $root 'save\primary-season'
    if ((Test-Path $pf) -and ((Get-Content $pf -Raw) -match '^(s6|s9|classic) ([0-9]{1,5})\s*$')) {
      $effectiveAdmin = [int]$Matches[2]
      $effectiveConnect = $cp + @{ s6 = 0; s9 = 100; classic = 300 }[$Matches[1]]
    }
  }
  $isZeroSeason = $sharedMode -and ($enabledRealms.Count -eq 0)
  return @{
    Web = $wp
    Admin = $effectiveAdmin
    BaseAdmin = $ap
    Connect = $effectiveConnect
    BaseConnect = $cp
    Database = $dp
    StandaloneSharedHostMode = $sharedMode
    SplitS6 = ($sharedMode -or ($env:HNMO_SPLIT_S6_DB -eq '1'))
    EnabledRealms = @($enabledRealms)
    IsZeroSeasonSharedHost = $isZeroSeason
    RealmAdminPorts = $realmAdminPorts
  }
}

function Get-ProcessCommandStrings([int]$targetPid) {
  $procInfo = $null
  try {
    $procInfo = Get-CimInstance Win32_Process -Filter "ProcessId = $targetPid" -ErrorAction Stop
  } catch {
    try {
      $procInfo = Get-WmiObject Win32_Process -Filter "ProcessId = $targetPid" -ErrorAction Stop
    } catch {
      return $null
    }
  }
  if ($null -eq $procInfo) { return $null }
  $exe = if ($procInfo.ExecutablePath) { ([string]$procInfo.ExecutablePath).Replace('\', '/') } else { '' }
  $cmd = if ($procInfo.CommandLine) { ([string]$procInfo.CommandLine).Replace('\', '/') } else { '' }
  return [pscustomobject]@{ Exe = $exe; Cmd = $cmd }
}

function Test-NormalizedPathMatch([string]$exe, [string]$cmd, [string]$resolvedRoot) {
  if ([string]::IsNullOrWhiteSpace($resolvedRoot)) { return $false }
  $normRoot = ([System.IO.Path]::GetFullPath($resolvedRoot)).TrimEnd('\', '/').Replace('\', '/')
  if ([string]::IsNullOrWhiteSpace($normRoot)) { return $false }
  if ([string]::IsNullOrWhiteSpace($exe) -and [string]::IsNullOrWhiteSpace($cmd)) { return $false }
  $escRoot = [regex]::Escape($normRoot)
  $pattern = '(?i)(?:^|[\s"'']|=|-D)' + $escRoot + '(?:$|[/\\\s"'':,;])'
  return ($exe -match $pattern) -or ($cmd -match $pattern)
}

# HNMO reaches the database of a folder with letters PostgreSQL can't read (e.g. Vietnamese ones) through a folder link
# (bridge/DatabasePath.cs): the same path through that link, or the path itself when there is none.
function Get-DatabasePath([string]$path) {
  if ($path -notmatch '[^\x00-\x7F]') { return $path }
  $links = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'HNMO-link-*'
  foreach ($link in @(Get-ChildItem -Path $links -Directory -ErrorAction SilentlyContinue)) {
    $target = [string](@($link.Target)[0])
    if (-not $target) { continue }
    $target = $target.TrimEnd('\')
    if ($path -eq $target -or $path.StartsWith($target + '\', [StringComparison]::OrdinalIgnoreCase)) {
      return $link.FullName + $path.Substring($target.Length)
    }
  }
  return $path
}

function Test-HnmoOwnedProcess([int]$targetPid, [string]$resolvedRoot) {
  $info = Get-ProcessCommandStrings $targetPid
  if ($null -eq $info) { return $false }
  return (Test-NormalizedPathMatch $info.Exe $info.Cmd $resolvedRoot)
}

function Test-PostmasterAlive([string]$dbDir, [string]$resolvedRoot) {
  $pidFile = Join-Path $dbDir 'postmaster.pid'
  if (-not (Test-Path $pidFile)) { return $false }
  try {
    $lines = Get-Content -LiteralPath $pidFile -TotalCount 1 -ErrorAction Stop
    if (-not $lines) { return $false }
    $first = ([string]$lines).Trim()
    if (-not ($first -as [int])) { return $false }
    $pgPid = [int]$first
    $alive = Get-Process -Id $pgPid -ErrorAction SilentlyContinue
    if ($null -eq $alive) { return $false }
    $info = Get-ProcessCommandStrings $pgPid
    if ($null -eq $info) { return $false }
    if (-not (Test-NormalizedPathMatch $info.Exe $info.Cmd $resolvedRoot) -and
        -not (Test-NormalizedPathMatch $info.Exe $info.Cmd (Get-DatabasePath $resolvedRoot))) { return $false }
    return ($info.Exe -match '(?i)postgres|postmaster') -or ($info.Cmd -match '(?i)postgres|postmaster')
  } catch {
    return $false
  }
}

function Test-AnyPostmasterAlive([string]$resolvedRoot) {
  return (Test-PostmasterAlive (Join-Path $resolvedRoot 'save\database') $resolvedRoot) -or (Test-PostmasterAlive (Join-Path $resolvedRoot 'save\db') $resolvedRoot)
}

function Get-HnmoPlayableRealmPidFiles([string]$resolvedRoot) {
  $pidFiles = New-Object System.Collections.Generic.List[string]
  # Stop Arena first (depends on S6 + S9), then Classic, S9, and split S6 before Shared Host.
  foreach ($pidRel in @('save\server-arena.pid', 'save\server-classic.pid', 'save\server-s9.pid', 'save\server-s6.pid')) {
    $candidate = Join-Path $resolvedRoot $pidRel
    if ((Test-Path $candidate) -and -not $pidFiles.Contains($candidate)) {
      $pidFiles.Add($candidate)
    }
  }
  $saveRoot = Join-Path $resolvedRoot 'save'
  if (Test-Path $saveRoot) {
    foreach ($f in (Get-ChildItem -LiteralPath $saveRoot -Filter 'server-*.pid' -File -ErrorAction SilentlyContinue)) {
      if ($f.Name -ieq 'server-shared.pid') { continue }
      if (-not $pidFiles.Contains($f.FullName)) {
        $pidFiles.Add($f.FullName)
      }
    }
  }
  return $pidFiles
}

function Get-HnmoSharedHostPidFiles([string]$resolvedRoot) {
  $pidFiles = New-Object System.Collections.Generic.List[string]
  foreach ($pidRel in @('save\server-shared.pid', 'save\server.pid')) {
    $candidate = Join-Path $resolvedRoot $pidRel
    if ((Test-Path $candidate) -and -not $pidFiles.Contains($candidate)) {
      $pidFiles.Add($candidate)
    }
  }
  return $pidFiles
}

function Get-HnmoRealmPidFiles([string]$resolvedRoot) {
  $pidFiles = New-Object System.Collections.Generic.List[string]
  foreach ($f in (Get-HnmoPlayableRealmPidFiles $resolvedRoot)) {
    if (-not $pidFiles.Contains($f)) { $pidFiles.Add($f) }
  }
  foreach ($f in (Get-HnmoSharedHostPidFiles $resolvedRoot)) {
    if (-not $pidFiles.Contains($f)) { $pidFiles.Add($f) }
  }
  return $pidFiles
}

function Test-AnyHnmoRealmAlive([string]$resolvedRoot) {
  foreach ($pidFile in (Get-HnmoRealmPidFiles $resolvedRoot)) {
    try {
      $parts = (Get-Content $pidFile -Raw).Trim() -split '\s+'
      if ($parts.Length -ge 1 -and ($parts[0] -as [int])) {
        $targetPid = [int]$parts[0]
        $alive = Get-Process -Id $targetPid -ErrorAction SilentlyContinue
        if ($null -ne $alive -and (Test-HnmoOwnedProcess $targetPid $resolvedRoot)) {
          return $true
        }
      }
    } catch { }
  }
  return $false
}

function Stop-HnmoTree([System.Diagnostics.Process]$proc, [int]$wp, [switch]$Force, [int]$WaitSeconds = 0, [switch]$NoPrompts) {
  $resolvedRoot = $root
  $uri = "http://127.0.0.1:$wp/api/control/shutdown"
  # The control API needs the host secret HNMO writes to the save folder at each start.
  $headers = @{}
  $tokenFile = Join-Path $resolvedRoot 'save\host-setup.token'
  if (Test-Path $tokenFile) { try { $headers['X-HNMO-Host-Token'] = (Get-Content $tokenFile -Raw).Trim() } catch { } }

  $httpTimeoutMs = 30000
  if (($env:HNMO_TRAY_HTTP_TIMEOUT_MS -as [int]) -and [int]$env:HNMO_TRAY_HTTP_TIMEOUT_MS -gt 0) {
    $httpTimeoutMs = [int]$env:HNMO_TRAY_HTTP_TIMEOUT_MS
  }
  if ($WaitSeconds -le 0) {
    $WaitSeconds = if (($env:HNMO_TRAY_WAIT_SECONDS -as [int]) -and [int]$env:HNMO_TRAY_WAIT_SECONDS -gt 0) { [int]$env:HNMO_TRAY_WAIT_SECONDS } else { 600 }
  }
  $pollMs = 500
  if (($env:HNMO_TRAY_POLL_INTERVAL_MS -as [int]) -and [int]$env:HNMO_TRAY_POLL_INTERVAL_MS -gt 0) {
    $pollMs = [int]$env:HNMO_TRAY_POLL_INTERVAL_MS
  }

  $statusCode = 0
  $body = ''
  $timedOut = $false
  $connectError = $null
  try {
    $req = [System.Net.HttpWebRequest]::Create($uri)
    $req.Method = 'POST'
    $req.Timeout = $httpTimeoutMs
    $req.ReadWriteTimeout = $httpTimeoutMs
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
    } else {
      $connectError = $we.Message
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
  } catch {
    $connectError = $_.Exception.Message
  }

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
    if (-not $NoPrompts) { Show-TrayWarning $enMsg $viMsg }
    return [pscustomobject]@{ Ok = $false; HttpStatus = $statusCode; Aborted = $true; Forced = $false; NeedsForceConfirm = $false; WarningEn = $enMsg; WarningVi = $viMsg; Message = $(if ($detail) { $detail } else { $enMsg }) }
  }

  $cleanStop = $false
  $statusFailure = $null
  if ($statusCode -eq 200 -or $timedOut) {
    $statusUri = "http://127.0.0.1:$wp/api/control/status"
    $deadline = [DateTime]::UtcNow.AddSeconds($WaitSeconds)
    do {
      try {
        $sReq = [System.Net.HttpWebRequest]::Create($statusUri)
        $sReq.Method = 'GET'
        $sReq.Timeout = 3000
        $sReq.Proxy = $null
        foreach ($k in $headers.Keys) { $sReq.Headers[$k] = $headers[$k] }
        $sResp = $sReq.GetResponse()
        try {
          $sr = New-Object System.IO.StreamReader($sResp.GetResponseStream(), [System.Text.Encoding]::UTF8)
          $sBody = $sr.ReadToEnd()
          $sr.Dispose()
          if (-not [string]::IsNullOrWhiteSpace($sBody)) {
            $sJson = $sBody | ConvertFrom-Json
            if ($null -ne $sJson.lastShutdown -and $sJson.lastShutdown.completed -eq $true -and $sJson.lastShutdown.ok -eq $false) {
              $statusFailure = if ($vi -and $sJson.lastShutdown.summaryVi) { [string]$sJson.lastShutdown.summaryVi } elseif ($sJson.lastShutdown.summaryEn) { [string]$sJson.lastShutdown.summaryEn } else { 'Shutdown reported a failure.' }
              break
            }
          }
        } finally {
          $sResp.Dispose()
        }
      } catch { }

      $procExited = ($null -eq $proc -or $proc.HasExited)
      $pgRunning = Test-AnyPostmasterAlive $resolvedRoot
      $realmAlive = Test-AnyHnmoRealmAlive $resolvedRoot
      if ($procExited -and -not $pgRunning -and -not $realmAlive) {
        $cleanStop = $true
        break
      }
      if ([DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds $pollMs
      }
    } while ([DateTime]::UtcNow -lt $deadline)
  }

  $pidFiles = Get-HnmoRealmPidFiles $resolvedRoot
  if ($cleanStop -and -not $statusFailure) {
    foreach ($serverPidFile in $pidFiles) {
      Remove-Item $serverPidFile -Force -ErrorAction SilentlyContinue
    }
    return [pscustomobject]@{ Ok = $true; HttpStatus = $statusCode; Aborted = $false; Forced = $false; NeedsForceConfirm = $false; WarningEn = $null; WarningVi = $null; Message = $null }
  }

  if ($statusFailure) {
    $enWarn = "HNMO shutdown failed: $statusFailure"
    $viWarn = "Tắt HNMO thất bại: $statusFailure"
    if (-not $NoPrompts) { Show-TrayWarning $enWarn $viWarn }
    return [pscustomobject]@{ Ok = $false; HttpStatus = $statusCode; Aborted = $true; Forced = $false; NeedsForceConfirm = $false; WarningEn = $enWarn; WarningVi = $viWarn; Message = $statusFailure }
  }

  $reasonEn = if ($timedOut) {
    "Shutdown timed out after ${httpTimeoutMs}ms and HNMO was still running after ${WaitSeconds}s"
  } elseif ($statusCode -ne 0 -and $statusCode -ne 200) {
    if ($detail) { "Control API returned HTTP ${statusCode}: $detail" } else { "Control API returned HTTP ${statusCode}" }
  } elseif ($connectError) {
    "Control API was unreachable ($connectError)"
  } else {
    "HNMO did not finish exiting within ${WaitSeconds}s"
  }
  $reasonVi = if ($timedOut) {
    "Yêu cầu tắt quá thời gian và HNMO vẫn đang chạy sau ${WaitSeconds} giây"
  } elseif ($statusCode -ne 0 -and $statusCode -ne 200) {
    "Cổng điều khiển trả về HTTP ${statusCode}"
  } elseif ($connectError) {
    "Không thể kết nối cổng điều khiển ($connectError)"
  } else {
    "HNMO chưa dừng hoàn tất sau ${WaitSeconds} giây"
  }

  $allowForce = [bool]$Force
  if (-not $allowForce) {
    if ($NoPrompts) {
      return [pscustomobject]@{ Ok = $false; HttpStatus = $statusCode; Aborted = $true; Forced = $false; NeedsForceConfirm = $true; WarningEn = $reasonEn; WarningVi = $reasonVi; Message = $(if ($vi) { $reasonVi } else { $reasonEn }) }
    }
    if ($env:HNMO_TRAY_HEADLESS -ne '1') {
      $forcePrompt = [System.Windows.Forms.MessageBox]::Show(
        (T "$reasonEn. Force-close HNMO processes now? (Unsaved player progress may be lost.)" "$reasonVi. Buộc đóng các tiến trình HNMO ngay bây giờ? (Tiến trình chưa lưu có thể bị mất.)"),
        'HNMO',
        'YesNo',
        'Warning'
      )
      $allowForce = ($forcePrompt -eq 'Yes')
    } else {
      Show-TrayWarning "$reasonEn. Automatic force-kill is disabled; pass -Force or confirm interactively if confirmed stalled." "$reasonVi. Không tự buộc tắt để bảo vệ dữ liệu; xác nhận thủ công nếu bị treo."
    }
    if (-not $allowForce) {
      return [pscustomobject]@{ Ok = $false; HttpStatus = $statusCode; Aborted = $true; Forced = $false; NeedsForceConfirm = $false; WarningEn = $reasonEn; WarningVi = $reasonVi; Message = $(if ($vi) { $reasonVi } else { $reasonEn }) }
    }
  }

  $errors = New-Object System.Collections.Generic.List[string]
  if ($timedOut) {
    $errors.Add('Shutdown request timed out; explicit force cleanup ran.')
  }

  # Stop playable realms cleanly BEFORE stopping Shared Host / launcher / PostgreSQL.
  $playablePidFiles = Get-HnmoPlayableRealmPidFiles $resolvedRoot
  $sharedPidFiles = Get-HnmoSharedHostPidFiles $resolvedRoot
  foreach ($serverPidFile in ($playablePidFiles + $sharedPidFiles)) {
    if (Test-Path $serverPidFile) {
      try {
        $parts = (Get-Content $serverPidFile -Raw).Trim() -split '\s+'
        $stillAlive = $false
        if ($parts.Length -ge 1 -and ($parts[0] -as [int])) {
          $targetPid = [int]$parts[0]
          $aliveProc = Get-Process -Id $targetPid -ErrorAction SilentlyContinue
          if ($null -ne $aliveProc) {
            if (Test-HnmoOwnedProcess $targetPid $resolvedRoot) {
              Stop-Process -Id $targetPid -Force -ErrorAction SilentlyContinue
              try { $null = $aliveProc.WaitForExit(1500) } catch { }
              $aliveProc = Get-Process -Id $targetPid -ErrorAction SilentlyContinue
              if ($null -ne $aliveProc) {
                $stillAlive = $true
                $errors.Add("Process $targetPid ($serverPidFile) stayed running.")
              }
            } else {
              # Preserve live PID file whenever ownership cannot be positively verified (e.g., elevated or external process).
              $stillAlive = $true
              $errors.Add("Live PID $targetPid ($serverPidFile) could not be verified under $resolvedRoot (unrelated or unreadable/elevated process); preserved $serverPidFile without stopping it.")
            }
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

  if ($null -ne $proc -and -not $proc.HasExited) {
    if (Test-HnmoOwnedProcess $proc.Id $resolvedRoot) {
      try { & taskkill.exe /F /T /PID $proc.Id 2>$null | Out-Null } catch { }
      try { if (-not $proc.HasExited) { $proc.Kill() } } catch { }
    } else {
      $errors.Add("Live launcher PID $($proc.Id) could not be verified under $resolvedRoot (unrelated or unreadable/elevated process); preserved without stopping it.")
    }
  }

  $pgCtl = @('postgres\win-x64\bin\pg_ctl.exe', 'postgres\bin\pg_ctl.exe') |
    ForEach-Object { Join-Path $resolvedRoot $_ } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1
  foreach ($dbRel in @('save\database', 'save\db')) {
    $dbDir = Join-Path $resolvedRoot $dbRel
    $pmPidFile = Join-Path $dbDir 'postmaster.pid'
    if (-not (Test-Path $pmPidFile)) { continue }
    if (-not (Test-PostmasterAlive $dbDir $resolvedRoot)) {
      # Preserve postmaster.pid if its PID belongs to an unrelated/unverified live process; remove only if truly dead/stale.
      $pmAliveOther = $false
      try {
        $firstLine = (Get-Content -LiteralPath $pmPidFile -TotalCount 1 -ErrorAction SilentlyContinue)
        if ($firstLine -and ($firstLine.Trim() -as [int])) {
          if ($null -ne (Get-Process -Id ([int]$firstLine.Trim()) -ErrorAction SilentlyContinue)) {
            $pmAliveOther = $true
            $errors.Add("Live PID $($firstLine.Trim()) in $dbRel\postmaster.pid could not be verified as HNMO postgres; preserved postmaster.pid.")
          }
        }
      } catch { }
      if (-not $pmAliveOther) {
        Remove-Item $pmPidFile -Force -ErrorAction SilentlyContinue
      }
      continue
    }
    if ($pgCtl) {
      try {
        # From inside the folder: PostgreSQL can't read every letter of its path.
        Push-Location -LiteralPath $dbDir
        try {
          $pgOut = (& $pgCtl stop -D . -m fast -w -t 300 2>&1) -join "`n"
          $pgRc = $LASTEXITCODE
        } finally {
          Pop-Location
        }
        if ($pgRc -ne 0 -or (Test-Path $pmPidFile)) {
          $errors.Add("pg_ctl stop failed (exit $pgRc) for $dbRel`: $pgOut")
        }
      } catch {
        $errors.Add("pg_ctl stop failed for $dbRel`: $($_.Exception.Message)")
      }
    } else {
      $errors.Add("PostgreSQL in $dbRel is still running and pg_ctl.exe was not found.")
    }
  }

  if ($errors.Count -gt 0) {
    $combined = $errors -join ' '
    $enWarn = "HNMO did not stop cleanly: $combined"
    $viWarn = "HNMO tắt chưa hoàn tất: $combined"
    if (-not $NoPrompts) { Show-TrayWarning $enWarn $viWarn }
    return [pscustomobject]@{ Ok = $false; HttpStatus = $statusCode; Aborted = $false; Forced = $true; NeedsForceConfirm = $false; WarningEn = $enWarn; WarningVi = $viWarn; Message = $combined }
  }

  return [pscustomobject]@{ Ok = $true; HttpStatus = $statusCode; Aborted = $false; Forced = $true; NeedsForceConfirm = $false; WarningEn = $null; WarningVi = $null; Message = $null }
}

function Start-StopHnmoAsync([string]$scriptPath, [string]$resolvedRoot, [int]$procId, [int]$wp, [switch]$Force) {
  $rs = [System.Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace()
  $rs.Open()
  $ps = [System.Management.Automation.PowerShell]::Create()
  $ps.Runspace = $rs
  $null = $ps.AddScript({
    param($pathArg, $rootDirArg, $targetProcId, $portArg, $forceArg)
    . $pathArg -SkipUiLoop
    $script:root = $rootDirArg
    $p = $null
    if ($targetProcId -gt 0) {
      try { $p = [System.Diagnostics.Process]::GetProcessById($targetProcId) } catch { }
    }
    Stop-HnmoTree $p $portArg -Force:$forceArg -NoPrompts
  }).AddArgument($scriptPath).AddArgument($resolvedRoot).AddArgument($procId).AddArgument($wp).AddArgument([bool]$Force)
  $async = $ps.BeginInvoke()
  return [pscustomobject]@{ Runspace = $rs; PowerShell = $ps; AsyncResult = $async }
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
$icon.Text = if ($ports.IsZeroSeasonSharedHost) { T 'HNMO Shared Host (0 playable seasons)' 'HNMO Chương trình chung (0 season khả dụng)' } else { 'HNMO' }
$menu = New-Object System.Windows.Forms.ContextMenuStrip
$script:stopping = $false
$script:stopMenuItem = $null
function Open-Url([string]$url) { Start-Process $url }
function Start-TrayStopWorker([bool]$useForce, [int]$portArg) {
  $worker = Start-StopHnmoAsync $script:TrayScriptPath $root $process.Id $portArg -Force:$useForce
  $stopTimer = New-Object System.Windows.Forms.Timer
  $stopTimer.Interval = 200
  $stopTimer.add_Tick({
    if (-not $worker.AsyncResult.IsCompleted) { return }
    $stopTimer.Stop()
    $stopTimer.Dispose()
    $stopOutcome = $null
    try {
      $results = $worker.PowerShell.EndInvoke($worker.AsyncResult)
      if ($results -and $results.Count -gt 0) {
        $stopOutcome = $results[$results.Count - 1]
      }
    } catch {
      $msg = $_.Exception.Message
      $stopOutcome = [pscustomobject]@{ Ok = $false; Aborted = $true; Forced = $useForce; NeedsForceConfirm = $false; WarningEn = $msg; WarningVi = $msg; Message = $msg }
    } finally {
      $worker.PowerShell.Dispose()
      $worker.Runspace.Dispose()
    }

    if ($stopOutcome -and $stopOutcome.NeedsForceConfirm) {
      $forcePrompt = [System.Windows.Forms.MessageBox]::Show(
        (T "$($stopOutcome.WarningEn). Force-close HNMO processes now? (Unsaved player progress may be lost.)" "$($stopOutcome.WarningVi). Buộc đóng các tiến trình HNMO ngay bây giờ? (Tiến trình chưa lưu có thể bị mất.)"),
        'HNMO',
        'YesNo',
        'Warning'
      )
      if ($forcePrompt -eq 'Yes') {
        Start-TrayStopWorker $true $portArg
        return
      }
      $script:stopping = $false
      if ($script:stopMenuItem) { $script:stopMenuItem.Enabled = $true }
      $curPorts = Get-Ports
      $icon.Text = if ($curPorts.IsZeroSeasonSharedHost) { T 'HNMO Shared Host (0 playable seasons)' 'HNMO Chương trình chung (0 season khả dụng)' } else { 'HNMO' }
      return
    }

    if ($stopOutcome -and (-not $stopOutcome.Ok) -and $stopOutcome.WarningEn) {
      Show-TrayWarning $stopOutcome.WarningEn $stopOutcome.WarningVi
    }

    if ($stopOutcome -and $stopOutcome.Aborted) {
      $script:stopping = $false
      if ($script:stopMenuItem) { $script:stopMenuItem.Enabled = $true }
      $curPorts = Get-Ports
      $icon.Text = if ($curPorts.IsZeroSeasonSharedHost) { T 'HNMO Shared Host (0 playable seasons)' 'HNMO Chương trình chung (0 season khả dụng)' } else { 'HNMO' }
    }
  }.GetNewClosure())
  $stopTimer.Start()
}
if ($ports.IsZeroSeasonSharedHost) {
  [void]$menu.Items.Add((T 'Open Shared Host Admin Panel' 'Mở trang quản trị Shared Host'), $null, { $p = (Get-Ports).Admin; Open-Url "http://localhost:$p/" })
  [void]$menu.Items.Add((T 'Configure seasons (Admin Panel)' 'Cấu hình các Season (Admin Panel)'), $null, { $p = (Get-Ports).Admin; Open-Url "http://localhost:$p/seasons" })
  [void]$menu.Items.Add((T 'Open web portal' 'Mở cổng web'), $null, { $p = (Get-Ports).Web; Open-Url "http://localhost:$p/" })
  [void]$menu.Items.Add((T 'Show the log' 'Xem nhật ký'), $null, { $p = (Get-Ports).Admin; Open-Url "http://localhost:$p/server-log" })
} else {
  [void]$menu.Items.Add((T 'Open the game' 'Mở game'), $null, { $p = (Get-Ports).Web; Open-Url "http://localhost:$p/" })
  [void]$menu.Items.Add((T 'Open the admin panel' 'Mở admin panel'), $null, { $p = (Get-Ports).Admin; Open-Url "http://localhost:$p/" })
  [void]$menu.Items.Add((T 'Show the log' 'Xem nhật ký'), $null, { $p = (Get-Ports).Admin; Open-Url "http://localhost:$p/server-log" })
}
[void]$menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
$stopLabel = if ($ports.IsZeroSeasonSharedHost) { T 'Stop Shared Host' 'Tắt Shared Host' } else { T 'Stop HNMO' 'Tắt HNMO' }
$script:stopMenuItem = $menu.Items.Add($stopLabel, $null, {
  if ($script:stopping) { return }
  $cur = Get-Ports
  $confirmText = if ($cur.IsZeroSeasonSharedHost) { T 'Stop the HNMO Shared Host?' 'Tắt HNMO Shared Host?' } else { T 'Stop the game for everyone?' 'Tắt game cho mọi người?' }
  $answer = [System.Windows.Forms.MessageBox]::Show($confirmText, 'HNMO', 'YesNo', 'Question')
  if ($answer -ne 'Yes') { return }
  $script:stopping = $true
  if ($script:stopMenuItem) { $script:stopMenuItem.Enabled = $false }
  $icon.Text = if ($cur.IsZeroSeasonSharedHost) { T 'Shared Host is stopping...' 'Shared Host đang tắt...' } else { T 'HNMO is stopping...' 'HNMO đang tắt...' }
  $p = $cur.Web
  Start-TrayStopWorker $false $p
})
$icon.ContextMenuStrip = $menu
$icon.add_DoubleClick({
  $p = Get-Ports
  if ($p.IsZeroSeasonSharedHost) {
    Open-Url "http://localhost:$($p.Admin)/"
  } else {
    Open-Url "http://localhost:$($p.Web)/"
  }
})
$icon.Visible = $true
$startBalloon = if ($ports.IsZeroSeasonSharedHost) {
  T 'HNMO Shared Host is starting (0 playable seasons). Right-click this icon to open the Shared Host Admin Panel and enable seasons.' 'HNMO Shared Host đang khởi động (0 season khả dụng). Bấm chuột phải vào biểu tượng này để mở trang quản trị Shared Host và bật season.'
} else {
  T 'HNMO is starting. Right-click this icon for the host window, admin panel, log or to stop.' 'HNMO đang khởi động. Bấm chuột phải vào biểu tượng này để mở cửa sổ host, admin, xem nhật ký hoặc tắt.'
}
$icon.ShowBalloonTip(5000, 'HNMO', $startBalloon, 'Info')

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
