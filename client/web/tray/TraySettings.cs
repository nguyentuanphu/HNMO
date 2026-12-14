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

    public static string SettingsPath(string rootDir) => Path.Combine(rootDir, "save", "tray-settings.json");

    public static TraySettings Load(string rootDir)
    {
        var path = SettingsPath(rootDir);
        if (!File.Exists(path))
        {
            return new TraySettings();
        }

        try
        {
            return JsonSerializer.Deserialize<TraySettings>(File.ReadAllText(path)) ?? new TraySettings();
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
        File.WriteAllText(path, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
    }
}
