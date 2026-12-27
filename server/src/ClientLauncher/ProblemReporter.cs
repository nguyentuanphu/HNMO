// <copyright file="ProblemReporter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// Summary of a generated problem report archive.
/// </summary>
/// <param name="ZipPath">The full path where the zip archive was saved.</param>
/// <param name="IncludedEntries">The entry names written into the zip archive.</param>
/// <param name="TotalBytes">The final zip file size in bytes.</param>
public sealed record ProblemReportResult(
    string ZipPath,
    IReadOnlyList<string> IncludedEntries,
    long TotalBytes);

/// <summary>
/// Collects sanitized client logs, allowlisted configuration, and PC diagnostics into a problem report zip.
/// </summary>
public static class ProblemReporter
{
    /// <summary>Maximum uncompressed bytes copied from the client log (2 MiB).</summary>
    public const int MaxLogBytes = 2 * 1024 * 1024;

    /// <summary>Maximum total report zip size (5 MiB).</summary>
    public const int MaxReportBytes = 5 * 1024 * 1024;

    /// <summary>Maximum characters read for a single line in log or config files.</summary>
    public const int MaxLineLength = 8 * 1024;

    /// <summary>Maximum characters read from the client log file.</summary>
    public const int MaxLogReadChars = 8 * 1024 * 1024;

    /// <summary>Maximum bytes/characters read from config.ini or hnmo-server.json.</summary>
    public const int MaxConfigReadBytes = 256 * 1024;

    /// <summary>Maximum uncompressed bytes copied from safe-config.json (32 KiB).</summary>
    public const int MaxSafeConfigBytes = 32 * 1024;

    /// <summary>Maximum uncompressed bytes copied from pc-info.txt (16 KiB).</summary>
    public const int MaxPcInfoBytes = 16 * 1024;

    /// <summary>Maximum problem reports allowed per client directory within <see cref="RateLimitWindow"/>.</summary>
    public const int MaxReportsPerWindow = 5;

    /// <summary>Rolling window duration enforced by <see cref="CreateReport(string, string?, TimeProvider, int)"/>.</summary>
    public static readonly TimeSpan RateLimitWindow = TimeSpan.FromMinutes(1);

    private const int MaxTrackedRateLimitDirs = 128;
    private const int MaxMultilineSecretLines = 256;

