# Pre-flight verification for HNMO VPS / gateway deployments on Windows hosts (EN / VI).
# Kiểm tra điều kiện trước khi triển khai HNMO trên VPS / gateway Windows (EN / VI).
# Checks TCP/UDP port availability or bindings, Windows Firewall rules, strict public IPv4 + DNS A/no-AAAA,
# TLS certificate expiry and hostname match, free disk space, backup writability/recency/realms (i273), and PostgreSQL.
# Exits 0 only when all required checks pass; exits 1 on check failure; exits 2 on invalid arguments.
[CmdletBinding(PositionalBinding = $false)]
param(
  [string] $Domain = '',
  [string] $ExpectedPublicIp = '',
  [string[]] $PublicTcpPorts = @('80', '443', '44406', '45901', '45902', '45903', '45904', '45905', '45906', '45980'),
  [string[]] $PublicUdpPorts = @(),
  [string[]] $InternalTcpPorts = @('8080', '8095', '8096', '8097', '55432', '30405', '30406', '31901', '31902', '31903', '31904', '31905', '31906', '31980'),
  [switch] $IncludeSeasonNinePorts,
  [switch] $IncludeArenaPorts,
  [switch] $IncludeClassicPorts,
  [switch] $AllowBoundPorts,
  [switch] $AllowRunningPostgresPort,
  [string] $FirewallRulesJson = '',
  [switch] $SkipFirewallCheck,
  [string] $PublicIpOverride = '',
  [string] $DnsAOverride = '',
  [string] $DnsAaaaOverride = '',
  [switch] $SkipPublicIpCheck,
  [string] $CertFile = '',
  [string] $TlsHost = '',
  [int] $TlsPort = 443,
  [int] $MinCertDays = 14,
  [switch] $SkipTlsCheck,
  [switch] $AllowSelfSignedForTests,
  [string] $TargetPath = (Get-Location).Path,
  [double] $MinDiskGiB = 15,
  [string] $BackupDir = '',
  [switch] $SkipExistingBackupCheck,
  [int] $BackupMaxAgeHours = 48,
  [string[]] $ExpectedDatabases = @(),
  [switch] $VerifyBackupRealms,
  [string] $PostgresHost = '127.0.0.1',
  [int] $PostgresPort = 55432,
  [string] $PgIsReadyPath = '',
  [ValidateSet('Auto', 'PgIsReady', 'Tcp', 'Skip')]
  [string] $PostgresCheckMode = 'Auto',
  [switch] $Json,
  [string] $JsonOut = '',
  [switch] $Help
)

$ErrorActionPreference = 'Stop'

function Show-Usage {
  @"
Usage / Cách dùng: vps-preflight.ps1 [options]
  -Domain <host>                  Public DNS name / Tên miền công khai (checks A, no AAAA, TLS SAN/CN)
  -ExpectedPublicIp <ipv4>        Expected public IPv4 / IPv4 công khai kỳ vọng
  -PublicTcpPorts <csv>           Public inbound TCP ports / Danh sách cổng TCP mở công khai
  -PublicUdpPorts <csv>           Optional public UDP ports / Danh sách cổng UDP công khai (tùy chọn)
  -InternalTcpPorts <csv>         Internal loopback TCP ports / Cổng TCP nội bộ chỉ nghe loopback
  -IncludeSeasonNinePorts         Add Season 9 ports (+100) / Thêm cổng Season 9 (+100)
  -IncludeArenaPorts              Add Arena ports (+200) / Thêm cổng Arena (+200)
  -IncludeClassicPorts            Add Classic 0.97d ports (+300) / Thêm cổng Classic 0.97d (+300)
  -AllowBoundPorts                Allow ports in use / Cho phép cổng đang chạy (nhưng vẫn chặn nội bộ mở ngoài)
  -AllowRunningPostgresPort       Allow loopback PostgreSQL port / Cho phép cổng PostgreSQL trên loopback
  -FirewallRulesJson <file>       Fixture JSON for firewall rules / Tệp JSON quy tắc tường lửa (kiểm thử)
  -SkipFirewallCheck              Skip firewall check / Bỏ qua kiểm tra tường lửa
  -PublicIpOverride <ipv4>        Override public IPv4 / Ghi đè IPv4 công khai (kiểm thử)
  -DnsAOverride <csv>             Override DNS A records / Ghi đè bản ghi DNS A (kiểm thử)
  -DnsAaaaOverride <csv>          Override DNS AAAA records / Ghi đè bản ghi DNS AAAA (kiểm thử)
  -SkipPublicIpCheck              Skip public IP lookup / Bỏ qua bước hỏi IP công khai
  -CertFile <path>                Inspect local PEM cert / Kiểm tra tệp chứng chỉ PEM cục bộ
  -TlsHost <host>                 TLS host to dial / Máy chủ kiểm tra TLS
  -TlsPort <port>                 TLS port (default 443) / Cổng TLS (mặc định 443)
  -MinCertDays <days>             Minimum cert days left (default 14) / Số ngày chứng chỉ còn hiệu lực tối thiểu
  -SkipTlsCheck                   Skip TLS check / Bỏ qua kiểm tra chứng chỉ TLS
  -AllowSelfSignedForTests        Allow self-signed TLS (tests only) / Cho phép chứng chỉ tự ký khi kiểm thử
  -TargetPath <dir>               Install path for disk check / Thư mục cài đặt để kiểm tra ổ đĩa
  -MinDiskGiB <gib>               Minimum free disk GiB (default 15) / Dung lượng trống tối thiểu (GiB)
  -BackupDir <dir>                Backup folder / Thư mục sao lưu (mặc định <TargetPath>\save\backups)
  -SkipExistingBackupCheck        Check backup folder writable only / Chỉ kiểm tra quyền ghi thư mục sao lưu
  -BackupMaxAgeHours <hours>      Max backup age in hours (default 48) / Tuổi tối đa bản sao lưu (giờ)
  -ExpectedDatabases <csv>        Expected realm DBs (hnmo,hnmo_s9,hnmo_arena,hnmo_classic) / DB cụm cần có (i273)
  -VerifyBackupRealms             Require i273 combined backup DB sections / Bắt buộc kiểm tra DB cụm trong bản sao lưu gộp
  -PostgresHost <host>            PostgreSQL host / Máy chủ PostgreSQL (mặc định 127.0.0.1)
  -PostgresPort <port>            PostgreSQL port / Cổng PostgreSQL (mặc định 55432)
  -PgIsReadyPath <path>           Path to pg_isready / Đường dẫn pg_isready
  -PostgresCheckMode <Auto|PgIsReady|Tcp|Skip>  PostgreSQL check mode / Kiểu kiểm tra PostgreSQL
  -Json                           Print JSON report / Xuất báo cáo JSON ra stdout
  -JsonOut <file>                 Write JSON report to file / Ghi báo cáo JSON ra tệp
  -Help                           Show help (EN / VI) / Hiện hướng dẫn (EN / VI)

Exit codes / Mã thoát: 0 = pass / đạt, 1 = check failed / kiểm tra lỗi, 2 = invalid args / tham số sai.
"@
}

