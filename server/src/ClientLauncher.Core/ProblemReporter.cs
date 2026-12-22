// <copyright file="ProblemReporter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// Packages redacted troubleshooting diagnostics (<c>HNMO-error.log</c>, <c>safe-config.json</c>,
/// and <c>pc-info.txt</c>) into <c>HNMO-report-&lt;timestamp&gt;.zip</c> with zero secrets included.
/// </summary>
public static partial class ProblemReporter
{
    private const int MaxLogTailBytes = 256 * 1024;
    private static readonly Regex SecretKeyRegex = CreateSecretKeyRegex();
    private static readonly Regex InlineSecretRegex = CreateInlineSecretRegex();

    /// <summary>
    /// Redacts sensitive values from INI / log lines (login usernames, passwords, tokens, tickets, cookies, encrypted blobs).
    /// </summary>
    /// <param name="rawText">Raw input text.</param>
    /// <returns>Redacted text safe for support attachment.</returns>
    public static string RedactSensitiveText(string? rawText)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return string.Empty;
        }

        var lines = rawText.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            var eq = line.IndexOf('=');
            if (eq > 0 && SecretKeyRegex.IsMatch(line[..eq]))
            {
                lines[i] = line[..(eq + 1)] + "[REDACTED]";
                continue;
            }

            lines[i] = InlineSecretRegex.Replace(line, "$1=[REDACTED]");
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Creates a diagnostic ZIP archive in <paramref name="outputDirectory"/> and returns its full path.
    /// </summary>
    /// <param name="clientRoot">Resolved client folder containing logs.</param>
    /// <param name="outputDirectory">Destination directory for <c>HNMO-report-*.zip</c>.</param>
    /// <param name="servers">Saved servers (passwords/tickets stripped).</param>
    /// <param name="selectedSeason">Active selected season key.</param>
    /// <param name="configPath">The player's <c>config.ini</c>; the client folder's one when it is null or missing.</param>
    /// <returns>Full path to the created ZIP archive.</returns>
    public static string CreateReportArchive(
        string clientRoot,
        string outputDirectory,
        IEnumerable<SavedServerEntry>? servers = null,
        string? selectedSeason = null,
        string? configPath = null)
    {
        var fullClientRoot = Path.GetFullPath(clientRoot);
        var fullOutputDir = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(fullOutputDir);

        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
        var zipPath = Path.Combine(fullOutputDir, $"HNMO-report-{stamp}.zip");
        var tmpPath = zipPath + ".tmp";

        var errorLogText = ReadRedactedErrorLog(fullClientRoot);
        var safeConfigJson = BuildSafeConfigJson(fullClientRoot, servers, selectedSeason, configPath);
        var machineInfoText = BuildMachineInfoText(fullClientRoot);

        using (var archive = ZipFile.Open(tmpPath, ZipArchiveMode.Create))
        {
            WriteZipEntry(archive, "HNMO-error.log", errorLogText);
            WriteZipEntry(archive, "safe-config.json", safeConfigJson);
            WriteZipEntry(archive, "pc-info.txt", machineInfoText);
        }

        File.Move(tmpPath, zipPath, overwrite: true);
        return zipPath;
    }

    private static string ReadRedactedErrorLog(string clientRoot)
    {
        var candidates = new[]
        {
            Path.Combine(clientRoot, "HNMO-error.log"),
            Path.Combine(clientRoot, "HNMO-game.app", "Contents", "MacOS", "HNMO-error.log"),
            Path.Combine(HostProfileLoader.GetUserDataDirectory(), "HNMO-error.log"),
        };

        foreach (var candidate in candidates)
        {
            if (!File.Exists(candidate))
            {
                continue;
            }

            try
            {
                using var fs = File.OpenRead(candidate);
                if (fs.Length > MaxLogTailBytes)
                {
                    fs.Seek(-MaxLogTailBytes, SeekOrigin.End);
                }

                using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                return RedactSensitiveText(reader.ReadToEnd());
            }
            catch (IOException)
            {
            }
        }

        return "(No HNMO-error.log found.)";
    }

    private static string BuildSafeConfigJson(
        string clientRoot,
        IEnumerable<SavedServerEntry>? servers,
        string? selectedSeason,
        string? configPath)
    {
        var iniPath = configPath is not null && File.Exists(configPath) ? configPath : ConfigIniSettingsStore.GetConfigIniPath(clientRoot);
        var iniSettings = new ConfigIniSettings();
        string? iniRaw = null;
        try
        {
            if (File.Exists(iniPath))
            {
                iniSettings = ConfigIniSettingsStore.Load(iniPath);
                iniRaw = RedactSensitiveText(Encoding.UTF8.GetString(UserFile.ReadAllBytes(iniPath, UserGameConfig.MaxBytes)));
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            iniRaw = $"(not readable: {exception.GetType().Name})";
        }

        var safeServers = new List<object>();
        if (servers is not null)
        {
            foreach (var s in servers)
            {
                safeServers.Add(new
                {
                    serverId = s.ServerId,
                    name = s.Name,
                    host = s.Host,
                    port = s.Port,
                    season = s.SelectedSeason,
                    status = s.Status,
                    pingMs = s.LastPingMs,
                });
            }
        }

        return JsonSerializer.Serialize(
            new
            {
                generatedUtc = DateTimeOffset.UtcNow,
                selectedSeason = UriSchemeRegistrar.NormalizeSeason(selectedSeason),
                clientRootExists = Directory.Exists(clientRoot),
                hasHnmoPak = File.Exists(Path.Combine(clientRoot, "Data", "hnmo.pak")),
                configIniWritable = ConfigIniSettingsStore.IsConfigWritable(iniPath),
                iniSettings = new
                {
                    iniSettings.Width,
                    iniSettings.Height,
                    iniSettings.Windowed,
                    iniSettings.SoundVolume,
                    iniSettings.MusicVolume,
                    iniSettings.Locale,
                    quality = iniSettings.GetQualityPreset().ToString(),
                },
                redactedConfigIni = iniRaw,
                servers = safeServers,
            },
            new JsonSerializerOptions { WriteIndented = true });
    }

    private static string BuildMachineInfoText(string clientRoot)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"TimestampUtc: {DateTimeOffset.UtcNow:O}");
        sb.AppendLine($"OSDescription: {RuntimeInformation.OSDescription}");
        sb.AppendLine($"OSArchitecture: {RuntimeInformation.OSArchitecture}");
        sb.AppendLine($"ProcessArchitecture: {RuntimeInformation.ProcessArchitecture}");
        sb.AppendLine($"Framework: {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"VersionTxt: {ReadFirstLine(Path.Combine(clientRoot, "version.txt"))}");
        sb.AppendLine($"ReleaseVersionTxt: {ReadFirstLine(Path.Combine(clientRoot, "release-version.txt"))}");
        return sb.ToString();
    }

    private static string ReadFirstLine(string path)
    {
        if (!File.Exists(path))
        {
            return "(absent)";
        }

        try
        {
            foreach (var line in File.ReadLines(path))
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    return line.Trim();
                }
            }
        }
        catch (IOException)
        {
        }

        return "(empty)";
    }

    private static void WriteZipEntry(ZipArchive archive, string entryName, string text)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(text);
    }

    [GeneratedRegex("(login|user|password|pass|pwd|token|ticket|secret|key|cookie|encrypted)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateSecretKeyRegex();

    [GeneratedRegex(@"\b(ticket|token|password|pass|pwd|cookie|secret)=([^\s&;""']+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateInlineSecretRegex();
}
