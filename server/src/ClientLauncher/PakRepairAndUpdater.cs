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
/// Primary CTA mode resolved for the Mock-up V2 player launcher.
/// </summary>
public enum PrimaryCtaAction
{
    /// <summary>Server is reachable and client is ready to launch.</summary>
    Play,

    /// <summary>Server requires or offers a newer client version.</summary>
    UpdateAndPlay,

    /// <summary>Server is unreachable; user can retry connection.</summary>
    RetryConnection,

    /// <summary>Update download and verification is currently in progress.</summary>
    Updating,
}

/// <summary>
/// Outcome of executing an update-and-play cycle against a host server.
/// </summary>
public enum ClientUpdateOutcome
{
    /// <summary>Local files already match the server manifest.</summary>
    UpToDate,

    /// <summary>Delta/manifest files were downloaded, verified, and applied.</summary>
    Updated,

    /// <summary>No client update manifest was published by the server.</summary>
    ManifestUnavailable,

    /// <summary>Download or SHA-256 verification failed.</summary>
    Failed,
}

/// <summary>
/// Result of running <see cref="PakRepairAndUpdater.ExecuteUpdateAsync"/>.
/// </summary>
/// <param name="Outcome">Outcome state.</param>
/// <param name="TargetVersion">Manifest version when available.</param>
/// <param name="FilesUpdated">Count of downloaded files.</param>
/// <param name="Message">Localized status message.</param>
public sealed record ClientUpdateExecutionResult(
    ClientUpdateOutcome Outcome,
    string? TargetVersion,
    int FilesUpdated,
    string Message);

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

    /// <summary>
    /// Resolves the unified Mock-up V2 primary CTA mode for the selected server.
    /// </summary>
    /// <param name="server">Selected server entry, or null.</param>
    /// <param name="localVersion">Local client version string.</param>
    /// <param name="isUpdating">Whether an update is currently running.</param>
    /// <returns>The primary CTA action.</returns>
    public static PrimaryCtaAction ResolvePrimaryCta(SavedServerEntry? server, string localVersion, bool isUpdating)
    {
        if (isUpdating)
        {
            return PrimaryCtaAction.Updating;
        }

        if (server is null || string.Equals(server.Status, "offline", StringComparison.OrdinalIgnoreCase))
        {
            return PrimaryCtaAction.RetryConnection;
        }

        return NeedsUpdateForServer(localVersion, server.ServerVersion)
            ? PrimaryCtaAction.UpdateAndPlay
            : PrimaryCtaAction.Play;
    }

    /// <summary>
    /// Fetches the server's client update manifest, downloads and SHA-256 verifies any changed files,
    /// and updates the local version stamp.
    /// </summary>
    /// <param name="httpClient">HTTP client.</param>
    /// <param name="websiteUrl">Server website base URL.</param>
    /// <param name="clientDir">Client installation root directory.</param>
    /// <param name="language">UI language (<c>en</c> or <c>vi</c>).</param>
    /// <param name="progress">Optional progress reporter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Execution result.</returns>
    public static async Task<ClientUpdateExecutionResult> ExecuteUpdateAsync(
        HttpClient httpClient,
        string websiteUrl,
        string clientDir,
        string language,
        IProgress<ClientUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var manifest = await ClientHostUpdater.FetchManifestAsync(httpClient, websiteUrl, cancellationToken).ConfigureAwait(false);
            if (manifest is null)
            {
                var missingMsg = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
                    ? "Máy chủ chưa phát hành gói cập nhật client."
                    : "This server has not published a client update bundle yet.";
                return new ClientUpdateExecutionResult(ClientUpdateOutcome.ManifestUnavailable, null, 0, missingMsg);
            }

            var localVersion = ClientHostUpdater.ReadLocalVersion(clientDir);
            var plan = ClientHostUpdater.PlanUpdate(manifest, clientDir, localVersion);
            if (!plan.UpdateAvailable)
            {
                var upToDateMsg = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
                    ? "Client đã ở phiên bản mới nhất."
                    : "Client is already up to date.";
                return new ClientUpdateExecutionResult(ClientUpdateOutcome.UpToDate, manifest.Version, 0, upToDateMsg);
            }

            await ClientHostUpdater.ApplyUpdateAsync(httpClient, websiteUrl, clientDir, manifest, plan, progress, cancellationToken).ConfigureAwait(false);
            var okMsg = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
                ? $"Đã cập nhật lên {manifest.Version} ({plan.FilesToDownload.Count} tệp)."
                : $"Updated to {manifest.Version} ({plan.FilesToDownload.Count} file(s)).";
            return new ClientUpdateExecutionResult(ClientUpdateOutcome.Updated, manifest.Version, plan.FilesToDownload.Count, okMsg);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or JsonException or TaskCanceledException)
        {
            return new ClientUpdateExecutionResult(ClientUpdateOutcome.Failed, null, 0, ex.Message);
        }
    }
}
