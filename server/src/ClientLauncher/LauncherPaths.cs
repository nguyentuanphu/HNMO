// <copyright file="LauncherPaths.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.IO;
using System.Text;

/// <summary>
/// Centralizes per-user launcher and game client paths under <c>%LocalAppData%\HNMO</c>.
/// </summary>
public static class LauncherPaths
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly string DefaultConfigIniTemplate = string.Join(
        Environment.NewLine,
        "[Window]",
        "Width=1280",
        "Height=720",
        "Windowed=1",
        string.Empty,
        "[Audio]",
        "SoundVolume=5",
        "MusicVolume=5",
        string.Empty,
        "[UI]",
        "Locale=en",
        string.Empty,
        "[Render]",
        "EnhancedLighting=1",
        "DynamicLights=1",
        "PostProcessing=0",
        string.Empty);

    /// <summary>Gets the per-user HNMO data directory (<c>%LocalAppData%\HNMO</c>).</summary>
    public static string UserDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HNMO");

    /// <summary>Gets the per-user client configuration path (<c>%LocalAppData%\HNMO\config.ini</c>).</summary>
    public static string UserConfigPath => Path.Combine(UserDataDirectory, "config.ini");

    /// <summary>Gets the saved server catalog path (<c>%LocalAppData%\HNMO\servers.json</c>).</summary>
    public static string ServersCatalogPath => Path.Combine(UserDataDirectory, "servers.json");

    /// <summary>Gets the saved DPAPI credentials path (<c>%LocalAppData%\HNMO\creds.json</c>).</summary>
    public static string CredentialsPath => Path.Combine(UserDataDirectory, "creds.json");

    /// <summary>
    /// Ensures the per-user <c>config.ini</c> exists. Copies a legacy <c>&lt;clientDir&gt;\config.ini</c> once
    /// when available; otherwise seeds minimal defaults. Never overwrites an existing target file.
    /// </summary>
    /// <param name="legacyClientDir">Optional legacy client directory that may contain <c>config.ini</c>.</param>
    /// <param name="targetConfigPath">Optional destination override for tests (defaults to <see cref="UserConfigPath"/>).</param>
    /// <returns>The resolved path to the user <c>config.ini</c>.</returns>
    public static string EnsureUserConfigSeeded(string? legacyClientDir = null, string? targetConfigPath = null)
    {
        var target = string.IsNullOrWhiteSpace(targetConfigPath)
            ? UserConfigPath
            : Path.GetFullPath(targetConfigPath);

        if (File.Exists(target))
        {
            return target;
        }

        var parent = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        if (!string.IsNullOrWhiteSpace(legacyClientDir))
        {
            var legacyPath = Path.Combine(legacyClientDir, "config.ini");
            if (File.Exists(legacyPath))
            {
                var fullLegacy = Path.GetFullPath(legacyPath);
                if (!string.Equals(fullLegacy, target, StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(fullLegacy, target, overwrite: false);
                    return target;
                }
            }
        }

        File.WriteAllText(target, DefaultConfigIniTemplate, Utf8NoBom);
        return target;
    }
}
