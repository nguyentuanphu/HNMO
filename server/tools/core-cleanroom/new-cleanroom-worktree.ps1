#Requires -Version 5.1
<#
.SYNOPSIS
    Creates a clean-room git worktree using sparse-checkout (no-cone mode) and
    verifies that zero excluded files exist on disk after checkout.

.DESCRIPTION
    Implements the clean-room implementer isolation workflow described in
    server/tools/core-cleanroom/README.md. Uses git worktree add --no-checkout
    with per-worktree sparse-checkout in no-cone mode so the main repository
    and sibling worktrees are unaffected.

    Exit codes:
      0 - Worktree created and clean-room verification passed (zero leaks).
      1 - Invalid arguments, precondition failure, or git command error.
      2 - Clean-room verification FAILED (one or more excluded paths leaked).

.PARAMETER RepoPath
    Path to the existing HNMO repository or any linked worktree of it.

.PARAMETER DestinationPath
    Path where the new sparse worktree will be created. Must not already exist.

.PARAMETER BranchName
    New branch name to create in the worktree. Must not already exist.

.PARAMETER BaseRef
    Base commit, tag, or branch ref. Defaults to 'origin/main'.

.PARAMETER ExcludePaths
    One or more repo-relative paths or glob patterns to exclude from checkout
    (for example: 'server/src/Discord/**', 'server/src/GameLogic/Discord/**').
    Comma-separated values in a single string are also split for CLI callers.