    private static readonly Regex SensitiveLogWordRegex = new(
        @"(?<![a-zA-Z0-9])(?:login|password|passwd|pwd|secret|token|ticket|key|apikey|cookie|credential|credentials|authorization|bearer|passphrase|privatekey|sessionid|jwt|hmac)(?![a-zA-Z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex CompoundSecretKeyRegex = new(
        @"(?:(?:api|secret|private|access|session|auth|encryption|master|signing|publish|hub|jwt|oauth|bearer|hmac|ssh|db|pg)[_-]?key|(?:access|refresh|id|auth|bearer|session|secret|host|setup|join)[_-]?token|client[_-]?secret|private[_-]?key|db[_-]?(?:pass|password)|conn(?:ection)?[_-]?str(?:ing)?|x-api-key|x-hnmo-[a-z0-9_-]*)\s*[:=]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex SensitiveJsonPropertyRegex = new(
        @"""[^""\r\n]*(?:password|passwd|pwd|secret|token|ticket|apikey|api_key|private_key|passphrase|cookie|credential|authorization|auth_header|connectionstring|connstr|dsn)[^""\r\n]*""\s*:",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex AuthHeaderSchemeRegex = new(
        @"(?:Authorization\s*:\s*(?:Bearer|Basic|Digest|Token)\b|(?<![a-zA-Z0-9])(?:Bearer|Basic)\s+[A-Za-z0-9._~+/=-]{6,}|X-Amz-Security-Token\b|X-HNMO-[A-Za-z0-9-]+\s*:)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex DatabaseDsnOrConnStrRegex = new(
        @"(?:(?:postgres(?:ql)?|mysql|mariadb|mongodb(?:\+srv)?|rediss?|amqps?|mssql|sqlserver)://[^\s'""<>]+|(?:Host|Server|Data\s+Source)\s*=[^;\r\n]+;\s*(?:[^;\r\n]*;\s*)*(?:User(?:\s+Id)?|Username|UID|Password|Pwd)\s*=)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex QuerySecretRegex = new(
        @"[?&](?:token|ticket|key|secret|password|pass|pwd|code|sig|signature|auth|jwt|session|apikey|api_key)=[^&\s'""#]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex JwtTokenRegex = new(
        @"\beyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex PemPrivateKeyBeginRegex = new(
        @"-----BEGIN\s+(?:[A-Z0-9 _-]*PRIVATE\s+KEY|OPENSSH\s+PRIVATE\s+KEY|PGP\s+PRIVATE\s+KEY\s+BLOCK)-----",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex PemBlockEndRegex = new(
        @"-----END\s+[A-Z0-9 _-]+-----",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex TimestampedLogPrefixRegex = new(
        @"^\s*(?:\[\d{4}-\d{2}-\d{2}|\d{4}-\d{2}-\d{2}[T ])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex WindowsUserPathRegex = new(
        @"([A-Za-z]:\\Users\\)([^\\\r\n""'<>|;*?]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex UnixUsersPathRegex = new(
        @"(/Users/)([^/\r\n""'<>|;*?]+)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex LinuxHomePathRegex = new(
        @"(/home/)([^/\r\n""'<>|;*?]+)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly object RateLimitLock = new();
    private static readonly Dictionary<string, Queue<DateTimeOffset>> ReportTimestampsByDir = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonWriterOptions JsonOptions = new()
    {
        Indented = true,
    };

    /// <summary>
    /// Creates a sanitized diagnostic zip file in <paramref name="outputZipPath"/> (or Desktop/client folder)
    /// and returns its path and included entries.
    /// </summary>
    /// <param name="clientDir">Client installation root directory.</param>
    /// <param name="outputZipPath">Optional explicit output zip path.</param>
    /// <returns>Summary of the created report archive.</returns>
    public static ProblemReportResult CreateReport(string clientDir, string? outputZipPath = null)
        => CreateReport(clientDir, outputZipPath, fallbackLogDir: null, TimeProvider.System, MaxReportsPerWindow);

    /// <summary>
    /// Creates a sanitized diagnostic zip file in <paramref name="outputZipPath"/> (or Desktop/client folder),
    /// discovering primary, PID-suffixed, rotated, and fallback client error logs.
    /// </summary>
    /// <param name="clientDir">Client installation root directory.</param>
    /// <param name="outputZipPath">Optional explicit output zip path.</param>
    /// <param name="fallbackLogDir">Optional fallback log directory (defaults to <c>%LOCALAPPDATA%\HNMO\logs</c>).</param>
    /// <returns>Summary of the created report archive.</returns>
    public static ProblemReportResult CreateReport(string clientDir, string? outputZipPath, string? fallbackLogDir)
        => CreateReport(clientDir, outputZipPath, fallbackLogDir, TimeProvider.System, MaxReportsPerWindow);

    /// <summary>
    /// Creates a sanitized diagnostic zip file using an explicit <see cref="TimeProvider"/> and burst cap.
    /// </summary>
    /// <param name="clientDir">The client installation directory.</param>
    /// <param name="outputZipPath">Optional destination archive path.</param>
    /// <param name="timeProvider">Clock used for rate-limit enforcement.</param>
    /// <param name="maxReportsPerWindow">Maximum reports allowed per <see cref="RateLimitWindow"/>.</param>
    /// <returns>Summary of the created report archive.</returns>
    public static ProblemReportResult CreateReport(
        string clientDir,
        string? outputZipPath,
        TimeProvider timeProvider,
        int maxReportsPerWindow = MaxReportsPerWindow)
        => CreateReport(clientDir, outputZipPath, fallbackLogDir: null, timeProvider, maxReportsPerWindow);

    /// <summary>
    /// Creates a sanitized diagnostic zip file using an explicit fallback log directory, <see cref="TimeProvider"/>, and burst cap.
    /// </summary>
    /// <param name="clientDir">The client installation directory.</param>
    /// <param name="outputZipPath">Optional destination archive path.</param>
    /// <param name="fallbackLogDir">Optional fallback log directory (defaults to <c>%LOCALAPPDATA%\HNMO\logs</c>).</param>
    /// <param name="timeProvider">Clock used for rate-limit enforcement.</param>
    /// <param name="maxReportsPerWindow">Maximum reports allowed per <see cref="RateLimitWindow"/>.</param>
    /// <returns>Summary of the created report archive.</returns>
    public static ProblemReportResult CreateReport(
        string clientDir,
        string? outputZipPath,
        string? fallbackLogDir,
        TimeProvider timeProvider,
        int maxReportsPerWindow = MaxReportsPerWindow)
        => CreateReport(clientDir, outputZipPath, fallbackLogDir, timeProvider, maxReportsPerWindow, userConfigRoot: null);

    /// <summary>
    /// Creates a sanitized diagnostic zip file using an explicit fallback log directory, <see cref="TimeProvider"/>,
    /// burst cap, and optional user config directory override (for deterministic tests).
    /// </summary>
    /// <param name="clientDir">The client installation directory.</param>
    /// <param name="outputZipPath">Optional destination archive path.</param>
    /// <param name="fallbackLogDir">Optional fallback log directory (defaults to <c>%LOCALAPPDATA%\HNMO\logs</c>).</param>
    /// <param name="timeProvider">Clock used for rate-limit enforcement.</param>
    /// <param name="maxReportsPerWindow">Maximum reports allowed per <see cref="RateLimitWindow"/>.</param>
    /// <param name="userConfigRoot">Optional explicit directory holding <c>client.ini</c>.</param>
    /// <returns>Summary of the created report archive.</returns>
    public static ProblemReportResult CreateReport(
        string clientDir,
        string? outputZipPath,
        string? fallbackLogDir,
        TimeProvider timeProvider,
        int maxReportsPerWindow,
        string? userConfigRoot)
        => CreateReport(clientDir, outputZipPath, fallbackLogDir, timeProvider, maxReportsPerWindow, userConfigRoot, serversCatalogPath: null);

    internal static ProblemReportResult CreateReport(
        string clientDir,
        string? outputZipPath,
        string? fallbackLogDir,
        TimeProvider timeProvider,
        int maxReportsPerWindow,
        string? userConfigRoot,
        string? serversCatalogPath)
    {
        ArgumentNullException.ThrowIfNull(clientDir);
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (maxReportsPerWindow < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxReportsPerWindow), "Rate limit must be at least 1.");
        }

        var fullClientDir = Path.GetFullPath(clientDir);
        var fullTarget = Path.GetFullPath(ResolveTargetZipPath(fullClientDir, outputZipPath));
        var targetDir = Path.GetDirectoryName(fullTarget)
            ?? throw new InvalidOperationException("Target report path has no parent directory.");
        Directory.CreateDirectory(targetDir);

        var tempZip = Path.Combine(targetDir, $".{Path.GetFileName(fullTarget)}.{Guid.NewGuid():N}.tmp");
        var entries = new List<string>();

        try
        {
            if (File.Exists(fullTarget))
            {
                throw new IOException($"Problem report already exists: {fullTarget}");
            }

            ConsumeRateLimitSlot(fullClientDir, timeProvider.GetUtcNow(), maxReportsPerWindow);

            using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
            {
                foreach (var (logPath, entryName) in DiscoverLogFiles(fullClientDir, fallbackLogDir))
                {
                    if (TryWriteSanitizedLog(archive, logPath, entryName))
                    {
                        entries.Add(entryName);
                    }
                }

                var safeConfigJson = TruncateUtf8ToByteLimit(
                    RedactSensitivePaths(BuildSafeConfigJson(fullClientDir, userConfigRoot, serversCatalogPath)),
                    MaxSafeConfigBytes);
                WriteUtf8Entry(archive, "safe-config.json", safeConfigJson);
                entries.Add("safe-config.json");

                var pcInfo = TruncateUtf8ToByteLimit(
                    RedactSensitivePaths(BuildPcInfo(fullClientDir)),
                    MaxPcInfoBytes);
                WriteUtf8Entry(archive, "pc-info.txt", pcInfo);
                entries.Add("pc-info.txt");
            }

            var info = new FileInfo(tempZip);
            if (info.Length > MaxReportBytes)
            {
                throw new InvalidOperationException(
                    $"Problem report exceeded maximum allowed size ({info.Length} > {MaxReportBytes} bytes).");
            }

            File.Move(tempZip, fullTarget, overwrite: false);
            return new ProblemReportResult(fullTarget, entries, info.Length);
        }
        catch
        {
            TryDeleteFile(tempZip);
            throw;
        }
    }

    /// <summary>Resets per-directory report rate-limit tracking (intended for unit tests).</summary>
    public static void ResetRateLimits()
    {
        lock (RateLimitLock)
        {
            ReportTimestampsByDir.Clear();
        }
    }

    /// <summary>
    /// Formats the saved report dialog message with folder and filename on separate lines
    /// so long directory paths do not wrap the zip filename mid-timestamp.
    /// </summary>
    /// <param name="result">The created report summary.</param>
    /// <param name="language">The active UI language (<c>en</c> or <c>vi</c>).</param>
    /// <returns>The localized dialog summary text.</returns>
    public static string FormatReportSummary(ProblemReportResult result, string language)
    {
        ArgumentNullException.ThrowIfNull(result);

        var folder = Path.GetDirectoryName(result.ZipPath);
        var fileName = Path.GetFileName(result.ZipPath);
        var folderLabel = LauncherLocalization.Get("ReportFolder", language);
        var fileLabel = LauncherLocalization.Get("ReportFile", language);
        var locationBlock = string.IsNullOrWhiteSpace(folder)
            ? $"{fileLabel} {fileName}"
            : $"{folderLabel} {folder}\n{fileLabel} {fileName}";

        var entriesList = string.Join("\n", result.IncludedEntries.Select(name => $"• {name}"));
        return string.Format(
            CultureInfo.CurrentCulture,
            LauncherLocalization.Get("ReportSavedPrompt", language),
            locationBlock,
            entriesList);
    }

    /// <summary>
    /// Creates a diagnostic zip file in <paramref name="outputZipPath"/> (or Desktop/client folder).
    /// </summary>
    public static string CreateReportZip(string clientDir, string? outputZipPath = null)
        => CreateReport(clientDir, outputZipPath).ZipPath;

    /// <summary>
    /// Builds a plain-text PC diagnostics summary (no secrets).
    /// </summary>
    public static string BuildPcInfo(string clientDir)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"TimestampUtc: {DateTime.UtcNow:O}");
        sb.AppendLine($"OS: {RuntimeInformation.OSDescription}");
        sb.AppendLine($"Arch: {RuntimeInformation.OSArchitecture}");
        sb.AppendLine($"Framework: {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"Processors: {Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture)}");
        sb.AppendLine($"ClientVersion: {ReadSafeVersion(clientDir) ?? "unknown"}");
        return sb.ToString();
    }

    /// <summary>Redacts local OS usernames/home directories inside paths before archiving.</summary>
    /// <param name="text">Raw log or metadata text.</param>
    /// <returns>Text with OS profile paths redacted.</returns>
    public static string RedactSensitivePaths(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var redacted = WindowsUserPathRegex.Replace(text, "$1<redacted>");
        redacted = UnixUsersPathRegex.Replace(redacted, "$1<redacted>");
        redacted = LinuxHomePathRegex.Replace(redacted, "$1<redacted>");

        var currentUser = Environment.UserName;
        if (!string.IsNullOrWhiteSpace(currentUser) && currentUser.Length >= 2)
        {
            redacted = Regex.Replace(
                redacted,
                @"([\\/])" + Regex.Escape(currentUser) + @"(?=[\\/""':;\r\n\s]|$)",
                "$1<redacted>",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        return redacted;
    }

    internal static string? GetDefaultFallbackLogDirectory()
    {
        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        return string.IsNullOrWhiteSpace(localAppData) ? null : Path.Combine(localAppData, "HNMO", "logs");
    }

    private enum BoundedLineStatus
    {
        Complete,
        Eof,
        Overlong,
        BudgetTruncated,
    }

    private static string ResolveTargetZipPath(string clientDir, string? outputZipPath)
    {
        if (outputZipPath is not null)
        {
            return outputZipPath;
        }

        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) is { Length: > 0 } desktop
            && Directory.Exists(desktop)
            ? desktop
            : clientDir;

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var candidate = Path.Combine(baseDir, $"HNMO-report-{stamp}.zip");
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        for (var i = 1; i <= 99; i++)
        {
            var next = Path.Combine(baseDir, $"HNMO-report-{stamp}-{i.ToString(CultureInfo.InvariantCulture)}.zip");
            if (!File.Exists(next))
            {
                return next;
            }
        }

        return Path.Combine(baseDir, $"HNMO-report-{stamp}-{Guid.NewGuid():N}.zip");
    }

    private static IReadOnlyList<(string FilePath, string EntryName)> DiscoverLogFiles(string clientDir, string? fallbackLogDir)
    {
        const int maxDiscoveredLogs = 16;
        var discovered = new List<(string FilePath, string EntryName)>();
        var seenEntryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void CollectFromDirectory(string? directory, string entryPrefix)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return;
            }

            string[] candidates;
            try
            {
                candidates = Directory.GetFiles(directory, "HNMO-error*.log", SearchOption.TopDirectoryOnly);
            }
            catch (IOException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }

            Array.Sort(candidates, (a, b) =>
            {
                var nameA = Path.GetFileName(a);
                var nameB = Path.GetFileName(b);
                var isPrimaryA = string.Equals(nameA, "HNMO-error.log", StringComparison.OrdinalIgnoreCase);
                var isPrimaryB = string.Equals(nameB, "HNMO-error.log", StringComparison.OrdinalIgnoreCase);
                if (isPrimaryA != isPrimaryB)
                {
                    return isPrimaryA ? -1 : 1;
                }

                return string.Compare(nameA, nameB, StringComparison.OrdinalIgnoreCase);
            });

            foreach (var candidate in candidates)
            {
                if (discovered.Count >= maxDiscoveredLogs)
                {
                    break;
                }

                var fileName = Path.GetFileName(candidate);
                if (!IsClientErrorLogFileName(fileName))
                {
                    continue;
                }

                var entryName = string.IsNullOrEmpty(entryPrefix) ? fileName : $"{entryPrefix}/{fileName}";
                if (seenEntryNames.Add(entryName))
                {
                    discovered.Add((candidate, entryName));
                }
            }
        }

        var fullClientDir = Path.GetFullPath(clientDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        CollectFromDirectory(fullClientDir, string.Empty);

        var resolvedFallback = string.IsNullOrWhiteSpace(fallbackLogDir)
            ? GetDefaultFallbackLogDirectory()
            : fallbackLogDir;
        if (!string.IsNullOrWhiteSpace(resolvedFallback))
        {
            var fullFallback = Path.GetFullPath(resolvedFallback).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(fullFallback, fullClientDir, StringComparison.OrdinalIgnoreCase))
            {
                CollectFromDirectory(fullFallback, "fallback-logs");
            }
        }

        return discovered;
    }

    private static bool IsClientErrorLogFileName(string fileName)
    {
        if (string.Equals(fileName, "HNMO-error.log", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return fileName.StartsWith("HNMO-error.", StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
            && !fileName.Equals("HNMO-error..log", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryWriteSanitizedLog(ZipArchive archive, string logPath, string entryName)
    {
        if (!File.Exists(logPath))
        {
            return false;
        }

        try
        {
            using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

            using var buffer = new MemoryStream();
            using (var writer = new StreamWriter(buffer, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true))
            {
                var bytesWritten = 0;
                var totalCharsRead = 0;
                var redactor = new LogSanitizerState();
                while (true)
                {
                    var status = ReadBoundedLine(reader, MaxLineLength, ref totalCharsRead, MaxLogReadChars, out var line);
                    if (status == BoundedLineStatus.Eof || status == BoundedLineStatus.BudgetTruncated)
                    {
                        break;
                    }

                    if (status == BoundedLineStatus.Overlong)
                    {
                        redactor.OnSkippedOverlongLine();
                        continue;
                    }

                    if (!redactor.TrySanitizeLine(line!, out var sanitizedLine))
                    {
                        continue;
                    }

                    var lineWithNewline = sanitizedLine + "\n";
                    var lineBytes = Encoding.UTF8.GetByteCount(lineWithNewline);
                    if (bytesWritten + lineBytes > MaxLogBytes)
                    {
                        break;
                    }

                    writer.Write(lineWithNewline);
                    bytesWritten += lineBytes;
                }
            }

            if (buffer.Length == 0)
            {
                return false;
            }

            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            using var entryStream = entry.Open();
            buffer.Position = 0;
            buffer.CopyTo(entryStream);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsSensitiveLogLine(string line)
    {
        if (SensitiveLogWordRegex.IsMatch(line)
            || CompoundSecretKeyRegex.IsMatch(line)
            || SensitiveJsonPropertyRegex.IsMatch(line)
            || AuthHeaderSchemeRegex.IsMatch(line)
            || DatabaseDsnOrConnStrRegex.IsMatch(line)
            || QuerySecretRegex.IsMatch(line)
            || JwtTokenRegex.IsMatch(line)
            || PemPrivateKeyBeginRegex.IsMatch(line)
            || PemBlockEndRegex.IsMatch(line))
        {
            return true;
        }

        return line.Contains("Encrypted", StringComparison.OrdinalIgnoreCase);
    }

    private static void ConsumeRateLimitSlot(string normalizedClientDir, DateTimeOffset nowUtc, int maxReportsPerWindow)
    {
        lock (RateLimitLock)
        {
            var cutoff = nowUtc - RateLimitWindow;
            if (ReportTimestampsByDir.Count >= MaxTrackedRateLimitDirs && !ReportTimestampsByDir.ContainsKey(normalizedClientDir))
            {
                var staleKeys = ReportTimestampsByDir
                    .Where(kv =>
                    {
                        while (kv.Value.Count > 0 && kv.Value.Peek() <= cutoff)
                        {
                            kv.Value.Dequeue();
                        }

                        return kv.Value.Count == 0;
                    })
                    .Select(kv => kv.Key)
                    .ToList();

                foreach (var staleKey in staleKeys)
                {
                    ReportTimestampsByDir.Remove(staleKey);
                }

                if (ReportTimestampsByDir.Count >= MaxTrackedRateLimitDirs)
                {
                    var oldestKey = ReportTimestampsByDir.Keys.First();
                    ReportTimestampsByDir.Remove(oldestKey);
                }
            }

            if (!ReportTimestampsByDir.TryGetValue(normalizedClientDir, out var timestamps))
            {
                timestamps = new Queue<DateTimeOffset>();
                ReportTimestampsByDir[normalizedClientDir] = timestamps;
            }

            while (timestamps.Count > 0 && timestamps.Peek() <= cutoff)
            {
                timestamps.Dequeue();
            }

            if (timestamps.Count >= maxReportsPerWindow)
            {
                throw new InvalidOperationException(
                    $"Too many problem reports created within {RateLimitWindow.TotalSeconds:0} seconds (limit: {maxReportsPerWindow}). Please wait before creating another.");
            }

            timestamps.Enqueue(nowUtc);
        }
    }

    private static string TruncateUtf8ToByteLimit(string text, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text;
        }

        var sb = new StringBuilder(Math.Min(text.Length, maxBytes));
        var byteCount = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var runeBytes = rune.Utf8SequenceLength;
            if (byteCount + runeBytes > maxBytes)
            {
                break;
            }

            sb.Append(rune.ToString());
            byteCount += runeBytes;
        }

        return sb.ToString();
    }

    internal static string? SanitizeSeasonKey(string? rawSeason)
    {
        if (string.IsNullOrWhiteSpace(rawSeason))
        {
            return null;
        }

        var normalized = rawSeason.Trim().ToLowerInvariant();
        if (normalized.Length is 0 or > 32)
        {
            return null;
        }

        foreach (var ch in normalized)
        {
            if (ch is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-'))
            {
                return null;
            }
        }

        return normalized;
    }

    internal static (string? Season, string? ServerName) ResolveSafeServerInfo(string clientDir, string? serversCatalogPath = null)
    {
        var catalogPath = serversCatalogPath ?? (LauncherPaths.TryGetUserDataDirectory() is { } dir ? Path.Combine(dir, "servers.json") : null);
        if (!string.IsNullOrWhiteSpace(catalogPath) && File.Exists(catalogPath))
        {
            var entries = ServerCatalog.Load(catalogPath, onlyLook: true);
            if (entries.Count > 0)
            {
                var active = entries
                    .OrderByDescending(e => e.LastPlayedUtc ?? DateTimeOffset.MinValue)
                    .ThenBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                    .First();
                var rawSeason = !string.IsNullOrWhiteSpace(active.SelectedSeason)
                    ? active.SelectedSeason
                    : active.LastPlayedSeason;
                var season = SanitizeSeasonKey(rawSeason);
                var rawName = active.Name?.Trim();
                var serverName = !string.IsNullOrEmpty(rawName) && rawName.Length <= HostProfile.MaxDisplayNameLength && !rawName.Any(char.IsControl)
                    ? rawName
                    : null;
                if (season is not null || serverName is not null)
                {
                    return (season, serverName);
                }
            }
        }

        return ReadSafeServerProfile(Path.Combine(clientDir, HostProfile.FileName));
    }

    internal static string BuildSafeConfigJson(string clientDir, string? userConfigRoot, string? serversCatalogPath = null)
    {
        var version = ReadSafeVersion(clientDir);
        var (season, serverName) = ResolveSafeServerInfo(clientDir, serversCatalogPath);
        var iniPath = HNMO.ClientLauncher.Core.ConfigIniSettingsStore.ResolveConfigIniPathForRead(
            clientDir,
            userConfigRoot,
            legacyExeDirectory: Path.Combine(clientDir, "game"));
        var (language, windowMode) = ReadSafeIniSettings(iniPath);

        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, JsonOptions))
        {
            writer.WriteStartObject();
            if (version is not null)
            {
                writer.WriteString("version", version);
            }

            if (season is not null)
            {
                writer.WriteString("season", season);
            }

            if (language is not null)
            {
                writer.WriteString("language", language);
            }

            if (windowMode is not null)
            {
                writer.WriteString("windowMode", windowMode);
            }

            if (serverName is not null)
            {
                writer.WriteString("serverName", serverName);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string? ReadSafeVersion(string clientDir)
    {
        try
        {
            var raw = ClientHostUpdater.ReadLocalVersion(clientDir);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var trimmed = raw.Trim();
            if (trimmed.Length > 64 || trimmed.Any(char.IsControl))
            {
                return null;
            }

            return trimmed;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static (string? Season, string? ServerName) ReadSafeServerProfile(string profilePath)
    {
        if (!File.Exists(profilePath))
        {
            return (null, null);
        }

        try
        {
            using var fs = new FileStream(profilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.CanSeek && fs.Length > MaxConfigReadBytes)
            {
                return (null, null);
            }

            using var bounded = new MemoryStream();
            var chunk = new byte[4096];
            var total = 0;
            int read;
            while ((read = fs.Read(chunk, 0, Math.Min(chunk.Length, MaxConfigReadBytes - total + 1))) > 0)
            {
                total += read;
                if (total > MaxConfigReadBytes)
                {
                    return (null, null);
                }

                bounded.Write(chunk, 0, read);
            }

            bounded.Position = 0;
            using var doc = JsonDocument.Parse(bounded);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            string? season = null;
            string? serverName = null;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var val = prop.Value.GetString()?.Trim();
                if (string.IsNullOrEmpty(val) || val.Any(char.IsControl))
                {
                    continue;
                }

                if (string.Equals(prop.Name, "season", StringComparison.OrdinalIgnoreCase) && val.Length <= 32)
                {
                    season = val;
                }
                else if (string.Equals(prop.Name, "displayName", StringComparison.OrdinalIgnoreCase) && val.Length <= HostProfile.MaxDisplayNameLength)
                {
                    serverName = val;
                }
            }

            return (season, serverName);
        }
        catch (JsonException)
        {
            return (null, null);
        }
        catch (IOException)
        {
            return (null, null);
        }
        catch (UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    private static (string? Language, string? WindowMode) ReadSafeIniSettings(string iniPath)
    {
        if (!File.Exists(iniPath))
        {
            return (null, null);
        }

        try
        {
            using var fs = new FileStream(iniPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

            string? currentSection = null;
            string? language = null;
            string? windowMode = null;

            var totalCharsRead = 0;
            while (true)
            {
                var status = ReadBoundedLine(reader, MaxLineLength, ref totalCharsRead, MaxConfigReadBytes, out var rawLine);
                if (status == BoundedLineStatus.Eof || status == BoundedLineStatus.BudgetTruncated)
                {
                    break;
                }

                if (status == BoundedLineStatus.Overlong)
                {
                    continue;
                }

                var line = rawLine!.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                {
                    continue;
                }

                if (line[0] == '[' && line[^1] == ']')
                {
                    currentSection = line[1..^1].Trim();
                    continue;
                }

                if (string.Equals(currentSection, "LOGIN", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var eqIndex = line.IndexOf('=');
                if (eqIndex <= 0)
                {
                    continue;
                }

                var key = line[..eqIndex].Trim();
                var value = line[(eqIndex + 1)..].Trim();
                if (key.StartsWith("Encrypted", StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrEmpty(value)
                    || value.Any(char.IsControl))
                {
                    continue;
                }

                if (string.Equals(currentSection, "UI", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(key, "Locale", StringComparison.OrdinalIgnoreCase)
                    && value.Length <= 16)
                {
                    language = value;
                }
                else if (string.Equals(currentSection, "Window", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(key, "Windowed", StringComparison.OrdinalIgnoreCase))
                {
                    windowMode = value switch
                    {
                        "1" => "windowed",
                        "0" => "fullscreen",
                        _ when string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) => "windowed",
                        _ when string.Equals(value, "false", StringComparison.OrdinalIgnoreCase) => "fullscreen",
                        _ => null,
                    };
                }
            }

            return (language, windowMode);
        }
        catch (IOException)
        {
            return (null, null);
        }
        catch (UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    private static BoundedLineStatus ReadBoundedLine(
        StreamReader reader,
        int maxLineChars,
        ref int totalCharsRead,
        int maxTotalChars,
        out string? line)
    {
        line = null;

        if (totalCharsRead >= maxTotalChars)
        {
            return BoundedLineStatus.Eof;
        }

        var first = reader.Read();
        if (first < 0)
        {
            return BoundedLineStatus.Eof;
        }

        var sb = new StringBuilder();
        var overlong = false;
        var current = first;
        while (current >= 0)
        {
            totalCharsRead++;
            if (current == '\n')
            {
                if (!overlong)
                {
                    line = sb.ToString();
                    return BoundedLineStatus.Complete;
                }

                return BoundedLineStatus.Overlong;
            }

            if (current == '\r')
            {
                if (totalCharsRead < maxTotalChars && reader.Peek() == '\n')
                {
                    reader.Read();
                    totalCharsRead++;
                }

                if (!overlong)
                {
                    line = sb.ToString();
                    return BoundedLineStatus.Complete;
                }

                return BoundedLineStatus.Overlong;
            }

            if (!overlong)
            {
                if (sb.Length < maxLineChars)
                {
                    sb.Append((char)current);
                }
                else
                {
                    overlong = true;
                    sb.Clear();
                }
            }

            if (totalCharsRead >= maxTotalChars)
            {
                if (reader.Peek() < 0)
                {
                    if (!overlong)
                    {
                        line = sb.ToString();
                        return BoundedLineStatus.Complete;
                    }

                    return BoundedLineStatus.Overlong;
                }

                return BoundedLineStatus.BudgetTruncated;
            }

            current = reader.Read();
        }

        if (!overlong)
        {
            line = sb.ToString();
            return BoundedLineStatus.Complete;
        }

        return BoundedLineStatus.Overlong;
    }

    private static void WriteUtf8Entry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp file.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of temp file.
        }
    }

    private sealed class LogSanitizerState
    {
        private bool _inPemPrivateKey;
        private int _sensitiveJsonDepth;
        private bool _expectingValueContinuation;
        private bool _inSensitiveQuotedString;
        private int _blockLinesRemaining;

        public void OnSkippedOverlongLine()
        {
            if (this._expectingValueContinuation || this._inSensitiveQuotedString)
            {
                this._blockLinesRemaining = Math.Max(this._blockLinesRemaining - 1, 0);
            }
        }

        public bool TrySanitizeLine(string line, out string sanitized)
        {
            sanitized = string.Empty;

            if (this._inPemPrivateKey)
            {
                if (PemBlockEndRegex.IsMatch(line) || --this._blockLinesRemaining <= 0)
                {
                    this._inPemPrivateKey = false;
                    this._blockLinesRemaining = 0;
                }

                return false;
            }

            if (PemPrivateKeyBeginRegex.IsMatch(line))
            {
                this._inPemPrivateKey = !PemBlockEndRegex.IsMatch(line);
                this._blockLinesRemaining = this._inPemPrivateKey ? MaxMultilineSecretLines : 0;
                return false;
            }

            if (this._sensitiveJsonDepth > 0)
            {
                if (TimestampedLogPrefixRegex.IsMatch(line) || --this._blockLinesRemaining <= 0)
                {
                    this._sensitiveJsonDepth = 0;
                    this._blockLinesRemaining = 0;
                }
                else
                {
                    this._sensitiveJsonDepth += CountBraceDelta(line);
                    if (this._sensitiveJsonDepth <= 0)
                    {
                        this._sensitiveJsonDepth = 0;
                        this._blockLinesRemaining = 0;
                    }

                    return false;
                }
            }

            if (this._inSensitiveQuotedString)
            {
                if (TimestampedLogPrefixRegex.IsMatch(line) || --this._blockLinesRemaining <= 0)
                {
                    this._inSensitiveQuotedString = false;
                    this._blockLinesRemaining = 0;
                }
                else
                {
                    if (HasUnescapedClosingQuote(line))
                    {
                        this._inSensitiveQuotedString = false;
                        this._blockLinesRemaining = 0;
                    }

                    return false;
                }
            }

            if (this._expectingValueContinuation)
            {
                if (IsContinuationLine(line) && --this._blockLinesRemaining > 0)
                {
                    if (line.TrimEnd().EndsWith('\\'))
                    {
                        return false;
                    }

                    if (!HasMoreContinuationHint(line) && line.Length > 0 && line[0] != ' ' && line[0] != '\t')
                    {
                        this._expectingValueContinuation = false;
                        this._blockLinesRemaining = 0;
                    }

                    return false;
                }

                this._expectingValueContinuation = false;
                this._blockLinesRemaining = 0;
            }

            if (IsSensitiveLogLine(line))
            {
                this.TrackMultilineTrigger(line);
                return false;
            }

            sanitized = RedactSensitivePaths(line);
            return true;
        }

        private static bool IsContinuationLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line) || TimestampedLogPrefixRegex.IsMatch(line))
            {
                return false;
            }

            if (line[0] == ' ' || line[0] == '\t')
            {
                return true;
            }

            var trimmed = line.Trim();
            if (trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("eyJ", StringComparison.Ordinal)
                || trimmed.StartsWith("\"", StringComparison.Ordinal)
                || trimmed.StartsWith("'", StringComparison.Ordinal))
            {
                return true;
            }

            return !trimmed.Contains(' ') && trimmed.Length >= 4;
        }

        private static bool HasMoreContinuationHint(string line)
            => line.TrimEnd().EndsWith('\\') || line.TrimEnd().EndsWith(',');

        private static bool HasTrailingContinuationMarker(string line)
        {
            var trimmed = line.TrimEnd();
            return trimmed.Length > 0 && trimmed[^1] is ':' or '=' or '\\';
        }

        private static int CountBraceDelta(string line)
        {
            var delta = 0;
            var inString = false;
            var escaped = false;
            foreach (var ch in line)
            {
                if (escaped)
                {
                    escaped = false;
                    continue;
                }

                if (ch == '\\')
                {
                    if (inString)
                    {
                        escaped = true;
                    }

                    continue;
                }

                if (ch == '"')
                {
                    inString = !inString;
                    continue;
                }

                if (!inString)
                {
                    if (ch is '{' or '[')
                    {
                        delta++;
                    }
                    else if (ch is '}' or ']')
                    {
                        delta--;
                    }
                }
            }

            return delta;
        }

        private static bool HasUnclosedQuoteAfterDelimiter(string line)
        {
            var sepIndex = line.LastIndexOfAny([':', '=']);
            if (sepIndex < 0 || sepIndex + 1 >= line.Length)
            {
                return false;
            }

            var tail = line[(sepIndex + 1)..];
            var quotes = 0;
            var escaped = false;
            foreach (var ch in tail)
            {
                if (escaped)
                {
                    escaped = false;
                    continue;
                }

                if (ch == '\\')
                {
                    escaped = true;
                    continue;
                }

                if (ch == '"')
                {
                    quotes++;
                }
            }

            return (quotes % 2) == 1;
        }

        private static bool HasUnescapedClosingQuote(string line)
        {
            var escaped = false;
            foreach (var ch in line)
            {
                if (escaped)
                {
                    escaped = false;
                    continue;
                }

                if (ch == '\\')
                {
                    escaped = true;
                    continue;
                }

                if (ch == '"')
                {
                    return true;
                }
            }

            return false;
        }

        private void TrackMultilineTrigger(string line)
        {
            var delta = CountBraceDelta(line);
            if (delta > 0)
            {
                this._sensitiveJsonDepth = delta;
                this._blockLinesRemaining = MaxMultilineSecretLines;
                return;
            }

            if (HasUnclosedQuoteAfterDelimiter(line))
            {
                this._inSensitiveQuotedString = true;
                this._blockLinesRemaining = MaxMultilineSecretLines;
                return;
            }

            if (HasTrailingContinuationMarker(line))
            {
                this._expectingValueContinuation = true;
                this._blockLinesRemaining = MaxMultilineSecretLines;
            }
        }
    }
}
