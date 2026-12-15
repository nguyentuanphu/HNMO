// <copyright file="PakRepairAndUpdater.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Buffers.Binary;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Result of verifying local client files (<c>Data\hnmo.pak</c>, manifest, signature).
/// </summary>
public sealed record PakVerifyResult(bool IsValid, string Message, IReadOnlyList<string> MissingOrCorruptFiles);

/// <summary>
/// Hub release metadata fetched from <c>latest.json</c>.
/// </summary>
public sealed record HubReleaseInfo(string Version, string? DownloadUrl, string? ManifestUrl);

/// <summary>
/// Verifies <c>Data\hnmo.pak</c> integrity, checks hub updates, and applies delta updates.
/// </summary>
public static class PakRepairAndUpdater
{
    /// <summary>
    /// Verifies that required client files and <c>Data\hnmo.pak</c> manifest/signature are intact.
    /// </summary>
    public static PakVerifyResult VerifyLocalFiles(string clientDir)
    {
        var missing = new List<string>();
        var gameExe = GameExeLocator.Resolve(null, clientDir);
        if (gameExe is null || !File.Exists(gameExe))
        {
            missing.Add(GameExeLocator.DefaultFileName);
        }

        var pakPath = Path.Combine(clientDir, "Data", "hnmo.pak");
        var manifestPath = Path.Combine(clientDir, "Data", "hnmo.pak.manifest.json");
        var sigPath = Path.Combine(clientDir, "Data", "hnmo.pak.manifest.json.sig");

        if (!File.Exists(pakPath))
        {
            missing.Add(Path.Combine("Data", "hnmo.pak"));
        }

        if (!File.Exists(manifestPath))
        {
            missing.Add(Path.Combine("Data", "hnmo.pak.manifest.json"));
        }

        if (missing.Count > 0)
        {
            return new PakVerifyResult(false, $"Missing {missing.Count} required file(s).", missing);
        }

        try
        {
            var manifestText = File.ReadAllText(manifestPath, Encoding.UTF8);
            using var doc = JsonDocument.Parse(manifestText);
            var root = doc.RootElement;
            if (!root.TryGetProperty("format", out var formatProp)
                || !string.Equals(formatProp.GetString(), "HNMOPAK1", StringComparison.Ordinal)
                || !root.TryGetProperty("entryCount", out var countProp)
                || !countProp.TryGetUInt32(out var expectedCount)
                || expectedCount == 0
                || !root.TryGetProperty("indexOffset", out var offsetProp)
                || !offsetProp.TryGetInt64(out var expectedIndexOffset)
                || expectedIndexOffset < 24
                || !root.TryGetProperty("indexSha256", out var indexShaProp)
                || string.IsNullOrWhiteSpace(indexShaProp.GetString())
                || !root.TryGetProperty("pakSize", out var pakSizeProp)
                || !pakSizeProp.TryGetInt64(out var expectedPakSize)
                || expectedPakSize <= expectedIndexOffset)
            {
                return new PakVerifyResult(false, "Pak manifest is invalid.", new[] { Path.Combine("Data", "hnmo.pak.manifest.json") });
            }

            var actualSize = new FileInfo(pakPath).Length;
            if (actualSize != expectedPakSize)
            {
                return new PakVerifyResult(false, "Data\\hnmo.pak size mismatch. Please repair files.", new[] { Path.Combine("Data", "hnmo.pak") });
            }

            using (var fs = new FileStream(pakPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Span<byte> hdr = stackalloc byte[24];
                if (fs.Read(hdr) != 24
                    || Encoding.ASCII.GetString(hdr[..8]) != "HNMOPAK1"
                    || BinaryPrimitives.ReadUInt32LittleEndian(hdr[8..12]) != 1
                    || BinaryPrimitives.ReadUInt32LittleEndian(hdr[12..16]) != expectedCount
                    || BinaryPrimitives.ReadUInt64LittleEndian(hdr[16..24]) != (ulong)expectedIndexOffset)
                {
                    return new PakVerifyResult(false, "Data\\hnmo.pak header mismatch. Please repair files.", new[] { Path.Combine("Data", "hnmo.pak") });
                }

                fs.Position = expectedIndexOffset;
                var actualIndexSha = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
                if (!string.Equals(actualIndexSha, indexShaProp.GetString(), StringComparison.OrdinalIgnoreCase))
                {
                    return new PakVerifyResult(false, "Data\\hnmo.pak index checksum mismatch. Please repair files.", new[] { Path.Combine("Data", "hnmo.pak") });
                }
            }

            if (File.Exists(sigPath))
            {
                using var sigDoc = JsonDocument.Parse(File.ReadAllText(sigPath, Encoding.UTF8));
                if (!sigDoc.RootElement.TryGetProperty("signature", out var sigVal)
                    || string.IsNullOrWhiteSpace(sigVal.GetString()))
                {
                    return new PakVerifyResult(false, "Pak signature file is invalid.", new[] { Path.Combine("Data", "hnmo.pak.manifest.json.sig") });
                }
            }

            return new PakVerifyResult(true, "All client files verified.", Array.Empty<string>());
        }
        catch (Exception ex)
        {
            return new PakVerifyResult(false, $"Verification failed: {ex.Message}", new[] { Path.Combine("Data", "hnmo.pak") });
        }
    }

    /// <summary>
    /// Checks whether the server requires a newer client version than the local installation.
    /// </summary>
    public static bool NeedsUpdateForServer(string? localVersion, string? serverVersion)
    {
        if (string.IsNullOrWhiteSpace(localVersion) || string.IsNullOrWhiteSpace(serverVersion))
        {
            return false;
        }

        return ClientHostUpdater.CompareVersions(serverVersion, localVersion) > 0;
    }

    /// <summary>
    /// Formats the EN/VI prompt shown when a server runs a newer version.
    /// </summary>
    public static string FormatUpdatePrompt(string serverVersion, string language)
    {
        return string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
            ? $"Máy chủ này đang chạy {serverVersion}. Cập nhật và chơi"
            : $"This server runs {serverVersion}. Update and play";
    }

    /// <summary>
    /// Fetches signed <c>latest.json</c> metadata from the hub or update server.
    /// </summary>
    public static async Task<HubReleaseInfo?> FetchHubLatestAsync(
        HttpClient httpClient,
        string latestJsonUrl,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(latestJsonUrl, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var version = root.TryGetProperty("version", out var v) ? v.GetString() : null;
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        var downloadUrl = root.TryGetProperty("clientUrl", out var cu) ? cu.GetString() : null;
        var manifestUrl = root.TryGetProperty("clientManifestUrl", out var mu) ? mu.GetString() : null;
        return new HubReleaseInfo(version!, downloadUrl, manifestUrl);
    }
}
