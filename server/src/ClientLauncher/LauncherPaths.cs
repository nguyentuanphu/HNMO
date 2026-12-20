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
    internal const long MaxConfigCopyBytes = 256 * 1024;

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

    private static readonly byte[] DefaultConfigIniBytes = Utf8NoBom.GetBytes(DefaultConfigIniTemplate);

    /// <summary>Gets the per-user HNMO data directory (<c>%LocalAppData%\HNMO</c>).</summary>
    public static string UserDataDirectory =>
        TryGetUserDataDirectory()
        ?? throw new InvalidOperationException(
            "Could not resolve a per-user local application data directory (%LocalAppData%).");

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
            : NormalizeExplicitConfigPath(targetConfigPath, nameof(targetConfigPath));

        if (File.Exists(target))
        {
            return target;
        }

        var parent = Path.GetDirectoryName(target);
        if (string.IsNullOrWhiteSpace(parent))
        {
            throw new InvalidOperationException($"Target config path has no parent directory: {target}");
        }

        Directory.CreateDirectory(parent);

        string? legacyFullPath = null;
        if (!string.IsNullOrWhiteSpace(legacyClientDir) && !ContainsControlChars(legacyClientDir))
        {
            var candidateLegacy = TryNormalizeConfigPath(Path.Combine(legacyClientDir.Trim(), "config.ini"));
            if (candidateLegacy is not null
                && !string.Equals(candidateLegacy, target, StringComparison.OrdinalIgnoreCase))
            {
                legacyFullPath = candidateLegacy;
            }
        }

        var tempPath = Path.Combine(parent, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        try
        {
            var copiedLegacy = false;
            using (var dest = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                if (legacyFullPath is not null && File.Exists(legacyFullPath))
                {
                    try
                    {
                        var attrs = File.GetAttributes(legacyFullPath);
                        if ((attrs & FileAttributes.ReparsePoint) == 0)
                        {
                            using var src = new FileStream(legacyFullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                            if (src.Length <= MaxConfigCopyBytes)
                            {
                                CopyBounded(src, dest, MaxConfigCopyBytes, out var exceededLimit);
                                if (!exceededLimit)
                                {
                                    copiedLegacy = true;
                                }
                                else
                                {
                                    dest.SetLength(0);
                                    dest.Position = 0;
                                }
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Locked, unreadable, or vanished legacy file; discard partial bytes and fall back to defaults.
                        dest.SetLength(0);
                        dest.Position = 0;
                    }
                }

                if (!copiedLegacy)
                {
                    dest.Write(DefaultConfigIniBytes);
                }

                dest.Flush(flushToDisk: true);
            }

            try
            {
                File.Move(tempPath, target, overwrite: false);
            }
            catch (IOException) when (File.Exists(target))
            {
                TryDeleteFile(tempPath);
            }

            return target;
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    internal static string? TryGetUserDataDirectory() =>
        TryResolveUserDataDirectory(
            Environment.GetEnvironmentVariable("LOCALAPPDATA"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    internal static string GetUserDataDirectoryOrFallback() =>
        TryGetUserDataDirectory()
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HNMO");

    internal static bool ContainsControlChars(string value) =>
        value.Any(char.IsControl);

    internal static string? TryNormalizeConfigPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || ContainsControlChars(rawPath))
        {
            return null;
        }

        var trimmed = rawPath.Trim();
        if (!Path.IsPathFullyQualified(trimmed))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    internal static string NormalizeExplicitConfigPath(string rawPath, string paramName) =>
        TryNormalizeConfigPath(rawPath)
        ?? throw new ArgumentException(
            "Config path must be fully qualified and must not contain control characters.",
            paramName);

    internal static string? TryResolveUserDataDirectory(string? localAppDataEnv, string? localAppDataFolder)
    {
        if (TryNormalizeBaseDirectory(localAppDataEnv, out var envDir))
        {
            return Path.Combine(envDir, "HNMO");
        }

        if (TryNormalizeBaseDirectory(localAppDataFolder, out var folderDir))
        {
            return Path.Combine(folderDir, "HNMO");
        }

        return null;
    }

    private static void CopyBounded(Stream source, Stream destination, long maxBytes, out bool exceededLimit)
    {
        var buffer = new byte[4096];
        long total = 0;
        exceededLimit = false;

        while (true)
        {
            var remaining = maxBytes - total;
            var toRead = remaining > 0 ? (int)Math.Min(buffer.Length, remaining) : 1;
            var read = source.Read(buffer, 0, toRead);
            if (read == 0)
            {
                return;
            }

            if (remaining <= 0)
            {
                exceededLimit = true;
                return;
            }

            destination.Write(buffer, 0, read);
            total += read;
        }
    }

    private static bool TryNormalizeBaseDirectory(string? rawPath, out string normalized)
    {
        if (!string.IsNullOrWhiteSpace(rawPath) && !ContainsControlChars(rawPath))
        {
            var trimmed = rawPath.Trim();
            if (Path.IsPathFullyQualified(trimmed))
            {
                try
                {
                    normalized = Path.GetFullPath(trimmed);
                    return true;
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    // Ignore malformed path values and try fallback sources.
                }
            }
        }

        normalized = string.Empty;
        return false;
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup for temporary files.
        }
    }
}
