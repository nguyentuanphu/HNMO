# Starts an unpacked HNMO folder on Windows the way a host does (double-click "Start HNMO.bat", through cmd) and waits
# until the game (8080), the admin panel (8095), the bundled database (55432) and the launcher's own start report are
# ready. Used by the package workflow for the portable folder and the per-OS win-x64 package (I7).
#   pwsh smoke-windows-folder.ps1 -Folder <...\HNMO> -Log <start.log>
param(
  [Parameter(Mandatory = $true)][string]$Folder,
  [Parameter(Mandatory = $true)][string]$Log
)
$ErrorActionPreference = 'Stop'

$folder = $Folder
$log = $Log
$pgIsReady = Join-Path $folder "postgres\bin\pg_isready.exe"
$pgVersion = Join-Path $folder "save\database\PG_VERSION"
$havePgIsReady = Test-Path -LiteralPath $pgIsReady -PathType Leaf
if (-not $havePgIsReady) { Write-Host "pg_isready.exe not in the package; using a TCP check on 55432" }

$PSNativeCommandUseErrorActionPreference = $false
$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$handler.UseProxy = $false
$handler.UseCookies = $false
$http = [System.Net.Http.HttpClient]::new($handler)
$http.Timeout = [TimeSpan]::FromSeconds(5)

function Get-ProbeResponse {
  [CmdletBinding()]
  param(
    [uri]$Uri,
    [hashtable]$Headers = @{},
    [switch]$ReadJson
  )

  try {
    $request = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::Get, $Uri)
    try {
      if ($null -ne $Headers) {
        foreach ($entry in $Headers.GetEnumerator()) {
          $null = $request.Headers.TryAddWithoutValidation([string]$entry.Key, [string]$entry.Value)
        }
      }
      $response = $http.SendAsync($request).GetAwaiter().GetResult()
    } finally {
      $request.Dispose()
    }
    try {
      $status = [int]$response.StatusCode
      $mediaType = $null
      if ($null -ne $response.Content.Headers.ContentType) { $mediaType = $response.Content.Headers.ContentType.MediaType }
      $target = $null
      if ($null -ne $response.Headers.Location) {
        $target = [uri]::new($Uri, $response.Headers.Location)
      }
      $location = if ($null -ne $target) {
        $target.GetLeftPart([System.UriPartial]::Path)
      } else { "-" }
      Write-Host "  $Uri HTTP $status type=$mediaType location=$location"
      $payload = $null
      if ($ReadJson -and $status -eq 200) {
        $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $payload = ConvertFrom-Json -InputObject $body -ErrorAction Stop
      }
      return [pscustomobject]@{
        Status = $status
        MediaType = $mediaType
        Target = $target
        Payload = $payload
      }
    } finally {
      $response.Dispose()
    }
  } catch {
    Write-Host "  $Uri probe error ($($_.Exception.GetBaseException().GetType().Name)): $($_.Exception.GetBaseException().Message)"
    return $null
  }
}

function Test-DatabaseTcp {
  $client = [System.Net.Sockets.TcpClient]::new()
  try {
    $task = $client.ConnectAsync("127.0.0.1", 55432)
    return $task.Wait(3000) -and $client.Connected
  } catch { return $false } finally { $client.Dispose() }
}