if ($Help) {
  Show-Usage
  exit 0
}

$results = [System.Collections.Generic.List[object]]::new()
$script:hasFailure = $false

function Add-CheckResult {
  param(
    [Parameter(Mandatory)] [string] $Name,
    [Parameter(Mandatory)] [ValidateSet('PASS', 'FAIL', 'WARN', 'SKIP')] [string] $Status,
    [Parameter(Mandatory)] [string] $Detail,
    [string] $DetailVi = '',
    [hashtable] $Data = @{}
  )

  if ($Status -eq 'FAIL') {
    $script:hasFailure = $true
  }

  $viText = if ([string]::IsNullOrWhiteSpace($DetailVi)) { $Detail } else { $DetailVi }
  $results.Add([ordered]@{
    name     = $Name
    status   = $Status
    detail   = $Detail
    detailVi = $viText
    data     = $Data
  }) | Out-Null

  if (-not $Json) {
    Write-Host ("[{0}] {1}: {2}" -f $Status, $Name, $Detail)
    Write-Host ("  [VI] {0}" -f $viText)
  }
}

function Test-StrictIPv4 {
  param([string] $RawText)

  if ([string]::IsNullOrWhiteSpace($RawText)) {
    return $null
  }

  $trimmed = $RawText.Trim()
  if ($trimmed.Length -gt 128) {
    return $null
  }

  [System.Net.IPAddress] $parsed = $null
  if ([System.Net.IPAddress]::TryParse($trimmed, [ref] $parsed) -and
      $parsed.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork) {
    return $parsed.ToString()
  }

  if ($trimmed.IndexOfAny([char[]]@('<', '>', '{', '}', '[', ']', "`r", "`n")) -ge 0 -or
      $trimmed.Contains('<!') -or
      $trimmed.Contains('::') -or
      $trimmed -match '(?:^|:)[0-9a-fA-F]{1,4}:[0-9a-fA-F]{1,4}|:[0-9a-fA-F]*\.') {
    return $null
  }

  $matches = [regex]::Matches($trimmed, '(?<![\d.])((?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\.){3}(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?![\d.])')
  if ($matches.Count -eq 1 -and
      [System.Net.IPAddress]::TryParse($matches[0].Value, [ref] $parsed) -and
      $parsed.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork) {
    return $parsed.ToString()
  }

  return $null
}

function Test-PortInSpec {
  param(
    [int] $Port,
    $PortSpec
  )

  if ($null -eq $PortSpec) { return $false }
  foreach ($entry in @($PortSpec)) {
    $text = ([string]$entry).Trim()
    if ([string]::IsNullOrEmpty($text) -or $text -ieq 'Any' -or $text -eq '*') {
      return $true
    }
    if ($text -match '^(\d+)-(\d+)$') {
      $lo = [int]$Matches[1]
      $hi = [int]$Matches[2]
      if ($Port -ge $lo -and $Port -le $hi) { return $true }
    } elseif ($text -match '^\d+$' -and [int]$text -eq $Port) {
      return $true
    }
  }
  return $false
}

function Test-RemoteAddressPermitsAny {
  param($RemoteAddresses)
  foreach ($entry in @($RemoteAddresses)) {
    $text = ([string]$entry).Trim()
    if ($text -ieq 'Any' -or $text -eq '*' -or $text -eq '0.0.0.0/0' -or $text -eq '::/0' -or $text -ieq 'Internet') {
      return $true
    }
  }
  return $false
}

function Test-CertHostnameMatch {
  param(
    [Parameter(Mandatory)] [System.Security.Cryptography.X509Certificates.X509Certificate2] $Certificate,
    [Parameter(Mandatory)] [string] $HostName
  )

  $target = $HostName.Trim().TrimEnd('.').ToLowerInvariant()
  $candidates = [System.Collections.Generic.List[string]]::new()

  $sanExt = $Certificate.Extensions | Where-Object { $_.Oid -and $_.Oid.Value -eq '2.5.29.17' } | Select-Object -First 1
  if ($sanExt) {
    $formatted = $sanExt.Format($true)
    foreach ($line in ($formatted -split "`r?`n")) {
      if ($line -match 'DNS Name\s*=\s*([^\s,]+)') {
        $candidates.Add($Matches[1].Trim().TrimEnd('.').ToLowerInvariant()) | Out-Null
      }
    }
  }

  if ($candidates.Count -eq 0 -and $Certificate.Subject -match '(?:^|,\s*)CN\s*=\s*([^,]+)') {
    $candidates.Add($Matches[1].Trim().Trim('"').TrimEnd('.').ToLowerInvariant()) | Out-Null
  }

  foreach ($pattern in $candidates) {
    if ($pattern -eq $target) {
      return @{ matched = $true; names = @($candidates) }
    }
    if ($pattern.StartsWith('*.')) {
      $suffix = $pattern.Substring(1) # ".example.com"
      if ($target.EndsWith($suffix, [System.StringComparison]::OrdinalIgnoreCase)) {
        $prefix = $target.Substring(0, $target.Length - $suffix.Length)
        if ($prefix.Length -gt 0 -and -not $prefix.Contains('.')) {
          return @{ matched = $true; names = @($candidates) }
        }
      }
    }
  }

  return @{ matched = $false; names = @($candidates) }
}

function ConvertTo-PortArray {
  param([string[]] $Items)

  $ports = [System.Collections.Generic.List[int]]::new()
  foreach ($item in @($Items)) {
    foreach ($tok in (([string]$item) -split '[,\s]+')) {
      $t = $tok.Trim()
      if ([string]::IsNullOrEmpty($t)) { continue }
      [int] $parsed = 0
      if (-not [int]::TryParse($t, [ref] $parsed) -or $parsed -lt 1 -or $parsed -gt 65535) {
        throw ("Invalid TCP/UDP port specification '{0}'. / Thông số cổng TCP/UDP không hợp lệ '{0}'." -f $t)
      }
      if (-not $ports.Contains($parsed)) {
        $ports.Add($parsed) | Out-Null
      }
    }
  }
  return ,$ports.ToArray()
}

