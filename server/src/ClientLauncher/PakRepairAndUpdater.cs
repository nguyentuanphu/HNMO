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

/// <summary>
/// Result of verifying local client files and <c>Data\hnmo.pak</c>.
/// </summary>
public sealed record PakVerifyResult(bool IsValid, string Message, IReadOnlyList<string> MissingOrCorruptFiles);

/// <summary>
/// Release info read from signed <c>latest.json</c> + <c>latest.json.sig</c>.
/// </summary>
public sealed record HubReleaseInfo(string Version, string? ClientUrl, string? ClientManifestUrl);

/// <summary>
/// Primary CTA mode shown on the Mock-up V2 player launcher.
/// </summary>
public enum PrimaryCtaAction
{
    /// <summary>Server is reachable and client files match.</summary>
    Play,

    /// <summary>Server requires a newer client version.</summary>
    UpdateAndPlay,

    /// <summary>Selected server is offline; allow user to re-probe connection.</summary>
    RetryConnection,

    /// <summary>Client update download is currently executing.</summary>
    Updating,
}

/// <summary>
/// Outcome of running an update execution pipeline against a server or hub manifest.
/// </summary>
public enum ClientUpdateOutcome
{
    /// <summary>Local installation already matches the latest manifest.</summary>
    UpToDate,

    /// <summary>Updated files were downloaded, SHA-256 verified, and staged or applied.</summary>
    Updated,

    /// <summary>Neither the server nor the configured hub published a manifest.</summary>
    ManifestUnavailable,

    /// <summary>Manifest signature, file hash, or transport check failed.</summary>
    Failed,
}

/// <summary>
/// Result returned after running <see cref="PakRepairAndUpdater.ExecuteUpdateAsync(HttpClient, string, string, string, IProgress{ClientUpdateProgress}?, CancellationToken)"/>.
/// </summary>
public sealed record ClientUpdateExecutionResult(
    ClientUpdateOutcome Outcome,
    string? TargetVersion,
    int FilesUpdated,
    string Message,
    bool RestartRequired = false);

/// <summary>
/// Result returned after verifying and optionally downloading repairs for local client files.
/// </summary>
public sealed record PakRepairExecutionResult(
    bool IsValid,
    bool RestartRequired,
    int FilesRepaired,
    string Message,
    PakVerifyResult VerifyResult);

/// <summary>
/// Verifies <c>Data\hnmo.pak</c> Ed25519 signature &amp; integrity, checks signed hub updates,
/// and applies delta updates and repairs.
/// </summary>
public static class PakRepairAndUpdater
{
    /// <summary>Domain prefix signed inside <c>Data\hnmo.pak.manifest.json.sig</c> (matching <c>HnmoPak.cpp</c>).</summary>
    public const string PakSignDomain = "HNMO-PAK-MANIFEST-V1\n";

    /// <summary>Domain prefix signed inside <c>latest.json.sig</c> (matching <c>write-latest-file.py</c>).</summary>
    public const string LatestSignDomain = "HNMO-LATEST-V1\n";

    /// <summary>Default release hub metadata URL.</summary>
    public const string DefaultHubLatestUrl = "https://download.hnmo.au/latest.json";

    /// <summary>
    /// Verifies that required client files, <c>Data\hnmo.pak</c>, and its Ed25519-signed manifest <c>.sig</c> are intact.
    /// </summary>
    public static PakVerifyResult VerifyLocalFiles(string clientDir) =>
        VerifyLocalFiles(clientDir, trustedPublicKeysPem: null);

    /// <summary>
    /// Verifies that required client files, <c>Data\hnmo.pak</c>, and its Ed25519-signed manifest <c>.sig</c> are intact
    /// against <paramref name="trustedPublicKeysPem"/> (defaulting to embedded <c>integrity-pub.pem</c>).
    /// </summary>
    public static PakVerifyResult VerifyLocalFiles(string clientDir, IReadOnlyList<byte[]>? trustedPublicKeysPem)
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

