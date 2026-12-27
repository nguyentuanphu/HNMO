// <copyright file="HostProfileLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

/// <summary>
/// Locates and validates <c>hnmo-server.json</c> and resolves the active macOS/desktop client data directory
/// across portable folders and macOS <c>HNMO.app/Contents/MacOS</c> bundle layouts.
/// </summary>
public static class HostProfileLoader
{
    /// <summary>
    /// Standard server-profile file name downloaded from a host's website.
    /// </summary>
    public const string ProfileFileName = "hnmo-server.json";

    /// <summary>
    /// Environment variable name overriding the per-user launcher data directory during tests.
    /// </summary>
    public const string TestUserDataDirectoryEnvVar = "HNMO_TEST_USER_DATA_DIR";

    private const int SupportedSchemaVersion = 1;
    private const int MaxFileBytes = 65536;

    /// <summary>
    /// Gets the running launcher executable directory.
    /// </summary>
    public static string LauncherDirectory =>
        TrimTrailingSeparators(AppContext.BaseDirectory);

    /// <summary>
    /// Gets or sets an in-process user-data directory override for tests.
    /// </summary>
    internal static string? UserDataDirectoryOverrideForTests { get; set; }

    /// <summary>
    /// Enumerates candidate directories for locating <c>hnmo-server.json</c> starting from <paramref name="launcherDirectory"/>.
    /// Inside <c>HNMO.app/Contents/MacOS</c>, prioritizes the folder containing <c>HNMO.app</c>, then <c>Contents/Resources</c>,
    /// then <c>Contents/MacOS</c>.
    /// </summary>
    /// <param name="launcherDirectory">Directory containing the launcher binary, or <c>null</c> for <see cref="LauncherDirectory"/>.</param>
    /// <returns>Ordered, deduplicated list of existing directories.</returns>
    public static IReadOnlyList<string> GetProfileSearchDirectories(string? launcherDirectory = null)
    {
        var baseDir = TrimTrailingSeparators(string.IsNullOrWhiteSpace(launcherDirectory) ? LauncherDirectory : launcherDirectory);
        var candidates = new List<string>();
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        void AddIfNew(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                return;
            }

            var full = TrimTrailingSeparators(Path.GetFullPath(dir));
            if (seen.Add(full))
            {
                candidates.Add(full);
            }
        }

        if (TryGetAppBundleDirectories(baseDir, out var resourcesDir, out var bundleParentDir))
        {
            // A profile downloaded beside HNMO.app should take precedence over embedded bundle assets.
            AddIfNew(bundleParentDir);
            AddIfNew(resourcesDir);
        }