function ConvertTo-DatabaseArray {
  param([string[]] $Items)

  $allowed = @('hnmo', 'hnmo_s9', 'hnmo_arena', 'hnmo_classic', 'classic')
  $dbs = [System.Collections.Generic.List[string]]::new()
  foreach ($item in @($Items)) {
    foreach ($tok in (([string]$item) -split '[,\s]+')) {
      $t = $tok.Trim().ToLowerInvariant()
      if ([string]::IsNullOrEmpty($t)) { continue }
      if ($allowed -notcontains $t) {
        throw ("Invalid database identifier '{0}'; expected one of: {1}. / Tên cơ sở dữ liệu không hợp lệ '{0}'; chỉ chấp nhận: {1}." -f $t, ($allowed -join ', '))
      }
      if (-not $dbs.Contains($t)) {
        $dbs.Add($t) | Out-Null
      }
    }
  }
  return ,$dbs.ToArray()
}

try {
  [int[]] $resolvedPublicTcpPorts = ConvertTo-PortArray $PublicTcpPorts
  [int[]] $resolvedPublicUdpPorts = ConvertTo-PortArray $PublicUdpPorts
  [int[]] $resolvedInternalTcpPorts = ConvertTo-PortArray $InternalTcpPorts
  [string[]] $explicitDatabases = ConvertTo-DatabaseArray $ExpectedDatabases
} catch {
  [Console]::Error.WriteLine($_.Exception.Message)
  exit 2
}

if ($IncludeSeasonNinePorts) {
  $resolvedPublicTcpPorts += @(44506, 46001, 46002, 46003, 46004, 46005, 46006, 46080)
  $resolvedInternalTcpPorts += @(30505, 30506, 32001, 32002, 32003, 32004, 32005, 32006, 32080)
}
if ($IncludeArenaPorts) {
  $resolvedPublicTcpPorts += @(44606, 46101, 46102, 46103, 46104, 46105, 46106, 46180)
  $resolvedInternalTcpPorts += @(30605, 30606, 32101, 32102, 32103, 32104, 32105, 32106, 32180)
}
if ($IncludeClassicPorts) {
  $resolvedPublicTcpPorts += @(44706, 46201, 46202, 46203, 46204, 46205, 46206, 46280)
  $resolvedInternalTcpPorts += @(8098, 30705, 30706, 32201, 32202, 32203, 32204, 32205, 32206, 32280)
}
[int[]] $PublicTcpPorts = @($resolvedPublicTcpPorts | Select-Object -Unique)
[int[]] $PublicUdpPorts = @($resolvedPublicUdpPorts | Select-Object -Unique)
[int[]] $InternalTcpPorts = @($resolvedInternalTcpPorts | Select-Object -Unique)

if ($explicitDatabases.Count -gt 0) {
  [string[]] $ExpectedRealmDatabases = $explicitDatabases
  $shouldEnforceBackupRealms = $true
} else {
  $derivedDbs = [System.Collections.Generic.List[string]]::new()
  $derivedDbs.Add('hnmo') | Out-Null
  if ($IncludeSeasonNinePorts) { $derivedDbs.Add('hnmo_s9') | Out-Null }
  if ($IncludeArenaPorts) { $derivedDbs.Add('hnmo_arena') | Out-Null }
  if ($IncludeClassicPorts) { $derivedDbs.Add('hnmo_classic') | Out-Null }
  [string[]] $ExpectedRealmDatabases = $derivedDbs.ToArray()
  $shouldEnforceBackupRealms = [bool]$VerifyBackupRealms
}

if (-not [string]::IsNullOrWhiteSpace($ExpectedPublicIp) -and -not (Test-StrictIPv4 $ExpectedPublicIp)) {
  [Console]::Error.WriteLine("Invalid ExpectedPublicIp '$ExpectedPublicIp': expected strict IPv4 literal. / ExpectedPublicIp không hợp lệ '$ExpectedPublicIp': cần địa chỉ IPv4 chuẩn.")
  exit 2
}
if ($TlsPort -lt 1 -or $TlsPort -gt 65535) {
  [Console]::Error.WriteLine("Invalid TlsPort '$TlsPort': expected 1..65535. / TlsPort không hợp lệ '$TlsPort': phải nằm trong 1..65535.")
  exit 2
}
if ($PostgresPort -lt 1 -or $PostgresPort -gt 65535) {
  [Console]::Error.WriteLine("Invalid PostgresPort '$PostgresPort': expected 1..65535. / PostgresPort không hợp lệ '$PostgresPort': phải nằm trong 1..65535.")
  exit 2
}
if ($MinCertDays -lt 0) {
  [Console]::Error.WriteLine("Invalid MinCertDays '$MinCertDays': expected >= 0. / MinCertDays không hợp lệ '$MinCertDays': phải >= 0.")
  exit 2
}
if ($BackupMaxAgeHours -lt 1) {
  [Console]::Error.WriteLine("Invalid BackupMaxAgeHours '$BackupMaxAgeHours': expected >= 1. / BackupMaxAgeHours không hợp lệ '$BackupMaxAgeHours': phải >= 1.")
  exit 2
}

if ([string]::IsNullOrWhiteSpace($BackupDir)) {
  $BackupDir = Join-Path $TargetPath 'save\backups'
}