        if (!File.Exists(sigPath))
        {
            missing.Add(Path.Combine("Data", "hnmo.pak.manifest.json.sig"));
        }

        if (missing.Count > 0)
        {
            return new PakVerifyResult(false, $"Missing {missing.Count} required file(s).", missing);
        }

        try
        {
            var manifestBytes = File.ReadAllBytes(manifestPath);
            var sigBytes = File.ReadAllBytes(sigPath);
            if (!ClientHostUpdater.VerifyDetachedEd25519(manifestBytes, sigBytes, trustedPublicKeysPem, out var sigError, PakSignDomain))
            {
                return new PakVerifyResult(
                    false,
                    $"Data\\hnmo.pak manifest signature check failed ({sigError}). Please repair files.",
                    new[] { Path.Combine("Data", "hnmo.pak.manifest.json.sig") });
            }

            using var doc = JsonDocument.Parse(manifestBytes);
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

            using var fs = new FileStream(pakPath, FileMode.Open, FileAccess.Read, FileShare.Read);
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

            return new PakVerifyResult(true, "All client files verified.", Array.Empty<string>());
        }
        catch (Exception ex)
        {
            return new PakVerifyResult(false, $"Verification failed: {ex.Message}", new[] { Path.Combine("Data", "hnmo.pak") });
        }
    }

    /// <summary>Checks whether the server requires a newer client version than the local installation.</summary>
    public static bool NeedsUpdateForServer(string? localVersion, string? serverVersion)
    {
        if (string.IsNullOrWhiteSpace(localVersion) || string.IsNullOrWhiteSpace(serverVersion))
        {
            return false;
        }

        return ClientHostUpdater.CompareVersions(serverVersion, localVersion) > 0;
    }

    /// <summary>Formats the EN/VI prompt shown when a server runs a newer version.</summary>
    public static string FormatUpdatePrompt(string serverVersion, string language)
    {
        return string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
            ? $"Máy chủ này đang chạy {serverVersion}. Cập nhật và chơi"
            : $"This server runs {serverVersion}. Update and play";
    }

    /// <summary>
    /// Fetches and strictly Ed25519-verifies signed <c>latest.json</c> + <c>latest.json.sig</c> from the hub.
    /// </summary>
    public static Task<HubReleaseInfo?> FetchHubLatestAsync(
        HttpClient httpClient,
        string latestJsonUrl,
        CancellationToken cancellationToken = default) =>
        FetchHubLatestAsync(httpClient, latestJsonUrl, trustedPublicKeysPem: null, cancellationToken);

    /// <summary>
    /// Fetches and strictly Ed25519-verifies signed <c>latest.json</c> + <c>latest.json.sig</c> against
    /// <paramref name="trustedPublicKeysPem"/>, resolving <c>write-latest-file.py</c> release manifest URLs.
    /// </summary>
    public static async Task<HubReleaseInfo?> FetchHubLatestAsync(
        HttpClient httpClient,
        string latestJsonUrl,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(latestJsonUrl, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var latestBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);

        using var sigResp = await httpClient.GetAsync(latestJsonUrl + ".sig", cancellationToken).ConfigureAwait(false);
        if (!sigResp.IsSuccessStatusCode)
        {
            throw new InvalidDataException($"Hub latest.json signature missing ({(int)sigResp.StatusCode}).");
        }

        var sigBytes = await sigResp.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (!ClientHostUpdater.VerifyDetachedEd25519(latestBytes, sigBytes, trustedPublicKeysPem, out var sigError, LatestSignDomain))
        {
            throw new InvalidDataException($"Hub latest.json signature verification failed: {sigError}");
        }

        using var doc = JsonDocument.Parse(latestBytes);
        var root = doc.RootElement;
        if (root.TryGetProperty("files", out _))
        {
            throw new InvalidDataException("Invalid latest.json format.");
        }

        var version = root.TryGetProperty("version", out var v) ? v.GetString()?.Trim() : null;
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        var downloadUrl = root.TryGetProperty("clientUrl", out var cu) ? cu.GetString() : null;
        var manifestUrl = root.TryGetProperty("clientManifestUrl", out var mu) ? mu.GetString() : null;

        if (Uri.TryCreate(latestJsonUrl, UriKind.Absolute, out var latestUri))
        {
            var hubBase = new Uri(latestUri, ".");
            if (string.IsNullOrWhiteSpace(manifestUrl))
            {
                manifestUrl = new Uri(hubBase, $"releases/{Uri.EscapeDataString(version)}/manifest-windows-x64-client.json").AbsoluteUri;
            }

            if (string.IsNullOrWhiteSpace(downloadUrl))
            {
                downloadUrl = new Uri(hubBase, $"releases/{Uri.EscapeDataString(version)}/HNMO-client.zip").AbsoluteUri;
            }
        }

        return new HubReleaseInfo(version, downloadUrl, manifestUrl);
    }

    /// <summary>Resolves the unified Mock-up V2 primary CTA mode for the selected server.</summary>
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
    /// Fetches the server's Ed25519-signed client update manifest, downloads and SHA-256 verifies changed files,
    /// and updates version stamps.
    /// </summary>
    public static Task<ClientUpdateExecutionResult> ExecuteUpdateAsync(
        HttpClient httpClient,
        string websiteUrl,
        string clientDir,
        string language,
        IProgress<ClientUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        ExecuteUpdateAsync(
            httpClient,
            websiteUrl,
            hubLatestJsonUrl: null,
            clientDir,
            language,
            progress,
            allowRunnerHandoff: false,
            relaunchArgs: null,
            trustedPublicKeysPem: null,
            cancellationToken);

    /// <summary>
    /// Fetches an Ed25519-signed manifest from <paramref name="websiteUrl"/> or fallback <paramref name="hubLatestJsonUrl"/>,
    /// streams SHA-256 verified files to staging, and commits atomically (or via out-of-process runner when locked).
    /// </summary>
    public static async Task<ClientUpdateExecutionResult> ExecuteUpdateAsync(
        HttpClient httpClient,
        string? websiteUrl,
        string? hubLatestJsonUrl,
        string clientDir,
        string language,
        IProgress<ClientUpdateProgress>? progress = null,
        bool allowRunnerHandoff = false,
        string? relaunchArgs = null,
        IReadOnlyList<byte[]>? trustedPublicKeysPem = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var (manifest, filesBase) = await ResolveSignedManifestAndBaseAsync(
                httpClient,
                websiteUrl,
                hubLatestJsonUrl,
                trustedPublicKeysPem,
                cancellationToken).ConfigureAwait(false);

            if (manifest is null || filesBase is null)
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

            var apply = await ClientHostUpdater.ApplyUpdateWithHandoffAsync(
                httpClient,
                filesBase,
                clientDir,
                manifest,
                plan,
                progress,
                allowRunnerHandoff,
                relaunchArgs,
                cancellationToken).ConfigureAwait(false);

            var okMsg = apply.RestartRequired
                ? LauncherLocalization.Get("RestartingToFinishUpdate", language)
                : string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
                    ? $"Đã cập nhật lên {manifest.Version} ({plan.FilesToDownload.Count} tệp)."
                    : $"Updated to {manifest.Version} ({plan.FilesToDownload.Count} file(s)).";
            return new ClientUpdateExecutionResult(ClientUpdateOutcome.Updated, manifest.Version, plan.FilesToDownload.Count, okMsg, apply.RestartRequired);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or JsonException or TaskCanceledException)
        {
            return new ClientUpdateExecutionResult(ClientUpdateOutcome.Failed, null, 0, ex.Message);
        }
    }

    /// <summary>
    /// Verifies local pak &amp; binary integrity, downloads and replaces missing/tampered files from a signed manifest
    /// when corrupted, and re-verifies local files cleanly.
    /// </summary>
    public static async Task<PakRepairExecutionResult> RepairAndVerifyAsync(
        HttpClient httpClient,
        string? websiteUrl,
        string? hubLatestJsonUrl,
        string clientDir,
        string language,
        IProgress<ClientUpdateProgress>? progress = null,
        bool allowRunnerHandoff = false,
        IReadOnlyList<byte[]>? trustedPublicKeysPem = null,
        CancellationToken cancellationToken = default)
    {
        var initial = VerifyLocalFiles(clientDir, trustedPublicKeysPem);
        if (initial.IsValid)
        {
            return new PakRepairExecutionResult(true, false, 0, initial.Message, initial);
        }

        try
        {
            var (manifest, filesBase) = await ResolveSignedManifestAndBaseAsync(
                httpClient,
                websiteUrl,
                hubLatestJsonUrl,
                trustedPublicKeysPem,
                cancellationToken).ConfigureAwait(false);

            if (manifest is null || filesBase is null)
            {
                return new PakRepairExecutionResult(
                    false,
                    false,
                    0,
                    $"{initial.Message}{Environment.NewLine}{LauncherLocalization.Get("RepairFailed", language)}",
                    initial);
            }

            var plan = ClientHostUpdater.PlanUpdate(manifest, clientDir, ClientHostUpdater.ReadLocalVersion(clientDir));
            if (plan.FilesToDownload.Count == 0)
            {
                return new PakRepairExecutionResult(false, false, 0, initial.Message, initial);
            }

            var apply = await ClientHostUpdater.ApplyUpdateWithHandoffAsync(
                httpClient,
                filesBase,
                clientDir,
                manifest,
                plan,
                progress,
                allowRunnerHandoff,
                relaunchArgs: null,
                cancellationToken).ConfigureAwait(false);

            if (apply.RestartRequired)
            {
                return new PakRepairExecutionResult(
                    true,
                    true,
                    plan.FilesToDownload.Count,
                    LauncherLocalization.Get("RestartingToFinishUpdate", language),
                    initial);
            }

            var after = VerifyLocalFiles(clientDir, trustedPublicKeysPem);
            return new PakRepairExecutionResult(after.IsValid, false, plan.FilesToDownload.Count, after.Message, after);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or JsonException or TaskCanceledException)
        {
            return new PakRepairExecutionResult(false, false, 0, $"{initial.Message}{Environment.NewLine}{ex.Message}", initial);
        }
    }

    private static async Task<(ClientUpdateManifest? Manifest, string? FilesBaseUrl)> ResolveSignedManifestAndBaseAsync(
        HttpClient httpClient,
        string? websiteUrl,
        string? hubLatestJsonUrl,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(websiteUrl))
        {
            var serverManifest = await ClientHostUpdater.FetchManifestAsync(httpClient, websiteUrl, trustedPublicKeysPem, cancellationToken).ConfigureAwait(false);
            if (serverManifest is not null)
            {
                return (serverManifest, websiteUrl.TrimEnd('/') + "/api/client-update/files/");
            }
        }

        if (!string.IsNullOrWhiteSpace(hubLatestJsonUrl))
        {
            var hubLatest = await FetchHubLatestAsync(httpClient, hubLatestJsonUrl, trustedPublicKeysPem, cancellationToken).ConfigureAwait(false);
            if (hubLatest?.ClientManifestUrl is { Length: > 0 } manifestUrl)
            {
                var hubManifest = await ClientHostUpdater.FetchManifestAtUrlAsync(httpClient, manifestUrl, trustedPublicKeysPem, cancellationToken).ConfigureAwait(false);
                if (hubManifest is not null)
                {
                    var filesBase = manifestUrl.EndsWith("/api/client-update/manifest.json", StringComparison.OrdinalIgnoreCase)
                        ? manifestUrl[..^"/manifest.json".Length] + "/files/"
                        : manifestUrl[..(manifestUrl.LastIndexOf('/') + 1)] + "files/";
                    return (hubManifest, filesBase);
                }
            }
        }

        return (null, null);
    }
}
