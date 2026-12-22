// <copyright file="LauncherPaths.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.IO;
using HNMO.ClientLauncher.Core;

/// <summary>
/// The launcher's per-user store, <c>%LocalAppData%\HNMO</c>: the game's settings, the server list and the saved logins.
/// </summary>
public static class LauncherPaths
{
    /// <summary>Gets the per-user HNMO data directory (<c>%LocalAppData%\HNMO</c>).</summary>
    public static string UserDataDirectory =>
        TryGetUserDataDirectory()
        ?? throw new InvalidOperationException(
            "Could not resolve a per-user local application data directory (%LocalAppData%).");

    /// <summary>Gets the per-user client configuration path (<c>%LocalAppData%\HNMO\config.ini</c>).</summary>
    public static string UserConfigPath => Path.Combine(UserDataDirectory, UserGameConfig.FileName);

    /// <summary>Gets the saved server catalog path (<c>%LocalAppData%\HNMO\servers.json</c>).</summary>
    public static string ServersCatalogPath => Path.Combine(UserDataDirectory, "servers.json");

    /// <summary>Gets the saved DPAPI credentials path (<c>%LocalAppData%\HNMO\creds.json</c>).</summary>
    public static string CredentialsPath => Path.Combine(UserDataDirectory, "creds.json");

    /// <summary>Gets the file with the launcher's own language (<c>%LocalAppData%\HNMO\launcher-settings.json</c>).</summary>
    public static string LauncherSettingsPath => Path.Combine(UserDataDirectory, "launcher-settings.json");

    internal static string? TryGetUserDataDirectory() =>
        TryResolveUserDataDirectory(
            Environment.GetEnvironmentVariable("LOCALAPPDATA"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    internal static string GetUserDataDirectoryOrFallback() =>
        TryGetUserDataDirectory()
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HNMO");

    internal static string? TryResolveUserDataDirectory(string? localAppDataEnv, string? localAppDataFolder) =>
        (UserGameConfig.TryNormalize(localAppDataEnv) ?? UserGameConfig.TryNormalize(localAppDataFolder)) is { } folder
            ? Path.Combine(folder, "HNMO")
            : null;
}