        AddIfNew(baseDir);
        return candidates;
    }

    /// <summary>
    /// Resolves the root folder holding client assets (<c>Data/hnmo.pak</c>, <c>HNMO-game.app</c>, <c>config.ini</c>).
    /// </summary>
    /// <param name="launcherDirectory">Launcher binary directory.</param>
    /// <param name="configuredDirectory">Optional user-configured client folder path.</param>
    /// <returns>The resolved client root directory.</returns>
    public static string ResolveClientDataDirectory(string? launcherDirectory = null, string? configuredDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredDirectory))
        {
            var customFull = TrimTrailingSeparators(Path.GetFullPath(configuredDirectory));
            if (ContainsClientMarker(customFull))
            {
                return customFull;
            }
        }

        var baseDir = TrimTrailingSeparators(string.IsNullOrWhiteSpace(launcherDirectory) ? LauncherDirectory : launcherDirectory);
        if (TryGetAppBundleDirectories(baseDir, out var resourcesDir, out var bundleParentDir))
        {
            if (ContainsClientMarker(resourcesDir))
            {
                return resourcesDir;
            }

            if (ContainsClientMarker(bundleParentDir))
            {
                return bundleParentDir;
            }
        }

        if (ContainsClientMarker(baseDir))
        {
            return baseDir;
        }

        return TryGetAppBundleDirectories(baseDir, out var fallbackResources, out _)
            ? fallbackResources
            : baseDir;
    }

    /// <summary>
    /// Resolves a writable directory for user launcher settings, server lists, and cached assets.
    /// </summary>
    /// <param name="overrideBaseDirectory">Optional test override path.</param>
    /// <returns>Writable application-data directory path.</returns>
    public static string GetUserDataDirectory(string? overrideBaseDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideBaseDirectory))
        {
            return TrimTrailingSeparators(Path.GetFullPath(overrideBaseDirectory.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(UserDataDirectoryOverrideForTests))
        {
            return TrimTrailingSeparators(Path.GetFullPath(UserDataDirectoryOverrideForTests.Trim()));
        }

        var envOverride = Environment.GetEnvironmentVariable(TestUserDataDirectoryEnvVar);
        if (!string.IsNullOrWhiteSpace(envOverride))
        {
            return TrimTrailingSeparators(Path.GetFullPath(envOverride.Trim()));
        }

        return GetRealUserDataDirectory();
    }

    /// <summary>
    /// Resolves the writable per-user client data folder used for downloaded updates on macOS
    /// so files are never modified inside <c>HNMO.app/Contents/Resources/</c>.
    /// </summary>
    /// <param name="overrideBaseDirectory">Optional test override user-data directory.</param>
    /// <returns>Path to <c>&lt;UserDataDirectory&gt;/client-data</c>.</returns>
    public static string GetUserClientDataDirectory(string? overrideBaseDirectory = null) =>
        Path.Combine(GetUserDataDirectory(overrideBaseDirectory), "client-data");

    /// <summary>
    /// Searches the bundle/folder hierarchy for <c>hnmo-server.json</c> and parses it.
    /// </summary>
    /// <param name="launcherDirectory">Directory where the launcher runs, or <c>null</c> for default.</param>
    /// <returns>A <see cref="HostProfileResult"/> indicating loaded, missing, or invalid profile.</returns>
    public static HostProfileResult Load(string? launcherDirectory = null)
    {
        foreach (var directory in GetProfileSearchDirectories(launcherDirectory))
        {
            var candidate = Path.Combine(directory, ProfileFileName);
            if (File.Exists(candidate))
            {
                return LoadFromFile(candidate);
            }
        }

        return new HostProfileResult(HostProfileStatus.NotFound, null);
    }

    /// <summary>
    /// Parses a specific <c>hnmo-server.json</c> file.
    /// </summary>
    /// <param name="filePath">Full path to the profile JSON file.</param>
    /// <returns>A <see cref="HostProfileResult"/>.</returns>
    public static HostProfileResult LoadFromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new HostProfileResult(HostProfileStatus.NotFound, null);
        }

        try
        {
            var info = new FileInfo(filePath);
            if (info.Length > MaxFileBytes)
            {
                return new HostProfileResult(HostProfileStatus.Invalid, null, "hnmo-server.json exceeds maximum allowed size.");
            }

            var json = File.ReadAllText(filePath);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new HostProfileResult(HostProfileStatus.Invalid, null, "hnmo-server.json root must be a JSON object.");
            }

            var root = doc.RootElement;
            if (!root.TryGetProperty("schemaVersion", out var schemaProp) ||
                schemaProp.ValueKind != JsonValueKind.Number ||
                !schemaProp.TryGetInt32(out var schemaVersion) ||
                schemaVersion != SupportedSchemaVersion)
            {
                return new HostProfileResult(HostProfileStatus.Invalid, null, "hnmo-server.json schemaVersion must be 1.");
            }

            var rawHost = root.TryGetProperty("host", out var hostProp) && hostProp.ValueKind == JsonValueKind.String
                ? hostProp.GetString()
                : null;
            var host = GameLauncher.ValidateClientHost(rawHost);
            if (host is null)
            {
                return new HostProfileResult(HostProfileStatus.Invalid, null, "hnmo-server.json has missing or invalid host.");
            }

            if (!root.TryGetProperty("port", out var portProp) ||
                portProp.ValueKind != JsonValueKind.Number ||
                !portProp.TryGetInt32(out var port) ||
                port < 1 ||
                port > 65535)
            {
                return new HostProfileResult(HostProfileStatus.Invalid, null, "hnmo-server.json port must be 1..65535.");
            }

            var displayName = root.TryGetProperty("displayName", out var nameProp) &&
                              nameProp.ValueKind == JsonValueKind.String &&
                              !string.IsNullOrWhiteSpace(nameProp.GetString())
                ? nameProp.GetString()!.Trim()
                : host;

            var serverId = root.TryGetProperty("serverId", out var idProp) && idProp.ValueKind == JsonValueKind.String
                ? NullIfEmpty(idProp.GetString())
                : null;

            string? websiteUrl = null;
            if (root.TryGetProperty("websiteUrl", out var urlProp) &&
                urlProp.ValueKind == JsonValueKind.String &&
                Uri.TryCreate(urlProp.GetString()?.Trim(), UriKind.Absolute, out var parsedSite) &&
                (string.Equals(parsedSite.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(parsedSite.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                websiteUrl = parsedSite.GetLeftPart(UriPartial.Authority);
            }

            string? season = null;
            if (root.TryGetProperty("season", out var seasonProp) && seasonProp.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(seasonProp.GetString()))
            {
                season = UriSchemeRegistrar.NormalizeSeason(seasonProp.GetString());
            }

            string? clientUpdatePublicKeyPem = null;
            if (root.TryGetProperty("clientUpdatePublicKeyPem", out var keyPemProp) &&
                keyPemProp.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(keyPemProp.GetString()))
            {
                if (!ClientUpdateKeyPinStore.TryValidatePublicKeyPem(
                        System.Text.Encoding.UTF8.GetBytes(keyPemProp.GetString()!),
                        out var normalizedPem,
                        out _))
                {
                    return new HostProfileResult(
                        HostProfileStatus.Invalid,
                        null,
                        "hnmo-server.json clientUpdatePublicKeyPem is not a valid Ed25519 SPKI public key.");
                }

                clientUpdatePublicKeyPem = normalizedPem;
            }

            var profile = new HostProfile(
                host,
                port,
                displayName,
                serverId,
                websiteUrl,
                season,
                Path.GetFullPath(filePath),
                clientUpdatePublicKeyPem);
            return new HostProfileResult(HostProfileStatus.Loaded, profile);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return new HostProfileResult(HostProfileStatus.Invalid, null, exception.Message);
        }
    }

    /// <summary>
    /// Resolves the real OS per-user launcher data directory without applying test overrides.
    /// </summary>
    /// <returns>Real writable application-data directory path.</returns>
    internal static string GetRealUserDataDirectory()
    {
        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(home))
            {
                home = Environment.GetEnvironmentVariable("HOME") ?? string.Empty;
            }

            if (!string.IsNullOrWhiteSpace(home))
            {
                return Path.Combine(home, "Library", "Application Support", "HNMO-client");
            }
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } unixHome
                ? Path.Combine(unixHome, ".local", "share")
                : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }

        return string.IsNullOrWhiteSpace(localAppData)
            ? Path.Combine(Path.GetTempPath(), "HNMO-client")
            : Path.Combine(localAppData, "HNMO-client");
    }

    /// <summary>
    /// Detects macOS <c>*.app/Contents/MacOS</c> or <c>*.app/Contents/Resources</c> layout
    /// and computes the bundle's <c>Contents/Resources</c> and enclosing parent directory.
    /// </summary>
    /// <param name="directory">Candidate directory inside an app bundle.</param>
    /// <param name="resourcesDirectory">Resolved <c>Contents/Resources</c> path.</param>
    /// <param name="bundleParentDirectory">Directory containing the <c>.app</c> bundle.</param>
    /// <returns><c>true</c> if <paramref name="directory"/> lies inside a macOS bundle.</returns>
    internal static bool TryGetAppBundleDirectories(string directory, out string resourcesDirectory, out string bundleParentDirectory)
    {
        resourcesDirectory = string.Empty;
        bundleParentDirectory = string.Empty;
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        var normalized = TrimTrailingSeparators(Path.GetFullPath(directory));
        var leaf = Path.GetFileName(normalized);
        if (!string.Equals(leaf, "MacOS", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(leaf, "Resources", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var contentsDir = Path.GetDirectoryName(normalized);
        if (string.IsNullOrWhiteSpace(contentsDir) ||
            !string.Equals(Path.GetFileName(contentsDir), "Contents", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var appDir = Path.GetDirectoryName(contentsDir);
        if (string.IsNullOrWhiteSpace(appDir) || !appDir.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parent = Path.GetDirectoryName(appDir);
        if (string.IsNullOrWhiteSpace(parent))
        {
            return false;
        }

        resourcesDirectory = Path.Combine(contentsDir, "Resources");
        bundleParentDirectory = parent;
        return true;
    }

    private static bool ContainsClientMarker(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return false;
        }

        return File.Exists(Path.Combine(directory, "Data", "hnmo.pak")) ||
               Directory.Exists(Path.Combine(directory, "HNMO-game.app")) ||
               Directory.Exists(Path.Combine(directory, "Main.app")) ||
               File.Exists(Path.Combine(directory, "config.ini"));
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string TrimTrailingSeparators(string path) =>
        path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
