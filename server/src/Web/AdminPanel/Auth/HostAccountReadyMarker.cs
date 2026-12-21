// <copyright file="HostAccountReadyMarker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.IO;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Manages the shared <c>save/host-account-ready.json</c> marker and atomic <c>save/api-key.txt</c>
/// persistence for first-run host account creation inside AdminPanel.
/// </summary>
public static class HostAccountReadyMarker
{
    /// <summary>File name inside the save folder indicating that a host Administrator account exists.</summary>
    public const string FileName = "host-account-ready.json";

    /// <summary>Default website API key file name inside the save folder.</summary>
    public const string WebsiteApiKeyFileName = "api-key.txt";

    /// <summary>Optional environment variable overriding the website API key file path.</summary>
    public const string WebsiteApiKeyFileEnvVar = "HNMO_WEBSITE_API_KEY_FILE";

    /// <summary>Resolves the configured <c>hnmo-settings.json</c> path.</summary>
    /// <param name="services">Optional request/component service provider.</param>
    /// <returns>The full settings file path.</returns>
    public static string ResolveSettingsPath(IServiceProvider? services = null)
    {
        var configured = services?.GetService<IHostSettingsService>()?.SettingsFilePath;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        return Path.GetFullPath(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
    }

    /// <summary>Resolves the <c>save</c> directory matching the active settings file path.</summary>
    /// <param name="services">Optional request/component service provider.</param>
    /// <returns>The full save directory path, or <see langword="null"/> if it cannot be determined.</returns>
    public static string? ResolveSaveDir(IServiceProvider? services = null)
        => Path.GetDirectoryName(ResolveSettingsPath(services));

    /// <summary>Resolves the website API key file path matching the bridge <c>PortalOptions.ApiKeyFile</c> default.</summary>
    /// <param name="services">Optional request/component service provider.</param>
    /// <param name="saveDir">The resolved save directory.</param>
    /// <returns>The full path to the API key file.</returns>
    public static string ResolveWebsiteKeyPath(IServiceProvider? services, string saveDir)
    {
        var fromEnv = Environment.GetEnvironmentVariable(WebsiteApiKeyFileEnvVar);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return Path.GetFullPath(fromEnv);
        }

        var config = services?.GetService<IConfiguration>();
        var configured = config?["AdminPanel:ApiKeyFile"] ?? config?["Portal:ApiKeyFile"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.IsPathRooted(configured)
                ? Path.GetFullPath(configured)
                : Path.GetFullPath(Path.Combine(saveDir, configured));
        }

        return Path.Combine(saveDir, WebsiteApiKeyFileName);
    }

    /// <summary>Checks whether <c>host-account-ready.json</c> exists in <paramref name="saveDir"/>.</summary>
    /// <param name="saveDir">The save directory.</param>
    /// <returns><see langword="true"/> if the marker file exists; otherwise <see langword="false"/>.</returns>
    public static bool IsReady(string? saveDir)
        => !string.IsNullOrWhiteSpace(saveDir) && File.Exists(Path.Combine(saveDir, FileName));

    /// <summary>Writes <c>host-account-ready.json</c> atomically if it does not already exist.</summary>
    /// <param name="saveDir">The save directory.</param>
    /// <param name="logger">Optional logger for I/O warnings.</param>
    /// <returns><see langword="true"/> if the marker exists or was written cleanly.</returns>
    public static bool EnsureWrittenIfMissing(string? saveDir, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(saveDir))
        {
            return false;
        }

        var markerPath = Path.Combine(saveDir, FileName);
        if (File.Exists(markerPath))
        {
            return true;
        }

        var payload = JsonSerializer.Serialize(new { completedUtc = DateTimeOffset.UtcNow });
        if (TryWriteAtomic(markerPath, payload, logger))
        {
            return true;
        }

        return File.Exists(markerPath);
    }

    /// <summary>
    /// Persists the newly generated website API key atomically without overwriting an existing non-empty key file.
    /// </summary>
    /// <param name="keyPath">The destination API key file path.</param>
    /// <param name="websiteKey">The plain-text key generated with the first host account.</param>
    /// <param name="logger">Optional logger for I/O warnings.</param>
    /// <returns><c>"created"</c>, <c>"kept"</c>, or <c>"failed"</c>.</returns>
    public static string WriteWebsiteKeyIfMissing(string? keyPath, string? websiteKey, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(keyPath))
        {
            return "failed";
        }

        if (IsLinkOrReparsePoint(keyPath))
        {
            logger?.LogWarning("Refusing to write website API key to symlink or reparse point {KeyPath}.", keyPath);
            return "failed";
        }

        try
        {
            if (File.Exists(keyPath))
            {
                var existing = File.ReadAllText(keyPath).Trim();
                if (existing.Length > 0)
                {
                    return "kept";
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            logger?.LogWarning(ex, "Could not inspect existing website API key file {KeyPath}.", keyPath);
            return "failed";
        }

        if (!IsHeaderSafe(websiteKey))
        {
            return "failed";
        }

        return TryWriteAtomic(keyPath, websiteKey!, logger) ? "created" : "failed";
    }

    /// <summary>Checks whether a string is safe to send in an HTTP header (non-empty printable ASCII without whitespace).</summary>
    /// <param name="key">Candidate key string.</param>
    /// <returns><see langword="true"/> when header-safe; otherwise <see langword="false"/>.</returns>
    public static bool IsHeaderSafe(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        foreach (var ch in key)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch) || ch > 0x7E)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks whether a file path is a symbolic link or reparse point.</summary>
    /// <param name="path">Target path.</param>
    /// <returns><see langword="true"/> if link/reparse point or unreadable; otherwise <see langword="false"/>.</returns>
    public static bool IsLinkOrReparsePoint(string path)
    {
        try
        {
            if (File.ResolveLinkTarget(path, returnFinalTarget: false) is not null)
            {
                return true;
            }

            if (File.Exists(path))
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return true;
        }

        return false;
    }

    private static bool TryWriteAtomic(string path, string content, ILogger? logger)
    {
        if (IsLinkOrReparsePoint(path))
        {
            logger?.LogWarning("Refusing to write host setup file to symlink or reparse point {Path}.", path);
            return false;
        }

        try
        {
            var dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir))
            {
                return false;
            }

            Directory.CreateDirectory(dir);
            var tempPath = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (!OperatingSystem.IsWindows())
                    {
                        File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    }

                    var bytes = Encoding.UTF8.GetBytes(content);
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(flushToDisk: true);
                }

                File.Move(tempPath, path, overwrite: true);
                return true;
            }
            catch
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                }

                throw;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            logger?.LogWarning(ex, "Could not write host setup file {Path}.", path);
            return false;
        }
    }
}
