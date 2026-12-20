// <copyright file="TraySettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tray;

using System.Globalization;
using System.IO;
using System.Text.Json;

/// <summary>Host window preferences persisted in <c>save/tray-settings.json</c>.</summary>
public sealed class TraySettings
{
    public bool KeepRunningOnClose { get; set; } = true;

    public bool OpenGameOnStart { get; set; } = false;

    public string Language { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";

    public bool AlertRealmStoppedOrRestarted { get; set; } = true;

    public bool AlertBackupFailed { get; set; } = true;

    public bool AlertDiskLow { get; set; } = true;

    public bool AlertUpdateReady { get; set; } = true;

    public bool AlertSharedHostIssue { get; set; } = true;

    public bool OpenAdminOnZeroSeasonStart { get; set; } = true;

    public bool ShowSharedHostInOverview { get; set; } = true;

    public static string SettingsPath(string rootDir) => Path.Combine(rootDir, "save", "tray-settings.json");

    public string ResolveAutoOpenAction(bool isZeroSeasonSharedHost)
    {
        if (isZeroSeasonSharedHost)
        {
            return this.OpenAdminOnZeroSeasonStart ? "admin-seasons" : "none";
        }

        return this.OpenGameOnStart ? "game" : "none";
    }

    public static TraySettings Load(string rootDir)
    {
        var path = SettingsPath(rootDir);
        if (!File.Exists(path))
        {
            return new TraySettings();
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<TraySettings>(File.ReadAllText(path)) ?? new TraySettings();
            if (!string.Equals(loaded.Language, "vi", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(loaded.Language, "en", StringComparison.OrdinalIgnoreCase))
            {
                loaded.Language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
            }
            else
            {
                loaded.Language = loaded.Language.ToLowerInvariant();
            }

            return loaded;
        }
        catch
        {
            return new TraySettings();
        }
    }

    public static void Save(string rootDir, TraySettings settings)
    {
        var path = SettingsPath(rootDir);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }
}
