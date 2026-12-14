// <copyright file="GameExeLocator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.IO;

/// <summary>
/// Finds the game client (main.exe) the launcher starts.
/// </summary>
public static class GameExeLocator
{
    /// <summary>
    /// The file name of the game client in a host's package.
    /// </summary>
    public const string DefaultFileName = @"game\HNMO-game.exe";

    /// <summary>
    /// Resolves the configured path to an existing file. A relative path is relative to the launcher's folder
    /// (not the working directory, which a shortcut may change).
    /// </summary>
    /// <param name="configuredPath">The remembered path, may be empty or relative.</param>
    /// <param name="launcherDirectory">The folder of the launcher executable.</param>
    /// <returns>The full path of the existing file, or <c>null</c> when there is none.</returns>
    public static string? Resolve(string? configuredPath, string launcherDirectory)
    {
        var candidate = string.IsNullOrWhiteSpace(configuredPath) ? DefaultFileName : configuredPath.Trim();
        try
        {
            var fullPath = Path.GetFullPath(Path.IsPathRooted(candidate) ? candidate : Path.Combine(launcherDirectory, candidate));
            return File.Exists(fullPath) ? fullPath : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
