// <copyright file="ClientHostUpdater.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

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
/// Progress report emitted while downloading and verifying client update files.
/// </summary>
/// <param name="CompletedFiles">Number of files verified and written so far.</param>
/// <param name="TotalFiles">Total files to download.</param>
/// <param name="CurrentFile">Relative path of the file just processed.</param>
public sealed record ClientUpdateProgress(int CompletedFiles, int TotalFiles, string CurrentFile);

/// <summary>
/// Fetches and verifies desktop client updates from the host's own server by SHA-256 (i130).
/// </summary>
public static class ClientHostUpdater
{
    public const string VersionFileName = "client-version.txt";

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

    public static string ReadLocalVersion(string clientDir)
    {
        var path = Path.Combine(clientDir, VersionFileName);
        if (!File.Exists(path))
        {
            return "0.0.0";
        }

        try
        {
            var v = File.ReadAllText(path).Trim();
            return v.Length > 0 ? v : "0.0.0";
        }
        catch
        {
            return "0.0.0";
        }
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

    public static Task ApplyUpdateAsync(
        HttpClient http,
        string baseUrl,
        string clientDir,
        ClientUpdateManifest manifest,
        ClientUpdatePlan plan,
        CancellationToken cancellationToken = default) =>
        ApplyUpdateAsync(http, baseUrl, clientDir, manifest, plan, progress: null, cancellationToken);

    /// <summary>Downloads and verifies each planned file by SHA-256, reporting per-file progress.</summary>
    public static async Task ApplyUpdateAsync(
        HttpClient http,
        string baseUrl,
        string clientDir,
        ClientUpdateManifest manifest,
        ClientUpdatePlan plan,
        IProgress<ClientUpdateProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var rootFull = Path.GetFullPath(clientDir);
        var filesBase = baseUrl.TrimEnd('/') + "/api/client-update/files/";
        var total = plan.FilesToDownload.Count;
        var completed = 0;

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
            completed++;
            progress?.Report(new ClientUpdateProgress(completed, total, entry.Path));
        }

        await File.WriteAllTextAsync(Path.Combine(rootFull, VersionFileName), manifest.Version, cancellationToken).ConfigureAwait(false);
    }

    public static string ComputeFileSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