.EXAMPLE
    .\new-cleanroom-worktree.ps1 `
        -RepoPath .\HNMO `
        -DestinationPath ..\HNMO-core-discord `
        -BranchName core/discord `
        -BaseRef origin/main `
        -ExcludePaths @(
            'server/src/Discord/**',
            'server/src/GameLogic/Discord/**',
            'server/tests/HNMO.Tests/Discord/**',
            'server/tests/HNMO.Tests/DiscordChatCommandPlugInTest.cs',
            'server/tests/HNMO.Tests/DiscordIsolationAndConcurrencyTests.cs'
        )
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$RepoPath,

    [Parameter(Mandatory = $true)]
    [string]$DestinationPath,

    [Parameter(Mandatory = $true)]
    [string]$BranchName,

    [Parameter(Mandatory = $false)]
    [string]$BaseRef = 'origin/main',

    [Parameter(Mandatory = $true)]
    [string[]]$ExcludePaths
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function ConvertTo-NativeArg {
    param([Parameter(Mandatory = $true)][AllowEmptyString()][string]$Value)
    if ($Value.Length -eq 0) {
        return '""'
    }
    if ($Value -notmatch '[\s"]') {
        return $Value
    }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('"')
    $backslashes = 0
    for ($i = 0; $i -lt $Value.Length; $i++) {
        $ch = $Value[$i]
        if ($ch -eq '\') {
            $backslashes++
        }
        elseif ($ch -eq '"') {
            [void]$sb.Append('\', ($backslashes * 2) + 1)
            [void]$sb.Append('"')
            $backslashes = 0
        }
        else {
            if ($backslashes -gt 0) {
                [void]$sb.Append('\', $backslashes)
                $backslashes = 0
            }
            [void]$sb.Append($ch)
        }
    }
    if ($backslashes -gt 0) {
        [void]$sb.Append('\', $backslashes * 2)
    }
    [void]$sb.Append('"')
    return $sb.ToString()
}

function Invoke-GitCapture {
    param(
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [AllowNull()][string]$StdinText = $null
    )
    $gitCmd = Get-Command git -CommandType Application -ErrorAction Stop | Select-Object -First 1
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $gitCmd.Source
    $psi.Arguments = (($Arguments | ForEach-Object { ConvertTo-NativeArg -Value $_ }) -join ' ')
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = ($null -ne $StdinText)
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    [void]$proc.Start()

    if ($null -ne $StdinText) {
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        $bytes = $utf8NoBom.GetBytes($StdinText)
        $proc.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
        $proc.StandardInput.BaseStream.Flush()
        $proc.StandardInput.BaseStream.Close()
    }

    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    $proc.WaitForExit()

    return [pscustomobject]@{
        ExitCode = $proc.ExitCode
        StdOut   = $outTask.GetAwaiter().GetResult()
        StdErr   = $errTask.GetAwaiter().GetResult()
    }
}

function Fail-Setup {
    param([Parameter(Mandatory = $true)][string]$Message)
    Write-Error -Message "ERROR: $Message" -ErrorAction Continue
    exit 1
}

function ConvertTo-NormalizedExclude {
    param([Parameter(Mandatory = $true)][string]$RawValue)
    if ($RawValue -match '[\r\n\0]') {
        Fail-Setup "Exclude path contains control characters: '$RawValue'"
    }
    $norm = $RawValue.Trim() -replace '\\', '/'
    while ($norm.StartsWith('./') -or $norm.StartsWith('/')) {
        if ($norm.StartsWith('./')) {
            $norm = $norm.Substring(2)
        }
        else {
            $norm = $norm.TrimStart('/')
        }
    }
    if ($norm.Length -eq 0 -or $norm -eq '.' -or $norm -eq '*' -or $norm -eq '**' -or $norm -eq '/**') {
        Fail-Setup "Refusing empty or repository-wiping exclude pattern: '$RawValue'"
    }
    $segments = $norm.Split('/')
    foreach ($seg in $segments) {
        if ($seg -eq '..') {
            Fail-Setup "Refusing parent-traversal segment '..' in exclude pattern: '$RawValue'"
        }
    }
    return $norm
}

function ConvertTo-GlobRegexBody {
    param([Parameter(Mandatory = $true)][string]$Glob)
    $sb = New-Object System.Text.StringBuilder
    $i = 0
    $len = $Glob.Length
    while ($i -lt $len) {
        $rest = $Glob.Substring($i)
        if ($rest.StartsWith('/**/')) {
            [void]$sb.Append('(?:/|/.*/)')
            $i += 4
            continue
        }
        if ($rest.StartsWith('**/')) {
            [void]$sb.Append('(?:.*/)?')
            $i += 3
            continue
        }
        if ($rest.StartsWith('**')) {
            [void]$sb.Append('.*')
            $i += 2
            continue
        }
        $ch = $Glob[$i]
        if ($ch -eq '*') {
            [void]$sb.Append('[^/]*')
            $i++
        }
        elseif ($ch -eq '?') {
            [void]$sb.Append('[^/]')
            $i++
        }
        elseif ($ch -eq '[') {
            $close = $Glob.IndexOf(']', $i + 1)
            if ($close -gt ($i + 1)) {
                $inner = $Glob.Substring($i + 1, $close - $i - 1)
                if ($inner.StartsWith('!')) {
                    $inner = '^' + $inner.Substring(1)
                }
                [void]$sb.Append('[')
                [void]$sb.Append($inner)
                [void]$sb.Append(']')
                $i = $close + 1
            }
            else {
                [void]$sb.Append('\[')
                $i++
            }
        }
        else {
            [void]$sb.Append([regex]::Escape([string]$ch))
            $i++
        }
    }
    return $sb.ToString()
}

function Test-HasWildcard {
    param([Parameter(Mandatory = $true)][string]$Text)
    return ($Text.IndexOfAny([char[]]@('*', '?', '[')) -ge 0)
}

function New-ExcludeRule {
    param(
        [Parameter(Mandatory = $true)][string]$Normalized,
        [Parameter(Mandatory = $true)][bool]$IgnoreCase,
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string]$BaseCommit
    )
    $isDirPattern = $false
    $base = $Normalized
    if ($Normalized.EndsWith('/**')) {
        $isDirPattern = $true
        $base = $Normalized.Substring(0, $Normalized.Length - 3).TrimEnd('/')
    }
    elseif ($Normalized.EndsWith('/')) {
        $isDirPattern = $true
        $base = $Normalized.TrimEnd('/')
    }

    if ($base.Length -eq 0 -or $base -eq '.' -or $base -eq '*' -or $base -eq '**') {
        Fail-Setup "Refusing repository-wiping exclude pattern: '$Normalized'"
    }

    $hasGlob = Test-HasWildcard -Text $base
    $patterns = New-Object System.Collections.Generic.List[string]
    if ($isDirPattern) {
        $patterns.Add("!/$base/")
        $patterns.Add("!/$base/**")
    }
    elseif (-not $hasGlob) {
        $typeRes = Invoke-GitCapture -Arguments @('-C', $RepoRoot, 'cat-file', '-t', "${BaseCommit}:$base")
        if ($typeRes.ExitCode -eq 0 -and $typeRes.StdOut.Trim() -eq 'tree') {
            $isDirPattern = $true
            $patterns.Add("!/$base/")
            $patterns.Add("!/$base/**")
        }
        else {
            $patterns.Add("!/$base")
        }
    }
    else {
        $patterns.Add("!/$base")
    }

    $body = ConvertTo-GlobRegexBody -Glob $base
    $opts = [System.Text.RegularExpressions.RegexOptions]::CultureInvariant
    if ($IgnoreCase) {
        $opts = $opts -bor [System.Text.RegularExpressions.RegexOptions]::IgnoreCase
    }
    $regex = New-Object System.Text.RegularExpressions.Regex("^${body}(?:/.*)?$", $opts)

    return [pscustomobject]@{
        Input         = $Normalized
        BasePath      = $base
        IsDirPattern  = $isDirPattern
        HasWildcard   = $hasGlob
        GitPatterns   = $patterns.ToArray()
        Regex         = $regex
        MatchedCount  = 0
    }
}

# --- Validate repository and paths ---
if ([string]::IsNullOrWhiteSpace($RepoPath)) {
    Fail-Setup 'RepoPath cannot be empty.'
}
if (-not (Test-Path -LiteralPath $RepoPath)) {
    Fail-Setup "RepoPath does not exist: $RepoPath"
}
$repoResolved = (Resolve-Path -LiteralPath $RepoPath).ProviderPath

$topRes = Invoke-GitCapture -Arguments @('-C', $repoResolved, 'rev-parse', '--show-toplevel')
if ($topRes.ExitCode -ne 0) {
    Fail-Setup "Not a git repository: $repoResolved ($($topRes.StdErr.Trim()))"
}
$repoRoot = ($topRes.StdOut.Trim() -replace '/', [System.IO.Path]::DirectorySeparatorChar)

if ([string]::IsNullOrWhiteSpace($DestinationPath)) {
    Fail-Setup 'DestinationPath cannot be empty.'
}
if ([System.IO.Path]::IsPathRooted($DestinationPath)) {
    $destFull = [System.IO.Path]::GetFullPath($DestinationPath)
}
else {
    $destFull = [System.IO.Path]::GetFullPath((Join-Path (Get-Location).ProviderPath $DestinationPath))
}
if (Test-Path -LiteralPath $destFull) {
    Fail-Setup "DestinationPath already exists: $destFull"
}

if ([string]::IsNullOrWhiteSpace($BranchName)) {
    Fail-Setup 'BranchName cannot be empty.'
}
$refCheck = Invoke-GitCapture -Arguments @('-C', $repoRoot, 'check-ref-format', '--branch', $BranchName)
if ($refCheck.ExitCode -ne 0) {
    Fail-Setup "Invalid branch name: '$BranchName' ($($refCheck.StdErr.Trim()))"
}
$branchExists = Invoke-GitCapture -Arguments @('-C', $repoRoot, 'show-ref', '--verify', '--quiet', "refs/heads/$BranchName")
if ($branchExists.ExitCode -eq 0) {
    Fail-Setup "Branch already exists: '$BranchName'"
}

if ([string]::IsNullOrWhiteSpace($BaseRef)) {
    Fail-Setup 'BaseRef cannot be empty.'
}
$baseRes = Invoke-GitCapture -Arguments @('-C', $repoRoot, 'rev-parse', '--verify', "$BaseRef^{commit}")
if ($baseRes.ExitCode -ne 0) {
    Fail-Setup "BaseRef does not resolve to a commit: '$BaseRef' ($($baseRes.StdErr.Trim()))"
}
$baseCommit = $baseRes.StdOut.Trim()
$shortSha = $baseCommit.Substring(0, [Math]::Min(12, $baseCommit.Length))

# Check git version >= 2.25 for sparse-checkout command support
$verRes = Invoke-GitCapture -Arguments @('--version')
if ($verRes.ExitCode -eq 0 -and $verRes.StdOut -match '(\d+)\.(\d+)') {
    $gitMajor = [int]$Matches[1]
    $gitMinor = [int]$Matches[2]
    if ($gitMajor -lt 2 -or ($gitMajor -eq 2 -and $gitMinor -lt 25)) {
        Fail-Setup "Git 2.25 or newer is required for git sparse-checkout (found: $($verRes.StdOut.Trim()))."
    }
}

# Normalize and deduplicate ExcludePaths (also splitting comma-separated entries)
$normalizedList = New-Object System.Collections.Generic.List[string]
$seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
foreach ($entry in $ExcludePaths) {
    if ($null -eq $entry) { continue }
    foreach ($piece in $entry.Split(',')) {
        $trimmed = $piece.Trim()
        if ($trimmed.Length -eq 0) { continue }
        $norm = ConvertTo-NormalizedExclude -RawValue $trimmed
        if ($seen.Add($norm)) {
            $normalizedList.Add($norm)
        }
    }
}
if ($normalizedList.Count -eq 0) {
    Fail-Setup 'ExcludePaths must contain at least one repo-relative path or pattern.'
}

# Detect case sensitivity matching git's core.ignorecase setting
$icRes = Invoke-GitCapture -Arguments @('-C', $repoRoot, 'config', '--get', 'core.ignorecase')
if ($icRes.ExitCode -eq 0) {
    $ignoreCase = ($icRes.StdOut.Trim().ToLowerInvariant() -eq 'true')
}
else {
    $ignoreCase = $true
}

$rules = New-Object System.Collections.Generic.List[object]
$sparseLines = New-Object System.Collections.Generic.List[string]
$sparseLines.Add('/*')
$seenSparse = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
[void]$seenSparse.Add('/*')
foreach ($norm in $normalizedList) {
    $rule = New-ExcludeRule -Normalized $norm -IgnoreCase $ignoreCase -RepoRoot $repoRoot -BaseCommit $baseCommit
    $rules.Add($rule)
    foreach ($pat in $rule.GitPatterns) {
        if ($seenSparse.Add($pat)) {
            $sparseLines.Add($pat)
        }
    }
}

# --- Create worktree with no-cone sparse-checkout ---
Write-Host "Creating clean-room worktree..."
$destParent = Split-Path -Parent $destFull
if (-not [string]::IsNullOrWhiteSpace($destParent) -and -not (Test-Path -LiteralPath $destParent)) {
    New-Item -ItemType Directory -Path $destParent -Force | Out-Null
}

$addRes = Invoke-GitCapture -Arguments @('-C', $repoRoot, 'worktree', 'add', '--no-checkout', '-b', $BranchName, $destFull, $baseCommit)
if ($addRes.ExitCode -ne 0) {
    Fail-Setup "git worktree add failed: $($addRes.StdErr.Trim())"
}

$initRes = Invoke-GitCapture -Arguments @('-C', $destFull, 'sparse-checkout', 'init', '--no-cone')
if ($initRes.ExitCode -ne 0) {
    Fail-Setup "git sparse-checkout init --no-cone failed: $($initRes.StdErr.Trim())"
}

$stdinPayload = ($sparseLines -join "`n") + "`n"
$setRes = Invoke-GitCapture -Arguments @('-C', $destFull, 'sparse-checkout', 'set', '--no-cone', '--stdin') -StdinText $stdinPayload
if ($setRes.ExitCode -ne 0) {
    Fail-Setup "git sparse-checkout set --no-cone --stdin failed: $($setRes.StdErr.Trim())"
}

$coRes = Invoke-GitCapture -Arguments @('-C', $destFull, 'checkout')
if ($coRes.ExitCode -ne 0) {
    Fail-Setup "git checkout failed: $($coRes.StdErr.Trim())"
}

# --- Post-checkout clean-room verification ---
$leaks = New-Object System.Collections.Generic.List[string]
$warnings = New-Object System.Collections.Generic.List[string]

$scEnabledRes = Invoke-GitCapture -Arguments @('-C', $destFull, 'config', '--worktree', '--get', 'core.sparseCheckout')
$scConeRes = Invoke-GitCapture -Arguments @('-C', $destFull, 'config', '--worktree', '--get', 'core.sparseCheckoutCone')
$scEnabled = $scEnabledRes.StdOut.Trim().ToLowerInvariant()
$scCone = $scConeRes.StdOut.Trim().ToLowerInvariant()
if ($scEnabled -ne 'true') {
    $leaks.Add("worktree config core.sparseCheckout is '$scEnabled' (expected 'true')")
}
if ($scCone -ne 'false') {
    $leaks.Add("worktree config core.sparseCheckoutCone is '$scCone' (expected 'false')")
}

$lsRes = Invoke-GitCapture -Arguments @('-C', $destFull, 'ls-files', '-t', '-z')
if ($lsRes.ExitCode -ne 0) {
    Fail-Setup "git ls-files -t -z failed: $($lsRes.StdErr.Trim())"
}

$totalTracked = 0
$checkedOutCount = 0
$skipWorktreeCount = 0

$entries = $lsRes.StdOut.Split([char]0)
foreach ($entry in $entries) {
    if ($entry.Length -lt 3) { continue }
    $tag = $entry.Substring(0, 1)
    $relPath = $entry.Substring(2)
    $totalTracked++
    if ($tag -eq 'S') {
        $skipWorktreeCount++
    }
    elseif ($tag -eq 'H') {
        $checkedOutCount++
    }

    $matchedRule = $false
    foreach ($rule in $rules) {
        if ($rule.Regex.IsMatch($relPath)) {
            $rule.MatchedCount++
            $matchedRule = $true
        }
    }

    if ($matchedRule) {
        if ($tag -ne 'S') {
            $leaks.Add("index tag '$tag' (expected 'S') for excluded path: $relPath")
        }
        $diskPath = Join-Path $destFull ($relPath -replace '/', [System.IO.Path]::DirectorySeparatorChar)
        if (Test-Path -LiteralPath $diskPath) {
            $leaks.Add("exists on disk (excluded path): $relPath")
        }
    }
    elseif ($tag -eq 'S') {
        $diskPath = Join-Path $destFull ($relPath -replace '/', [System.IO.Path]::DirectorySeparatorChar)
        if (Test-Path -LiteralPath $diskPath) {
            $leaks.Add("exists on disk (skip-worktree path): $relPath")
        }
    }
}

# Check literal excluded base paths for leftover empty directories or files
foreach ($rule in $rules) {
    if (-not $rule.HasWildcard) {
        $diskBase = Join-Path $destFull ($rule.BasePath -replace '/', [System.IO.Path]::DirectorySeparatorChar)
        if (Test-Path -LiteralPath $diskBase) {
            $leaks.Add("excluded base path exists on disk: $($rule.BasePath)")
        }
    }
    if ($rule.MatchedCount -eq 0) {
        $warnings.Add("exclude pattern matched 0 tracked files in HEAD (check for typo): $($rule.Input)")
    }
}

if ($checkedOutCount -eq 0) {
    $leaks.Add('0 files were checked out (sparse-checkout excluded the entire repository).')
}

# --- Clean-room summary ---
Write-Host ''
Write-Host '=== Clean-Room Worktree Summary ==='
Write-Host "Repo root        : $repoRoot"
Write-Host "Base ref         : $BaseRef ($shortSha)"
Write-Host "Branch           : $BranchName"
Write-Host "Destination      : $destFull"
Write-Host "Sparse mode      : no-cone (core.sparseCheckout=$scEnabled, core.sparseCheckoutCone=$scCone)"
Write-Host 'Sparse patterns  :'
foreach ($pat in $sparseLines) {
    Write-Host "  $pat"
}
Write-Host 'Excluded rules   :'
foreach ($rule in $rules) {
    Write-Host "  $($rule.Input) -> $($rule.MatchedCount) tracked file(s) matched"
}
Write-Host "Tracked files    : $totalTracked"
Write-Host "Checked out (H)  : $checkedOutCount"
Write-Host "Excluded (S)     : $skipWorktreeCount"
Write-Host "Leaked paths     : $($leaks.Count)"

foreach ($warn in $warnings) {
    Write-Warning $warn
}

if ($leaks.Count -gt 0) {
    Write-Host ''
    Write-Host 'VERDICT: FAILED - DO NOT USE THIS WORKTREE.' -ForegroundColor Red
    foreach ($leak in $leaks) {
        Write-Host "  LEAK: $leak" -ForegroundColor Red
    }
    Write-Host "Remove it with: git -C `"$repoRoot`" worktree remove --force `"$destFull`""
    exit 2
}

Write-Host ''
Write-Host 'VERDICT: PASSED - zero excluded paths exist on disk.' -ForegroundColor Green
Write-Host 'Reminder: Do NOT open excluded paths in the main repo, sibling worktrees, or upstream copies.'
Write-Host 'Log every file you read in HNMspare core-specs/<area>/LOG.md.'
exit 0