# 1. Ports check (TCP & UDP)
try {
  $ipProps = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties()
  $tcpListeners = @($ipProps.GetActiveTcpListeners())
  $udpListeners = @($ipProps.GetActiveUdpListeners())

  $busyPublicTcp = @()
  foreach ($port in $PublicTcpPorts) {
    $hits = @($tcpListeners | Where-Object { $_.Port -eq $port })
    if ($hits.Count -gt 0) {
      $addrs = ($hits | ForEach-Object { $_.Address.ToString() } | Select-Object -Unique) -join ','
      $busyPublicTcp += ("{0}({1})" -f $port, $addrs)
    }
  }

  $busyPublicUdp = @()
  foreach ($port in $PublicUdpPorts) {
    $hits = @($udpListeners | Where-Object { $_.Port -eq $port })
    if ($hits.Count -gt 0) {
      $addrs = ($hits | ForEach-Object { $_.Address.ToString() } | Select-Object -Unique) -join ','
      $busyPublicUdp += ("{0}({1})" -f $port, $addrs)
    }
  }

  $allowLoopbackPg = $AllowRunningPostgresPort -or (
    $PostgresCheckMode -ne 'Skip' -and
    ($PostgresHost -eq '127.0.0.1' -or $PostgresHost -eq 'localhost' -or $PostgresHost -eq '::1')
  )
  $exposedInternalTcp = @()
  $busyInternalTcp = @()
  foreach ($port in $InternalTcpPorts) {
    $hits = @($tcpListeners | Where-Object { $_.Port -eq $port })
    foreach ($hit in $hits) {
      $addr = $hit.Address.ToString()
      if (-not [System.Net.IPAddress]::IsLoopback($hit.Address)) {
        $busyInternalTcp += ("{0}({1})" -f $port, $addr)
        $exposedInternalTcp += ("{0}({1})" -f $port, $addr)
      } elseif (-not ($allowLoopbackPg -and $port -eq $PostgresPort)) {
        $busyInternalTcp += ("{0}({1})" -f $port, $addr)
      }
    }
  }

  if ($exposedInternalTcp.Count -gt 0) {
    Add-CheckResult -Name 'ports' -Status 'FAIL' `
      -Detail ("Internal port(s) bound non-loopback: {0}" -f ($exposedInternalTcp -join ', ')) `
      -DetailVi ("Cổng nội bộ đang mở ra ngoài loopback: {0}" -f ($exposedInternalTcp -join ', ')) `
      -Data @{ exposedInternal = $exposedInternalTcp; busyPublicTcp = $busyPublicTcp; busyPublicUdp = $busyPublicUdp }
  } elseif (-not $AllowBoundPorts -and ($busyPublicTcp.Count -gt 0 -or $busyPublicUdp.Count -gt 0 -or $busyInternalTcp.Count -gt 0)) {
    $allBusy = @($busyPublicTcp + $busyPublicUdp + $busyInternalTcp) -join ', '
    Add-CheckResult -Name 'ports' -Status 'FAIL' `
      -Detail ("Port(s) already in use (pass -AllowBoundPorts if checking a running stack): {0}" -f $allBusy) `
      -DetailVi ("Cổng đang được sử dụng (thêm -AllowBoundPorts nếu đang kiểm tra hệ thống chạy): {0}" -f $allBusy) `
      -Data @{ busyPublicTcp = $busyPublicTcp; busyPublicUdp = $busyPublicUdp; busyInternalTcp = $busyInternalTcp }
  } else {
    Add-CheckResult -Name 'ports' -Status 'PASS' `
      -Detail ("Checked {0} public TCP, {1} public UDP, {2} internal TCP port(s); no non-loopback internal exposure" -f $PublicTcpPorts.Count, $PublicUdpPorts.Count, $InternalTcpPorts.Count) `
      -DetailVi ("Đã kiểm tra {0} cổng TCP công khai, {1} UDP công khai, {2} TCP nội bộ; không có cổng nội bộ mở ngoài loopback" -f $PublicTcpPorts.Count, $PublicUdpPorts.Count, $InternalTcpPorts.Count) `
      -Data @{ publicTcpCount = $PublicTcpPorts.Count; publicUdpCount = $PublicUdpPorts.Count; internalTcpCount = $InternalTcpPorts.Count; publicTcpPorts = $PublicTcpPorts; internalTcpPorts = $InternalTcpPorts }
  }
} catch {
  Add-CheckResult -Name 'ports' -Status 'FAIL' `
    -Detail ("Port inspection error: {0}" -f $_.Exception.Message) `
    -DetailVi ("Lỗi kiểm tra cổng: {0}" -f $_.Exception.Message)
}

# 2. Firewall check
if ($SkipFirewallCheck) {
  Add-CheckResult -Name 'firewall' -Status 'SKIP' `
    -Detail 'Skipped by -SkipFirewallCheck (ensure cloud security group enforces inbound rules).' `
    -DetailVi 'Đã bỏ qua bằng -SkipFirewallCheck (đảm bảo cloud firewall lọc kết nối vào).'
} else {
  try {
    $parsedRules = @()
    if (-not [string]::IsNullOrWhiteSpace($FirewallRulesJson)) {
      if (-not (Test-Path -LiteralPath $FirewallRulesJson -PathType Leaf)) {
        throw "FirewallRulesJson file not found: $FirewallRulesJson"
      }
      $rawJson = Get-Content -LiteralPath $FirewallRulesJson -Raw -Encoding UTF8 | ConvertFrom-Json
      foreach ($r in @($rawJson)) {
        $parsedRules += [pscustomobject]@{
          Name            = [string]$r.Name
          Enabled         = [bool]$r.Enabled
          Direction       = [string]$r.Direction
          Action          = [string]$r.Action
          Protocol        = [string]$r.Protocol
          LocalPorts      = @($r.LocalPorts)
          RemoteAddresses = @($r.RemoteAddresses)
        }
      }
    } else {
      $activeProfiles = @(Get-NetFirewallProfile -ErrorAction Stop | Where-Object { $_.Enabled -eq $true })
      if ($activeProfiles.Count -eq 0) {
        Add-CheckResult -Name 'firewall' -Status 'FAIL' -Detail 'All Windows Defender Firewall profiles are disabled.'
        $parsedRules = $null
      } else {
        $netRules = @(Get-NetFirewallRule -Enabled True -Direction Inbound -ErrorAction Stop)
        $portFilters = @{}
        $addrFilters = @{}
        if ($netRules.Count -gt 0) {
          foreach ($pf in @($netRules | Get-NetFirewallPortFilter -ErrorAction Stop)) {
            $portFilters[$pf.InstanceID] = $pf
          }
          foreach ($af in @($netRules | Get-NetFirewallAddressFilter -ErrorAction Stop)) {
            $addrFilters[$af.InstanceID] = $af
          }
        }
        foreach ($r in $netRules) {
          $pf = $portFilters[$r.InstanceID]
          $af = $addrFilters[$r.InstanceID]
          $parsedRules += [pscustomobject]@{
            Name            = [string]$r.DisplayName
            Enabled         = $true
            Direction       = 'Inbound'
            Action          = [string]$r.Action
            Protocol        = if ($pf) { [string]$pf.Protocol } else { 'Any' }
            LocalPorts      = if ($pf) { @($pf.LocalPort) } else { @('Any') }
            RemoteAddresses = if ($af) { @($af.RemoteAddress) } else { @('Any') }
          }
        }
      }
    }

    if ($null -ne $parsedRules) {
      $inboundRules = @($parsedRules | Where-Object { $_.Enabled -and $_.Direction -ieq 'Inbound' })
      $missingAllow = @()
      $blockedPublic = @()
      $exposedInternal = @()

      foreach ($port in $PublicTcpPorts) {
        $matching = @($inboundRules | Where-Object { ($_.Protocol -ieq 'TCP' -or $_.Protocol -ieq 'Any') -and (Test-PortInSpec -Port $port -PortSpec $_.LocalPorts) })
        if (@($matching | Where-Object { $_.Action -ieq 'Block' -and (Test-RemoteAddressPermitsAny $_.RemoteAddresses) }).Count -gt 0) {
          $blockedPublic += ("TCP/{0}" -f $port)
        } elseif (@($matching | Where-Object { $_.Action -ieq 'Allow' }).Count -eq 0) {
          $missingAllow += ("TCP/{0}" -f $port)
        }
      }

      foreach ($port in $PublicUdpPorts) {
        $matching = @($inboundRules | Where-Object { ($_.Protocol -ieq 'UDP' -or $_.Protocol -ieq 'Any') -and (Test-PortInSpec -Port $port -PortSpec $_.LocalPorts) })
        if (@($matching | Where-Object { $_.Action -ieq 'Block' -and (Test-RemoteAddressPermitsAny $_.RemoteAddresses) }).Count -gt 0) {
          $blockedPublic += ("UDP/{0}" -f $port)
        } elseif (@($matching | Where-Object { $_.Action -ieq 'Allow' }).Count -eq 0) {
          $missingAllow += ("UDP/{0}" -f $port)
        }
      }

      foreach ($port in $InternalTcpPorts) {
        $badRules = @($inboundRules | Where-Object {
          ($_.Protocol -ieq 'TCP' -or $_.Protocol -ieq 'Any') -and
          $_.Action -ieq 'Allow' -and
          (Test-PortInSpec -Port $port -PortSpec $_.LocalPorts) -and
          (Test-RemoteAddressPermitsAny $_.RemoteAddresses)
        })
        if ($badRules.Count -gt 0) {
          $exposedInternal += ("TCP/{0}" -f $port)
        }
      }

      if ($blockedPublic.Count -gt 0 -or $missingAllow.Count -gt 0 -or $exposedInternal.Count -gt 0) {
        $parts = @()
        if ($missingAllow.Count -gt 0) { $parts += ("missing Allow: {0}" -f ($missingAllow -join ',')) }
        if ($blockedPublic.Count -gt 0) { $parts += ("explicit Block: {0}" -f ($blockedPublic -join ',')) }
        if ($exposedInternal.Count -gt 0) { $parts += ("internal exposed to Any: {0}" -f ($exposedInternal -join ',')) }
        Add-CheckResult -Name 'firewall' -Status 'FAIL' -Detail ($parts -join '; ') `
          -DetailVi ("Tường lửa không đạt: {0}" -f ($parts -join '; ')) `
          -Data @{ missingAllow = $missingAllow; blockedPublic = $blockedPublic; exposedInternal = $exposedInternal }
      } else {
        Add-CheckResult -Name 'firewall' -Status 'PASS' `
          -Detail ("Inbound rules allow {0} TCP / {1} UDP public port(s) and keep {2} internal port(s) private" -f $PublicTcpPorts.Count, $PublicUdpPorts.Count, $InternalTcpPorts.Count) `
          -DetailVi ("Quy tắc tường lửa mở {0} cổng TCP / {1} UDP công khai và giữ riêng {2} cổng nội bộ" -f $PublicTcpPorts.Count, $PublicUdpPorts.Count, $InternalTcpPorts.Count)
      }
    }
  } catch {
    Add-CheckResult -Name 'firewall' -Status 'FAIL' `
      -Detail ("Firewall inspection error: {0}" -f $_.Exception.Message) `
      -DetailVi ("Lỗi kiểm tra tường lửa: {0}" -f $_.Exception.Message)
  }
}

# 3. Public IPv4 + DNS check
if ($SkipPublicIpCheck -and [string]::IsNullOrWhiteSpace($Domain)) {
  Add-CheckResult -Name 'public-ip-dns' -Status 'SKIP' `
    -Detail 'Skipped by -SkipPublicIpCheck with no -Domain specified.' `
    -DetailVi 'Đã bỏ qua bằng -SkipPublicIpCheck khi không chỉ định -Domain.'
} else {
  try {
    $resolvedPublicIp = $null
    $publicProvider = 'override'
    if (-not [string]::IsNullOrWhiteSpace($PublicIpOverride)) {
      $resolvedPublicIp = Test-StrictIPv4 $PublicIpOverride
      if (-not $resolvedPublicIp) {
        throw "PublicIpOverride '$PublicIpOverride' is not a strict IPv4 address."
      }
    } elseif (-not $SkipPublicIpCheck) {
      $providers = @('https://api.ipify.org/?format=text', 'https://ipv4.icanhazip.com/', 'https://checkip.amazonaws.com/')
      foreach ($url in $providers) {
        try {
          $body = Invoke-RestMethod -Uri $url -TimeoutSec 4 -UseBasicParsing
          $candidate = Test-StrictIPv4 ([string]$body)
          if ($candidate) {
            $resolvedPublicIp = $candidate
            $publicProvider = $url
            break
          }
        } catch {
          # Try next ordered IPv4 provider
        }
      }
      if (-not $resolvedPublicIp) {
        throw 'All external IPv4 discovery providers failed or returned non-IPv4 output.'
      }
    }

    if (-not [string]::IsNullOrWhiteSpace($ExpectedPublicIp) -and $resolvedPublicIp -and ($resolvedPublicIp -ne $ExpectedPublicIp)) {
      throw ("Resolved public IPv4 '{0}' (from {1}) does not match ExpectedPublicIp '{2}'." -f $resolvedPublicIp, $publicProvider, $ExpectedPublicIp)
    }

    $targetIp = if ($ExpectedPublicIp) { $ExpectedPublicIp } else { $resolvedPublicIp }

    if (-not [string]::IsNullOrWhiteSpace($Domain)) {
      $aRecords = @()
      $aaaaRecords = @()

      if (-not [string]::IsNullOrWhiteSpace($DnsAOverride) -or -not [string]::IsNullOrWhiteSpace($DnsAaaaOverride)) {
        if (-not [string]::IsNullOrWhiteSpace($DnsAOverride)) {
          $aRecords = @($DnsAOverride.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
        }
        if (-not [string]::IsNullOrWhiteSpace($DnsAaaaOverride)) {
          $aaaaRecords = @($DnsAaaaOverride.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
        }
      } else {
        $aRecords = @(Resolve-DnsName -Name $Domain -Type A -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress } | ForEach-Object { [string]$_.IPAddress })
        $aaaaRecords = @(Resolve-DnsName -Name $Domain -Type AAAA -ErrorAction SilentlyContinue | Where-Object { $_.IP6Address } | ForEach-Object { [string]$_.IP6Address })
      }

      if ($aRecords.Count -eq 0) {
        throw ("Domain '{0}' has no DNS A record." -f $Domain)
      }
      if ($aaaaRecords.Count -gt 0) {
        throw ("Domain '{0}' has AAAA record(s) ({1}); HNMO player listeners are IPv4-only." -f $Domain, ($aaaaRecords -join ','))
      }
      if ($targetIp -and ($aRecords -notcontains $targetIp)) {
        throw ("Domain '{0}' A record(s) [{1}] do not include public IPv4 '{2}'." -f $Domain, ($aRecords -join ','), $targetIp)
      }

      Add-CheckResult -Name 'public-ip-dns' -Status 'PASS' `
        -Detail ("Public IPv4={0} ({1}); DNS '{2}' A=[{3}], AAAA=none" -f $targetIp, $publicProvider, $Domain, ($aRecords -join ',')) `
        -DetailVi ("IPv4 công khai={0} ({1}); DNS '{2}' A=[{3}], không có AAAA" -f $targetIp, $publicProvider, $Domain, ($aRecords -join ',')) `
        -Data @{ publicIp = $targetIp; provider = $publicProvider; domain = $Domain; a = $aRecords }
    } else {
      Add-CheckResult -Name 'public-ip-dns' -Status 'PASS' `
        -Detail ("Public IPv4={0} ({1}); no -Domain provided" -f $targetIp, $publicProvider) `
        -DetailVi ("IPv4 công khai={0} ({1}); không truyền -Domain" -f $targetIp, $publicProvider) `
        -Data @{ publicIp = $targetIp; provider = $publicProvider }
    }
  } catch {
    Add-CheckResult -Name 'public-ip-dns' -Status 'FAIL' `
      -Detail $_.Exception.Message `
      -DetailVi ("Kiểm tra IP công khai / DNS thất bại: {0}" -f $_.Exception.Message)
  }
}

# 4. TLS certificate domain/expiry/CN check
if ($SkipTlsCheck) {
  Add-CheckResult -Name 'tls-cert' -Status 'SKIP' `
    -Detail 'Skipped by -SkipTlsCheck.' `
    -DetailVi 'Đã bỏ qua kiểm tra TLS bằng -SkipTlsCheck.'
} else {
  $certObj = $null
  $tcpClient = $null
  $sslStream = $null
  try {
    if (-not [string]::IsNullOrWhiteSpace($CertFile)) {
      if (-not (Test-Path -LiteralPath $CertFile -PathType Leaf)) {
        throw "Certificate file not found: $CertFile"
      }
      $certObj = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new((Resolve-Path -LiteralPath $CertFile).Path)
    } else {
      $connectHost = if (-not [string]::IsNullOrWhiteSpace($TlsHost)) { $TlsHost } else { $Domain }
      if ([string]::IsNullOrWhiteSpace($connectHost)) {
        throw 'Specify -Domain, -TlsHost, or -CertFile for TLS certificate verification (or -SkipTlsCheck).'
      }
      $sniName = if (-not [string]::IsNullOrWhiteSpace($Domain)) { $Domain } else { $connectHost }
      $tcpClient = [System.Net.Sockets.TcpClient]::new()
      $ar = $tcpClient.BeginConnect($connectHost, $TlsPort, $null, $null)
      if (-not $ar.AsyncWaitHandle.WaitOne(4000, $false)) {
        throw ("Timed out connecting to {0}:{1} for TLS check." -f $connectHost, $TlsPort)
      }
      $tcpClient.EndConnect($ar)
      $tlsValidationState = @{ Detail = ''; AllowSelfSigned = [bool]$AllowSelfSignedForTests }
      $callback = [System.Net.Security.RemoteCertificateValidationCallback]({
        param($sender, $certificate, $chain, $errors)
        if ($errors -eq [System.Net.Security.SslPolicyErrors]::None) {
          return $true
        }
        $statusText = ''
        if ($chain -and $chain.ChainStatus) {
          $statusText = (@($chain.ChainStatus | ForEach-Object { $_.Status.ToString() }) | Select-Object -Unique) -join ','
        }
        $tlsValidationState.Detail = if ([string]::IsNullOrWhiteSpace($statusText)) { $errors.ToString() } else { "{0} ({1})" -f $errors, $statusText }
        return $tlsValidationState.AllowSelfSigned
      }.GetNewClosure())
      $sslStream = [System.Net.Security.SslStream]::new($tcpClient.GetStream(), $false, $callback)
      try {
        $sslStream.AuthenticateAsClient($sniName)
      } catch {
        if (-not [string]::IsNullOrWhiteSpace($tlsValidationState.Detail)) {
          throw ("TLS trust validation failed for {0}:{1}: {2}" -f $connectHost, $TlsPort, $tlsValidationState.Detail)
        }
        throw
      }
      $certObj = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($sslStream.RemoteCertificate)
    }

    $nowUtc = [DateTime]::UtcNow
    $minValidUntil = $nowUtc.AddDays($MinCertDays)
    if ($certObj.NotBefore.ToUniversalTime() -gt $nowUtc) {
      throw ("Certificate is not valid yet (NotBefore={0:u})." -f $certObj.NotBefore.ToUniversalTime())
    }
    if ($certObj.NotAfter.ToUniversalTime() -lt $minValidUntil) {
      throw ("Certificate expires too soon ({0:u}; requires >= {1} day(s) remaining)." -f $certObj.NotAfter.ToUniversalTime(), $MinCertDays)
    }

    $namesDesc = $certObj.Subject
    if (-not [string]::IsNullOrWhiteSpace($Domain)) {
      $matchInfo = Test-CertHostnameMatch -Certificate $certObj -HostName $Domain
      if (-not $matchInfo.matched) {
        throw ("Certificate names [{0}] (Subject={1}) do not match domain '{2}'." -f ($matchInfo.names -join ', '), $certObj.Subject, $Domain)
      }
      $namesDesc = ($matchInfo.names -join ', ')
    }

    $daysLeft = [math]::Floor(($certObj.NotAfter.ToUniversalTime() - $nowUtc).TotalDays)
    Add-CheckResult -Name 'tls-cert' -Status 'PASS' `
      -Detail ("Valid until {0:u} ({1}d left); names=[{2}]" -f $certObj.NotAfter.ToUniversalTime(), $daysLeft, $namesDesc) `
      -DetailVi ("Chứng chỉ hợp lệ tới {0:u} (còn {1} ngày); tên=[{2}]" -f $certObj.NotAfter.ToUniversalTime(), $daysLeft, $namesDesc) `
      -Data @{ notAfterUtc = $certObj.NotAfter.ToUniversalTime().ToString('o'); daysRemaining = $daysLeft; subject = $certObj.Subject }
  } catch {
    Add-CheckResult -Name 'tls-cert' -Status 'FAIL' `
      -Detail $_.Exception.Message `
      -DetailVi ("Kiểm tra chứng chỉ TLS thất bại: {0}" -f $_.Exception.Message)
  } finally {
    if ($sslStream) { $sslStream.Dispose() }
    if ($tcpClient) { $tcpClient.Dispose() }
    if ($certObj) { $certObj.Dispose() }
  }
}

