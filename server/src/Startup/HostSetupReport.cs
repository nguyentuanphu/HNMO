// <copyright file="HostSetupReport.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;

/// <summary>
/// The first-setup report (owner's choice, 2026-11-21): what the HNMO developer's hub is told once about a new host. The
/// system (OS, CPU name and cores, RAM, free disk, HNMO and .NET versions, machine id) and the game (display name,
/// servers and seasons on, public address, language). The host's optional name and contact are added by
/// <see cref="DeveloperHub.SendSetupAsync"/>; the hub adds the country and the IP it came from. Never player accounts.
/// </summary>
internal static class HostSetupReport
{
    /// <summary>Builds the report.</summary>
    /// <param name="contexts">The game servers of this program.</param>
    /// <param name="settings">The host settings, if read.</param>
    /// <param name="saveDir">The save folder (for the free disk).</param>
    /// <returns>The report.</returns>
    public static JsonObject Build(IReadOnlyList<IGameServerContext> contexts, HostSettings? settings, string saveDir) =>
        Build(contexts, settings, saveDir, availableFreeSpaceProvider: null);

    /// <summary>Builds the report with an optional free-space provider override for tests.</summary>
    /// <param name="contexts">The game servers of this program.</param>
    /// <param name="settings">The host settings, if read.</param>
    /// <param name="saveDir">The save folder (for the free disk).</param>
    /// <param name="availableFreeSpaceProvider">Optional free-byte probe receiving the resolved directory.</param>
    /// <returns>The report.</returns>
    internal static JsonObject Build(
        IReadOnlyList<IGameServerContext> contexts,
        HostSettings? settings,
        string saveDir,
        Func<string, long>? availableFreeSpaceProvider)
    {
        var first = contexts.FirstOrDefault();
        var servers = new JsonArray();
        foreach (var context in contexts)
        {
            servers.Add(context.Id);
        }

        var seasons = new JsonArray();
        foreach (var descriptor in HnmoSeasonInstance.AllSeasons)
        {
            if (HnmoSeasonInstance.IsEnabled(settings, descriptor.Key))
            {
                seasons.Add(descriptor.Key);
            }
        }

        return new JsonObject
        {
            ["system"] = new JsonObject
            {
                ["os"] = RuntimeInformation.OSDescription,
                ["arch"] = RuntimeInformation.OSArchitecture.ToString(),
                ["cpu"] = CpuName(),
                ["cores"] = Environment.ProcessorCount,
                ["ramGb"] = Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0, 1),
                ["freeDiskGb"] = FreeDiskGb(saveDir, availableFreeSpaceProvider),
                ["dotnet"] = RuntimeInformation.FrameworkDescription,
                ["legacyMachine"] = PlayerLicense.LegacyMachineId,
            },
            ["game"] = new JsonObject
            {
                ["name"] = first is null ? GameNameConfiguration.DefaultName : GameName(first),
                ["servers"] = servers,
                ["seasons"] = seasons,
                ["publicAddress"] = settings?.PublicAddress ?? string.Empty,
                ["language"] = CultureInfo.CurrentUICulture.Name,
            },
        };
    }

    /// <summary>The MU's name players see (plug-in "Game name"), or the default.</summary>
    /// <param name="context">A game server of this program.</param>
    /// <returns>The name.</returns>
    internal static string GameName(IGameServerContext context)
    {
        var configuration = context.Configuration.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeof(GameNamePlugIn).GUID);
        if (configuration is not { IsActive: true } || string.IsNullOrWhiteSpace(configuration.CustomConfiguration))
        {
            return GameNameConfiguration.DefaultName;
        }

        try
        {
            using var document = JsonDocument.Parse(configuration.CustomConfiguration);
            return document.RootElement.TryGetProperty(nameof(GameNameConfiguration.Name), out var name) && name.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(name.GetString())
                ? name.GetString()!.Trim()
                : GameNameConfiguration.DefaultName;
        }
        catch (JsonException)
        {
            return GameNameConfiguration.DefaultName;
        }
    }

    private static double? FreeDiskGb(string path, Func<string, long>? availableFreeSpaceProvider = null)
    {
        try
        {
            var queryDir = DiskSpaceHelper.ResolveDriveQueryDirectory(path);
            if (string.IsNullOrEmpty(queryDir))
            {
                return null;
            }

            // Pass the resolved directory/nearest existing ancestor instead of Path.GetPathRoot so Linux mounts report accurately.
            var freeBytes = availableFreeSpaceProvider is not null
                ? availableFreeSpaceProvider(queryDir)
                : new DriveInfo(queryDir).AvailableFreeSpace;
            return Math.Round(freeBytes / 1073741824.0, 1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static string CpuName()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return (Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string)?.Trim() ?? "unknown";
            }

            if (OperatingSystem.IsMacOS())
            {
                using var process = Process.Start(new ProcessStartInfo("sysctl", "-n machdep.cpu.brand_string") { RedirectStandardOutput = true, UseShellExecute = false });
                var text = process?.StandardOutput.ReadToEnd().Trim();
                process?.WaitForExit(5000);
                return string.IsNullOrEmpty(text) ? "unknown" : text;
            }

            var line = File.ReadLines("/proc/cpuinfo").FirstOrDefault(l => l.StartsWith("model name", StringComparison.Ordinal));
            return line?[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim() ?? "unknown";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "unknown";
        }
    }
}
