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

    private static readonly Regex SensitiveLogWordRegex = new(
        @"(?<![a-zA-Z0-9])(?:login|password|token|key|cookie)(?![a-zA-Z0-9])",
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
        var targetZip = ResolveTargetZipPath(clientDir, outputZipPath);
        var parent = Path.GetDirectoryName(targetZip);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        var tempDir = !string.IsNullOrEmpty(parent) ? parent : Path.GetTempPath();
        var tempZip = Path.Combine(tempDir, $".{Path.GetFileName(targetZip)}.{Guid.NewGuid():N}.tmp");
        var entries = new List<string>();

        try
        {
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

            File.Move(tempZip, targetZip, overwrite: outputZipPath is not null);
            return new ProblemReportResult(targetZip, entries, info.Length);
        }
        catch
        {
            TryDeleteFile(tempZip);
            throw;
        }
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

            var entry = archive.CreateEntry("HNMO-error.log", CompressionLevel.Optimal);
            using var entryStream = entry.Open();
            using var writer = new StreamWriter(entryStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var bytesWritten = 0;
            while (reader.ReadLine() is { } line)
            {
                if (IsSensitiveLogLine(line))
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
            using var doc = JsonDocument.Parse(fs);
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

            while (reader.ReadLine() is { } rawLine)
            {
                var line = rawLine.Trim();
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
