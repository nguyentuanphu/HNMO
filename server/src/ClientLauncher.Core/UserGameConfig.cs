// <copyright file="UserGameConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.IO;
using System.Linq;
using System.Text;

/// <summary>
/// The player's own <c>config.ini</c>. The launcher owns it: it lives in the per-user store, not in the client folder,
/// and its path goes to the game with <see cref="ConfigPathVariable"/>. The game finds the same file by itself when it is
/// started by hand (<c>ResolveUserConfigPath</c> in GameConfigValidation.cpp), so both sides must name the same place.
/// </summary>
public static class UserGameConfig
{
    /// <summary>The file name.</summary>
    public const string FileName = "config.ini";

    /// <summary>The environment variable which carries the path to the game.</summary>
    public const string ConfigPathVariable = "HNMO_CONFIG_PATH";

    /// <summary>The environment variable which carries the chosen realm to the game.</summary>
    public const string RealmVariable = "HNMO_REALM";

    /// <summary>The largest config.ini which is read or taken over from an older install.</summary>
    public const int MaxBytes = 256 * 1024;

    private const string StoreFolder = "HNMO";

    // The values a new install had in the client folder's config.ini, which are also the game's own defaults.
    private static readonly byte[] Defaults = Encoding.ASCII.GetBytes(string.Join(
        Environment.NewLine,
        "[Window]",
        "Width=1024",
        "Height=768",
        "Windowed=1",
        string.Empty,
        "[Audio]",
        "SoundVolume=5",
        "MusicVolume=5",
        string.Empty,
        "[CONNECTION SETTINGS]",
        "LocalWebHttp=1",
        string.Empty,
        "[UI]",
        "Locale=en",
        string.Empty,
        "[Render]",
        "EnhancedLighting=1",
        "DynamicLights=1",
        "PostProcessing=1",
        string.Empty));

    /// <summary>Gets the path of the player's <c>config.ini</c>, the same one the game uses by itself.</summary>
    /// <returns>The path, or null when the system names no folder for the user.</returns>
    public static string? TryGetDefaultPath()
    {
        if (OperatingSystem.IsWindows())
        {
            return InStore(
                Environment.GetEnvironmentVariable("LOCALAPPDATA"),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        }

        var home = FirstFolder(
            Environment.GetEnvironmentVariable("HOME"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (OperatingSystem.IsMacOS())
        {
            return home is null ? null : InStore(Path.Combine(home, "Library", "Application Support"));
        }

        return InStore(
            Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"),
            home is null ? null : Path.Combine(home, ".config"));
    }

    /// <summary>
    /// Makes sure the player's <c>config.ini</c> exists: an older install's file is taken over once, otherwise the
    /// defaults are written. An existing file is never touched.
    /// </summary>
    /// <param name="legacyClientDir">The client folder, which held config.ini in older installs.</param>
    /// <param name="targetPath">The player's config.ini.</param>
    /// <returns>
    /// False when the older install has a config.ini which can't be read right now. Nothing is written then, so the
    /// player's settings are still taken over next time instead of being hidden behind defaults.
    /// </returns>
    public static bool EnsureSeeded(string? legacyClientDir, string targetPath)
    {
        var target = Normalize(targetPath, nameof(targetPath));
        if (File.Exists(target))
        {
            return true;
        }

        var content = Defaults;
        var legacy = string.IsNullOrWhiteSpace(legacyClientDir)
            ? null
            : TryNormalize(Path.Combine(legacyClientDir.Trim(), FileName));
        if (legacy is not null && File.Exists(legacy))
        {
            try
            {
                content = UserFile.ReadAllBytes(legacy, MaxBytes);
            }
            catch (InvalidDataException)
            {
                // Not a settings file any more. It stays where it is.
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        UserFile.WriteAtomically(target, content, overwrite: false);
        return true;
    }

    /// <summary>
    /// Does <see cref="EnsureSeeded"/> before the game starts. A failure doesn't matter then: the game uses the older
    /// install's file where it is, or its defaults.
    /// </summary>
    /// <param name="legacyClientDir">The client folder.</param>
    /// <param name="targetPath">The player's config.ini.</param>
    public static void TrySeed(string? legacyClientDir, string? targetPath)
    {
        if (targetPath is null)
        {
            return;
        }

        try
        {
            EnsureSeeded(legacyClientDir, targetPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // See above.
        }
    }

    /// <summary>Returns the full path, or null when it is relative or can't be a path.</summary>
    /// <param name="path">The path as given.</param>
    /// <returns>The full path or null.</returns>
    public static string? TryNormalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl))
        {
            return null;
        }

        var trimmed = path.Trim();
        if (!Path.IsPathFullyQualified(trimmed))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Returns the full path of a <c>config.ini</c>.</summary>
    /// <param name="path">The path as given.</param>
    /// <param name="parameterName">The caller's parameter, for the exception.</param>
    /// <returns>The full path.</returns>
    /// <exception cref="ArgumentException">The path is relative or contains control characters.</exception>
    public static string Normalize(string path, string parameterName) =>
        TryNormalize(path)
        ?? throw new ArgumentException("The path must be complete and must not contain control characters.", parameterName);

    /// <summary>Returns the realm key as the game takes it (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</summary>
    /// <param name="realm">The chosen realm.</param>
    /// <returns>The key, or null when there is none to pass.</returns>
    public static string? NormalizeRealm(string? realm)
    {
        var key = realm?.Trim().ToLowerInvariant();
        return key is { Length: > 0 and <= 16 }
            && key.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-')
            ? key
            : null;
    }

    /// <summary>Returns <c>&lt;folder&gt;/HNMO/config.ini</c> for the first folder which is a complete path.</summary>
    /// <param name="folders">The candidates in order.</param>
    /// <returns>The path or null.</returns>
    internal static string? InStore(params string?[] folders) =>
        FirstFolder(folders) is { } folder ? Path.Combine(folder, StoreFolder, FileName) : null;

    private static string? FirstFolder(params string?[] folders) =>
        folders.Select(TryNormalize).FirstOrDefault(folder => folder is not null);
}
