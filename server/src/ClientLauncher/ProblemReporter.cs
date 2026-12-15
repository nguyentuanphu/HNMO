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

    private static readonly Regex SensitiveLogWordRegex = new(
        @"(?<![a-zA-Z0-9])(?:login|password|token|ticket|key|cookie)(?![a-zA-Z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly JsonWriterOptions JsonOptions = new()
    {
        Indented = true,
    };

    /// <summary>
    /// Creates a sanitized diagnostic zip file in <paramref name="outputZipPath"/> (or Desktop/client folder)
    /// and returns its path and included entries.
    /// </summary>
    public static ProblemReportResult CreateReport(string clientDir, string? outputZipPath = null)
    {
        var fullTarget = Path.GetFullPath(ResolveTargetZipPath(clientDir, outputZipPath));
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

            using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
            {
                if (TryWriteSanitizedLog(archive, Path.Combine(clientDir, "HNMO-error.log")))
                {
                    entries.Add("HNMO-error.log");
                }

                var safeConfigJson = BuildSafeConfigJson(clientDir);
                WriteUtf8Entry(archive, "safe-config.json", safeConfigJson);
                entries.Add("safe-config.json");

                var pcInfo = BuildPcInfo(clientDir);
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

    private static bool TryWriteSanitizedLog(ZipArchive archive, string logPath)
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
                while (true)
                {
                    var status = ReadBoundedLine(reader, MaxLineLength, ref totalCharsRead, MaxLogReadChars, out var line);
                    if (status == BoundedLineStatus.Eof || status == BoundedLineStatus.BudgetTruncated)
                    {
                        break;
                    }

                    if (status == BoundedLineStatus.Overlong || IsSensitiveLogLine(line!))
                    {
                        continue;
                    }

                    var lineWithNewline = line + "\n";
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

            var entry = archive.CreateEntry("HNMO-error.log", CompressionLevel.Optimal);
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
        if (SensitiveLogWordRegex.IsMatch(line))
        {
            return true;
        }

        return line.Contains("Encrypted", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildSafeConfigJson(string clientDir)
    {
        var version = ReadSafeVersion(clientDir);
        var (season, serverName) = ReadSafeServerProfile(Path.Combine(clientDir, HostProfile.FileName));
        var (language, windowMode) = ReadSafeIniSettings(Path.Combine(clientDir, "config.ini"));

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

    private enum BoundedLineStatus
    {
        Complete,
        Eof,
        Overlong,
        BudgetTruncated,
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
}
