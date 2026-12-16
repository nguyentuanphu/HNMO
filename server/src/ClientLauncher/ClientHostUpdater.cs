// <copyright file="ClientHostUpdater.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

/// <summary>
/// A file entry in a host's desktop client update manifest (<c>/api/client-update/manifest.json</c>).
/// </summary>
public sealed record ClientManifestFile(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("size")] long Size);

/// <summary>
/// Manifest published by a host's server for branded desktop client updates (i130).
/// </summary>
public sealed record ClientUpdateManifest(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("minVersion")] string? MinVersion,
    [property: JsonPropertyName("forceUpdate")] bool ForceUpdate,
    [property: JsonPropertyName("brandName")] string? BrandName,
    [property: JsonPropertyName("files")] IReadOnlyList<ClientManifestFile> Files);

/// <summary>
/// Result of comparing local desktop client files against a host's manifest.
/// </summary>
public sealed record ClientUpdatePlan(
    bool UpdateAvailable,
    bool ForceRequired,
    IReadOnlyList<ClientManifestFile> FilesToDownload);

/// <summary>
/// Fetches and verifies desktop client updates from the host's own server by SHA-256 (i130).
/// </summary>
public static class ClientHostUpdater
{
    public const string VersionFileName = "client-version.txt";

    /// <summary>
    /// Fallback version file shipped alongside the launcher executable in clean client packages.
    /// </summary>
    public const string FallbackVersionFileName = "version.txt";

    private const string UnknownVersion = "0.0.0";