# 5. Free disk space check
try {
  $probePath = $TargetPath
  while (-not [string]::IsNullOrWhiteSpace($probePath) -and -not (Test-Path -LiteralPath $probePath)) {
    $probePath = Split-Path -Parent $probePath
  }
  if ([string]::IsNullOrWhiteSpace($probePath)) {
    $probePath = (Get-Location).Path
  }
  $resolvedTarget = (Resolve-Path -LiteralPath $probePath).Path
  $root = [System.IO.Path]::GetPathRoot($resolvedTarget)
  $drive = [System.IO.DriveInfo]::new($root)
  $freeGiB = [math]::Round(($drive.AvailableFreeSpace / 1GB), 2)
  if ($freeGiB -lt $MinDiskGiB) {
    Add-CheckResult -Name 'disk-space' -Status 'FAIL' `
      -Detail ("Free space on {0} is {1} GiB (< required {2} GiB)" -f $root, $freeGiB, $MinDiskGiB) `
      -DetailVi ("Dung lượng trống trên {0} là {1} GiB (thấp hơn mức tối thiểu {2} GiB)" -f $root, $freeGiB, $MinDiskGiB) `
      -Data @{ root = $root; freeGiB = $freeGiB; minGiB = $MinDiskGiB }
  } else {
    Add-CheckResult -Name 'disk-space' -Status 'PASS' `
      -Detail ("Free space on {0} is {1} GiB (>= {2} GiB)" -f $root, $freeGiB, $MinDiskGiB) `
      -DetailVi ("Dung lượng trống trên {0} là {1} GiB (>= {2} GiB)" -f $root, $freeGiB, $MinDiskGiB) `
      -Data @{ root = $root; freeGiB = $freeGiB; minGiB = $MinDiskGiB }
  }
} catch {
  Add-CheckResult -Name 'disk-space' -Status 'FAIL' `
    -Detail ("Disk check error: {0}" -f $_.Exception.Message) `
    -DetailVi ("Lỗi kiểm tra dung lượng ổ đĩa: {0}" -f $_.Exception.Message)
}