$ready = $false
$summary = "readiness probes did not complete"
$previousDeveloperHub = $env:HNMO_DEVELOPER_HUB
$env:HNMO_DEVELOPER_HUB = 'off'
try {
  $p = Start-Process -FilePath "cmd.exe" -ArgumentList "/d /s /c `"`"$folder\Start HNMO.bat`" > `"$log`" 2>&1`"" -WorkingDirectory $folder -PassThru
  $deadline = [DateTime]::UtcNow.AddMinutes(20)

  while ([DateTime]::UtcNow -lt $deadline) {
    Write-Host "Readiness attempt $([DateTime]::UtcNow.ToString('o'))"
    $game = Get-ProbeResponse "http://127.0.0.1:8080/index.html"
    $tokenPath = Join-Path $folder "save\host-setup.token"
    $summaryHeaders = @{}
    if (Test-Path -LiteralPath $tokenPath -PathType Leaf) {
      $summaryHeaders["X-HNMO-Host-Token"] = (Get-Content -LiteralPath $tokenPath -Raw).Trim()
    }
    $summaryProbe = Get-ProbeResponse "http://127.0.0.1:8080/api/control/host-window/summary" -Headers $summaryHeaders -ReadJson
    $panel = Get-ProbeResponse "http://127.0.0.1:8095/"

    $gameReady = $game.Status -eq 200 -and $game.MediaType -eq "text/html"
    $startup = if ($summaryProbe.Payload) { $summaryProbe.Payload.startup } else { $null }
    $launcherFailed = $startup -and ($startup.stage -eq "failed")
    $launcherReady = $startup -and ($startup.stage -in @("ready", "idle"))

    $adminReady = $panel.Status -eq 200 -and $panel.MediaType -eq "text/html"
    $target = $panel.Target
    if ($panel.Status -eq 302 -and $null -ne $target -and
        $target.Scheme -eq "http" -and $target.Host -eq "127.0.0.1" -and
        $target.Port -eq 8095 -and $target.AbsolutePath -ceq "/login" -and
        $target.UserInfo -eq "") {
      $login = Get-ProbeResponse "http://127.0.0.1:8095/login"
      $adminReady = $login.Status -eq 200 -and $login.MediaType -eq "text/html"
      Write-Host "  Expected login redirect, login page ready=$adminReady"
    }

    $major = if (Test-Path -LiteralPath $pgVersion -PathType Leaf) {
      (Get-Content -LiteralPath $pgVersion -Raw).Trim()
    } else { "missing" }
    if ($havePgIsReady) {
      $pgResult = & $pgIsReady -h 127.0.0.1 -p 55432 -U postgres -d postgres -t 3 2>&1
      $pgExit = $LASTEXITCODE
      $databaseReady = $pgExit -eq 0 -and $major -eq "16"
      Write-Host "  PostgreSQL exit=$pgExit PG_VERSION=$major output=$($pgResult -join ' ')"
    } else {
      $tcp = Test-DatabaseTcp
      $databaseReady = $tcp -and $major -eq "16"
      Write-Host "  PostgreSQL tcp=$tcp PG_VERSION=$major (no pg_isready)"
    }

    $summary = "web=$gameReady admin=$adminReady database=$databaseReady launcherReady=$launcherReady launcherFailed=$launcherFailed phase=$($startup.Phase)"
    Write-Host "  $summary"
    if ($launcherFailed) { throw "HNMO launcher reported startup failure. $summary" }

    if ($gameReady -and $adminReady -and $databaseReady -and $launcherReady) {
      $ready = $true
      break
    }
    Start-Sleep -Seconds 10
  }

  if (-not $ready) { throw "HNMO Windows readiness timed out. $summary" }
  Write-Host "HNMO Windows readiness PASS. $summary"
} finally {
  $env:HNMO_DEVELOPER_HUB = $previousDeveloperHub
  $http.Dispose()
  if ($null -ne $p) {
    $p.Refresh()
    if ($p.HasExited) { Write-Host "Start HNMO.bat exit=$($p.ExitCode)" }
  }
  if (Test-Path -LiteralPath $log -PathType Leaf) {
    Write-Host "--- start.log"
    Get-Content -LiteralPath $log -Tail 80 -ErrorAction Continue
  }
  if (-not $ready) {
    Get-ChildItem -LiteralPath "$folder\save\logs" -Filter "*.log" -File -ErrorAction SilentlyContinue |
      ForEach-Object {
        Write-Host "--- $($_.Name)"
        Get-Content -LiteralPath $_.FullName -Tail 80 -ErrorAction Continue
      }
  }
  Get-Process | Where-Object { $_.Path -like "$folder\*" } |
    Stop-Process -Force -ErrorAction SilentlyContinue
}
