// <copyright file="LauncherPaths.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.IO;
using HNMO.ClientLauncher.Core;

/// <summary>
/// The launcher's per-user store, <c>%LocalAppData%\HNMO</c>: the server list, the saved logins and its language.
/// The game's own settings are in <see cref="ConfigIniSettingsStore.GetUserConfigIniPath"/>.
/// </summary>
public static class LauncherPaths
{
    /// <summary>Gets the per-user HNMO data directory (<c>%LocalAppData%\HNMO</c>).</summary>
    public static string UserDataDirectory =>
        TryGetUserDataDirectory()
        ?? throw new InvalidOperationException(
            "Could not resolve a per-user local application data directory (%LocalAppData%).");

    /// <summary>Gets the saved server catalog path (<c>%LocalAppData%\HNMO\servers.json</c>).</summary>
    public static string ServersCatalogPath => Path.Combine(UserDataDirectory, "servers.json");

    /// <summary>Gets the saved DPAPI credentials path (<c>%LocalAppData%\HNMO\creds.json</c>).</summary>
    public static string CredentialsPath => Path.Combine(UserDataDirectory, "creds.json");

    /// <summary>Gets the file with the launcher's own language (<c>%LocalAppData%\HNMO\launcher-settings.json</c>).</summary>
    public static string LauncherSettingsPath => Path.Combine(UserDataDirectory, "launcher-settings.json");

    internal static string? TryGetUserDataDirectory()
    {
        if (!string.IsNullOrWhiteSpace(ServerCatalog.UserDataDirectoryOverrideForTests))
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(ServerCatalog.UserDataDirectoryOverrideForTests.Trim()));
        }

        if (UserFile.TryNormalizePath(Environment.GetEnvironmentVariable(ServerCatalog.TestUserDataDirectoryEnvVar)) is { } testEnvDir)
        {
            return testEnvDir;
        }

        return TryResolveUserDataDirectory(
            Environment.GetEnvironmentVariable("LOCALAPPDATA"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }

    internal static string GetUserDataDirectoryOrFallback() =>
        TryGetUserDataDirectory()
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HNMO");

    internal static string? TryResolveUserDataDirectory(string? localAppDataEnv, string? localAppDataFolder) =>
        (UserFile.TryNormalizePath(localAppDataEnv) ?? UserFile.TryNormalizePath(localAppDataFolder)) is { } folder
            ? Path.Combine(folder, "HNMO")
            : null;
}