function Read-CombinedSqlSectionDatabases {
  param([System.IO.StreamReader] $Reader)

  $found = [System.Collections.Generic.List[string]]::new()
  $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
  $currentDb = $null
  while ($null -ne ($line = $Reader.ReadLine())) {
    if ($line.StartsWith('-- HNMO_DB_BEGIN ', [System.StringComparison]::Ordinal)) {
      if ($null -ne $currentDb) {
        throw ("Nested i273 database section while inside '{0}'." -f $currentDb)
      }
      $db = $line.Substring('-- HNMO_DB_BEGIN '.Length).Trim()
      if (-not $seen.Add($db)) {
        throw ("Duplicate i273 database section '{0}'." -f $db)
      }
      $currentDb = $db
      $found.Add($db) | Out-Null
    } elseif ($line.StartsWith('-- HNMO_DB_END ', [System.StringComparison]::Ordinal)) {
      $db = $line.Substring('-- HNMO_DB_END '.Length).Trim()
      if ($null -eq $currentDb -or -not [string]::Equals($currentDb, $db, [System.StringComparison]::Ordinal)) {
        throw ("Mismatched i273 database section footer '{0}'." -f $db)
      }
      $currentDb = $null
    }
  }
  if ($null -ne $currentDb) {
    throw ("Unterminated i273 database section '{0}'." -f $currentDb)
  }
  return ,$found.ToArray()
}

