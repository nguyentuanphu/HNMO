// <copyright file="HubLicenceInstaller.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>Saves a licence the hub issued and puts it to use at once (no restart).</summary>
internal static class HubLicenceInstaller
{
    /// <summary>Checks, saves and applies an issued licence.</summary>
    /// <param name="licence">The licence file's text.</param>
    /// <param name="licences">The licence provider.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="keepBetter">Whether a running licence with another id stays when the new one gives less (one nobody asked for here).</param>
    /// <returns>The licence status in use, or null when it can't be used here.</returns>
    public static async Task<LicenseStatusInfo?> InstallAsync(string licence, IHostLicenseProvider licences, ILogger logger, bool keepBetter = false)
    {
        if (!HNMO.GameLogic.DeveloperHub.MayReplace(HNMO.GameLogic.DeveloperHub.LicenceFile, licence))
        {
            logger.LogInformation("HNMO developer hub: an older or repeated licence answer was not installed over the one in use.");
            return null;
        }

        var check = licences.Check(System.Text.Encoding.UTF8.GetBytes(licence));
        if (!check.IsValid)
        {
            logger.LogWarning("HNMO developer hub: the issued licence can't be used here: {Message}", check.Message);
            return null;
        }

        var settings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        var current = licences.GetStatus(settings?.LicenseFilePath);
        if (keepBetter && HNMO.GameLogic.DeveloperHub.KeepsLicenceInUse(current, check, licence))
        {
            logger.LogInformation("HNMO developer hub: the licence in use gives more than the one on the hub, so it stays.");
            return null;
        }

        var path = current.ResolvedPath;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = Path.Combine(directory ?? ".", $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(tempPath, licence).ConfigureAwait(false);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }

        var applied = licences.Apply(settings?.LicenseFilePath);
        logger.LogInformation("HNMO developer hub: the licence for {Licensee} arrived and is in use (up to {Players} players).", applied.Licensee, applied.MaximumPlayers);
        return applied;
    }
}
