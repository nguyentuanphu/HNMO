// <copyright file="ProblemReporter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// Collects client logs, configuration, and PC diagnostics into a problem report zip.
/// </summary>
public static class ProblemReporter
{
    /// <summary>
    /// Creates a diagnostic zip file in <paramref name="outputZipPath"/> (or Desktop/client folder).
    /// </summary>
    public static string CreateReportZip(string clientDir, string? outputZipPath = null)
    {
        var targetZip = outputZipPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) is { Length: > 0 } desktop && Directory.Exists(desktop)
                ? desktop
                : clientDir,
            $"HNMO-report-{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip");

        var parent = Path.GetDirectoryName(targetZip);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        if (File.Exists(targetZip))
        {
            File.Delete(targetZip);
        }

        using var archive = ZipFile.Open(targetZip, ZipArchiveMode.Create);
        foreach (var name in new[] { "HNMO-error.log", "version.txt", "config.ini", "hnmo-server.json" })
        {
            var full = Path.Combine(clientDir, name);
            if (File.Exists(full))
            {
                archive.CreateEntryFromFile(full, name);
            }
        }

        var pcInfo = BuildPcInfo(clientDir);
        var infoEntry = archive.CreateEntry("pc-info.txt");
        using var writer = new StreamWriter(infoEntry.Open(), Encoding.UTF8);
        writer.Write(pcInfo);
        return targetZip;
    }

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
        sb.AppendLine($"ClientVersion: {ClientHostUpdater.ReadLocalVersion(clientDir) ?? "unknown"}");
        return sb.ToString();
    }
}