    public static bool IsSafeRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Length > 260)
        {
            return false;
        }

        if (relativePath.StartsWith('/') || relativePath.StartsWith('\\') || relativePath.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        var parts = relativePath.Replace('\\', '/').Split('/');
        return parts.All(p => p.Length > 0 && p != "." && p != "..");
    }

    public static int CompareVersions(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(b))
        {
            return 0;
        }

        if (Version.TryParse(a?.Trim(), out var va) && Version.TryParse(b?.Trim(), out var vb))
        {
            return va.CompareTo(vb);
        }

        return string.Compare(a?.Trim() ?? string.Empty, b?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads the installed client version from <see cref="VersionFileName"/>, falling back to
    /// <see cref="FallbackVersionFileName"/> only when the primary file is missing.
    /// </summary>
    /// <param name="clientDir">The client installation directory.</param>
    /// <returns>The trimmed version string, or <c>"0.0.0"</c> when missing, empty, or unreadable.</returns>
    public static string ReadLocalVersion(string clientDir) => ReadLocalVersion(clientDir, log: null);

    /// <summary>
    /// Reads the installed client version from <see cref="VersionFileName"/>, falling back to
    /// <see cref="FallbackVersionFileName"/> only when the primary file is missing, and logs warnings
    /// via <see cref="Trace"/> and <paramref name="log"/>.
    /// </summary>
    /// <param name="clientDir">The client installation directory.</param>
    /// <param name="log">Optional sink receiving warning messages for unreadable files or version mismatches.</param>
    /// <returns>The trimmed version string, or <c>"0.0.0"</c> when missing, empty, or unreadable.</returns>
    public static string ReadLocalVersion(string clientDir, Action<string>? log)
    {
        if (string.IsNullOrWhiteSpace(clientDir))
        {
            return UnknownVersion;
        }

        var primaryPath = Path.Combine(clientDir, VersionFileName);
        var fallbackPath = Path.Combine(clientDir, FallbackVersionFileName);

        if (!File.Exists(primaryPath))
        {
            var fallback = TryReadVersionFile(fallbackPath, out var fallbackError);
            if (fallbackError is not null)
            {
                Warn(log, $"Failed to read '{fallbackPath}': {fallbackError}");
                return UnknownVersion;
            }

            return fallback ?? UnknownVersion;
        }

        var primary = TryReadVersionFile(primaryPath, out var primaryError);
        if (primaryError is not null)
        {
            Warn(log, $"Failed to read '{primaryPath}': {primaryError}");
            return UnknownVersion;
        }

        if (primary is null)
        {
            Warn(log, $"Primary version file '{primaryPath}' is empty.");
            return UnknownVersion;
        }

        if (File.Exists(fallbackPath))
        {
            var fallback = TryReadVersionFile(fallbackPath, out var fallbackReadError);
            if (fallbackReadError is not null)
            {
                Warn(log, $"Failed to read '{fallbackPath}' while comparing with '{primaryPath}': {fallbackReadError}");
            }
            else if (fallback is not null && !string.Equals(primary, fallback, StringComparison.OrdinalIgnoreCase))
            {
                Warn(
                    log,
                    $"Version mismatch in '{clientDir}': {VersionFileName}='{primary}' disagrees with {FallbackVersionFileName}='{fallback}'; using {VersionFileName}.");
            }
        }

        return primary;
    }

    public static ClientUpdatePlan PlanUpdate(ClientUpdateManifest manifest, string clientDir, string? localVersion = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        localVersion ??= ReadLocalVersion(clientDir);

        var belowMin = !string.IsNullOrWhiteSpace(manifest.MinVersion) && CompareVersions(localVersion, manifest.MinVersion) < 0;
        var newerAvailable = CompareVersions(localVersion, manifest.Version) < 0;
        var toDownload = new List<ClientManifestFile>();

        foreach (var entry in manifest.Files)
        {
            if (!IsSafeRelativePath(entry.Path))
            {
                throw new InvalidDataException($"Unsafe manifest file path: '{entry.Path}'.");
            }

            var target = Path.Combine(clientDir, entry.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(target) || !string.Equals(ComputeFileSha256(target), entry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                toDownload.Add(entry);
            }
        }

        var updateAvailable = toDownload.Count > 0 || newerAvailable;
        var forceRequired = updateAvailable && (manifest.ForceUpdate || belowMin);
        return new ClientUpdatePlan(updateAvailable, forceRequired, toDownload);
    }

    public static async Task<ClientUpdateManifest?> FetchManifestAsync(HttpClient http, string baseUrl, CancellationToken cancellationToken = default)
    {
        var url = baseUrl.TrimEnd('/') + "/api/client-update/manifest.json";
        using var res = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
        {
            return null;
        }

        await using var stream = await res.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync<ClientUpdateManifest>(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public static async Task ApplyUpdateAsync(
        HttpClient http,
        string baseUrl,
        string clientDir,
        ClientUpdateManifest manifest,
        ClientUpdatePlan plan,
        CancellationToken cancellationToken = default)
    {
        var rootFull = Path.GetFullPath(clientDir);
        var filesBase = baseUrl.TrimEnd('/') + "/api/client-update/files/";

        foreach (var entry in plan.FilesToDownload)
        {
            if (!IsSafeRelativePath(entry.Path))
            {
                throw new InvalidDataException($"Unsafe manifest file path: '{entry.Path}'.");
            }

            var target = Path.GetFullPath(Path.Combine(rootFull, entry.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Manifest path escapes client directory: '{entry.Path}'.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var fileUrl = filesBase + string.Join('/', entry.Path.Split('/').Select(Uri.EscapeDataString));
            var bytes = await http.GetByteArrayAsync(fileUrl, cancellationToken).ConfigureAwait(false);
            var actualHash = Convert.ToHexString(SHA256.HashData(bytes));
            if (!string.Equals(actualHash, entry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    string.Format(CultureInfo.InvariantCulture, "SHA-256 mismatch for '{0}': expected {1}, got {2}.", entry.Path, entry.Sha256, actualHash));
            }

            var tmp = target + ".tmp";
            await File.WriteAllBytesAsync(tmp, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(tmp, target, overwrite: true);
        }

        await File.WriteAllTextAsync(Path.Combine(rootFull, VersionFileName), manifest.Version, cancellationToken).ConfigureAwait(false);
    }

    public static string ComputeFileSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string? TryReadVersionFile(string path, out string? error)
    {
        if (!File.Exists(path))
        {
            error = null;
            return null;
        }

        try
        {
            var value = File.ReadAllText(path).Trim();
            error = null;
            return value.Length > 0 ? value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return null;
        }
    }

    private static void Warn(Action<string>? log, string message)
    {
        Trace.TraceWarning(message);
        log?.Invoke(message);
    }
}