# 6. Backup directory writability + existing pre-deploy backup & i273 multi-realm verification
try {
  if (-not (Test-Path -LiteralPath $BackupDir -PathType Container)) {
    throw "Backup directory does not exist: $BackupDir"
  }

  $probeFile = Join-Path $BackupDir ('.hnmo-preflight-{0}.tmp' -f ([guid]::NewGuid().ToString('N')))
  Set-Content -LiteralPath $probeFile -Value 'ok' -Encoding ascii
  Remove-Item -LiteralPath $probeFile -Force

  if ($SkipExistingBackupCheck) {
    Add-CheckResult -Name 'backup' -Status 'PASS' `
      -Detail ("Backup directory writable ({0}); existing backup file check skipped (-SkipExistingBackupCheck)" -f $BackupDir) `
      -DetailVi ("Thư mục sao lưu ghi được ({0}); đã bỏ qua kiểm tra tệp sao lưu có sẵn" -f $BackupDir) `
      -Data @{ backupDir = $BackupDir; writable = $true; existingChecked = $false; expectedDatabases = $ExpectedRealmDatabases }
  } else {
    $cutoff = [DateTime]::UtcNow.AddHours(-$BackupMaxAgeHours)
    $backups = @(Get-ChildItem -LiteralPath $BackupDir -File | Where-Object {
      $_.Extension -in @('.zip', '.sql', '.dump', '.bak', '.tgz', '.gz') -and
      $_.Length -gt 0 -and
      $_.LastWriteTimeUtc -ge $cutoff
    } | Sort-Object LastWriteTimeUtc -Descending)

    if ($backups.Count -eq 0) {
      throw ("No non-empty pre-deploy backup (.zip/.sql/.dump/.bak/.tar.gz/.tgz/.gz) newer than {0}h found in '{1}'." -f $BackupMaxAgeHours, $BackupDir)
    }

    $latest = $backups[0]
    [string[]] $foundDatabases = @()
    $realmsVerified = $false
    $ext = $latest.Extension.ToLowerInvariant()
    if ($ext -eq '.sql') {
      $sr = [System.IO.StreamReader]::new($latest.FullName, [System.Text.Encoding]::UTF8)
      try {
        $foundDatabases = Read-CombinedSqlSectionDatabases -Reader $sr
      } finally {
        $sr.Dispose()
      }
    } elseif ($ext -eq '.zip') {
      Add-Type -AssemblyName System.IO.Compression.FileSystem
      $zip = [System.IO.Compression.ZipFile]::OpenRead($latest.FullName)
      try {
        $sqlEntry = $zip.Entries | Where-Object { $_.Name -like '*.sql' } | Select-Object -First 1
        if ($null -ne $sqlEntry) {
          $entryStream = $sqlEntry.Open()
          $sr = [System.IO.StreamReader]::new($entryStream, [System.Text.Encoding]::UTF8)
          try {
            $foundDatabases = Read-CombinedSqlSectionDatabases -Reader $sr
          } finally {
            $sr.Dispose()
          }
        }
      } finally {
        $zip.Dispose()
      }
    }

    if ($shouldEnforceBackupRealms -or $foundDatabases.Count -gt 0) {
      if ($foundDatabases.Count -eq 0) {
        throw ("Backup '{0}' has no i273 combined SQL realm markers (-- HNMO_DB_BEGIN <db>) covering [{1}]." -f $latest.Name, ($ExpectedRealmDatabases -join ', '))
      }
      $missingDbs = @($ExpectedRealmDatabases | Where-Object { $foundDatabases -notcontains $_ })
      if ($missingDbs.Count -gt 0) {
        throw ("Backup '{0}' is missing realm database(s): [{1}] (found: [{2}])." -f $latest.Name, ($missingDbs -join ', '), ($foundDatabases -join ', '))
      }
      $realmsVerified = $true
    }

    Add-CheckResult -Name 'backup' -Status 'PASS' `
      -Detail ("Backup directory writable; latest pre-deploy backup '{0}' ({1} bytes, {2:u}; realm DBs={3})" -f $latest.Name, $latest.Length, $latest.LastWriteTimeUtc, $(if ($realmsVerified) { $foundDatabases -join ',' } else { 'uninspected-format' })) `
      -DetailVi ("Thư mục sao lưu ghi được; bản sao lưu mới nhất '{0}' ({1} byte; DB cụm={2})" -f $latest.Name, $latest.Length, $(if ($realmsVerified) { $foundDatabases -join ',' } else { 'chưa quét phần SQL' })) `
      -Data @{ backupDir = $BackupDir; latestBackup = $latest.Name; latestBytes = $latest.Length; realmsVerified = $realmsVerified; expectedDatabases = $ExpectedRealmDatabases; foundDatabases = $foundDatabases }
  }
} catch {
  Add-CheckResult -Name 'backup' -Status 'FAIL' `
    -Detail $_.Exception.Message `
    -DetailVi ("Kiểm tra bản sao lưu thất bại: {0}" -f $_.Exception.Message)
}

# 7. PostgreSQL availability check
if ($PostgresCheckMode -eq 'Skip') {
  Add-CheckResult -Name 'postgres' -Status 'SKIP' `
    -Detail 'Skipped by -PostgresCheckMode Skip.' `
    -DetailVi 'Đã bỏ qua kiểm tra PostgreSQL bằng -PostgresCheckMode Skip.'
} else {
  try {
    $resolvedPgIsReady = $PgIsReadyPath
    if ([string]::IsNullOrWhiteSpace($resolvedPgIsReady)) {
      $bundled = Join-Path $TargetPath 'postgres\bin\pg_isready.exe'
      if (Test-Path -LiteralPath $bundled -PathType Leaf) {
        $resolvedPgIsReady = $bundled
      } else {
        $onPath = Get-Command pg_isready -ErrorAction SilentlyContinue
        if ($onPath) { $resolvedPgIsReady = $onPath.Source }
      }
    }

    if ($PostgresCheckMode -eq 'PgIsReady' -or ($PostgresCheckMode -eq 'Auto' -and -not [string]::IsNullOrWhiteSpace($resolvedPgIsReady))) {
      if ([string]::IsNullOrWhiteSpace($resolvedPgIsReady) -or -not (Test-Path -LiteralPath $resolvedPgIsReady -PathType Leaf)) {
        throw 'pg_isready executable not found.'
      }
      $pgOut = & $resolvedPgIsReady -h $PostgresHost -p $PostgresPort -t 3 2>&1
      if ($LASTEXITCODE -ne 0) {
        throw ("pg_isready failed (exit {0}) on {1}:{2}: {3}" -f $LASTEXITCODE, $PostgresHost, $PostgresPort, ($pgOut -join ' '))
      }
      Add-CheckResult -Name 'postgres' -Status 'PASS' `
        -Detail ("pg_isready accepting connections on {0}:{1}" -f $PostgresHost, $PostgresPort) `
        -DetailVi ("pg_isready đang nhận kết nối tại {0}:{1}" -f $PostgresHost, $PostgresPort) `
        -Data @{ host = $PostgresHost; port = $PostgresPort; method = 'pg_isready' }
    } else {
      $pgClient = [System.Net.Sockets.TcpClient]::new()
      try {
        $ar = $pgClient.BeginConnect($PostgresHost, $PostgresPort, $null, $null)
        if (-not $ar.AsyncWaitHandle.WaitOne(3000, $false)) {
          throw ("Timed out connecting to PostgreSQL on {0}:{1}" -f $PostgresHost, $PostgresPort)
        }
        $pgClient.EndConnect($ar)
      } finally {
        $pgClient.Dispose()
      }
      Add-CheckResult -Name 'postgres' -Status 'PASS' `
        -Detail ("PostgreSQL TCP endpoint reachable on {0}:{1}" -f $PostgresHost, $PostgresPort) `
        -DetailVi ("Kết nối TCP tới PostgreSQL thành công tại {0}:{1}" -f $PostgresHost, $PostgresPort) `
        -Data @{ host = $PostgresHost; port = $PostgresPort; method = 'tcp' }
    }
  } catch {
    Add-CheckResult -Name 'postgres' -Status 'FAIL' `
      -Detail $_.Exception.Message `
      -DetailVi ("Kiểm tra PostgreSQL thất bại: {0}" -f $_.Exception.Message)
  }
}

$summary = [ordered]@{
  ok                = (-not $script:hasFailure)
  os                = 'windows'
  timestampUtc      = [DateTime]::UtcNow.ToString('o')
  publicTcpPorts    = $PublicTcpPorts
  internalTcpPorts  = $InternalTcpPorts
  expectedDatabases = $ExpectedRealmDatabases
  checks            = $results
}

if (-not [string]::IsNullOrWhiteSpace($JsonOut)) {
  $parentDir = Split-Path -Parent $JsonOut
  if (-not [string]::IsNullOrWhiteSpace($parentDir) -and -not (Test-Path -LiteralPath $parentDir)) {
    New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
  }
  $summary | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $JsonOut -Encoding UTF8
}

if ($Json) {
  $summary | ConvertTo-Json -Depth 6
}

if ($script:hasFailure) {
  exit 1
}
exit 0
