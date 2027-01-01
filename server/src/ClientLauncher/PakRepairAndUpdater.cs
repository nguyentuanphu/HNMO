// <copyright file="PakRepairAndUpdater.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Result of verifying local client files and the data packs.
/// </summary>
public sealed record PakVerifyResult(bool IsValid, string Message, IReadOnlyList<string> MissingOrCorruptFiles)
{
    /// <summary>Gets a value indicating whether the named files are missing, and not damaged or in use.</summary>
    public bool AreFilesMissing { get; init; }
}

/// <summary>
/// The signed list of all files of a client.
/// </summary>
/// <param name="Version">The version of the client.</param>
/// <param name="Files">The SHA-256 of each relative path.</param>
internal sealed record ClientIntegrityList(string? Version, IReadOnlyDictionary<string, string> Files);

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
    bool RestartRequired = false,
    string? DiagnosticReason = null);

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
/// Verifies the Ed25519 signature of the data packs (<see cref="ClientPacks"/>) &amp; integrity, detached client integrity manifests,
/// checks signed hub updates, and applies delta updates and repairs.
/// </summary>
public static class PakRepairAndUpdater
{
    /// <summary>Domain prefix signed inside <c>Data\hnmo.pak.manifest.json.sig</c> (matching <c>HnmoPak.cpp</c>).</summary>
    public const string PakSignDomain = "HNMO-PAK-MANIFEST-V1\n";

    /// <summary>Domain prefix signed inside <c>latest.json.sig</c> (matching <c>write-latest-file.py</c>).</summary>
    public const string LatestSignDomain = "HNMO-LATEST-V1\n";

    /// <summary>Default release hub metadata URL.</summary>
    public const string DefaultHubLatestUrl = "https://download.hnmo.au/latest.json";

    private const string EmbeddedPublicKeyResourceSuffix = "integrity-pub.pem";
    private const string ClientIntegrityManifestRelPath = "Data/hnmo.client.integrity.json";
    private const string ClientIntegritySignatureRelPath = "Data/hnmo.client.integrity.json.sig";
    internal const string ClientIntegritySignDomain = "HNMO-CLIENT-INTEGRITY-V1\n";

    private static readonly string[] RequiredClientIntegrityPaths =
    [
        "HNMO.exe",
        "game/HNMO-game.exe",
        .. ClientPacks.Names.Select(name => "Data/" + name),
        "Data/" + ClientPacks.ManifestName,
        "Data/" + ClientPacks.SignatureName,
    ];

    /// <summary>
    /// Gets a value indicating whether the launcher was compiled with <c>HnmoPackagedBuild=true</c>.
    /// </summary>
    public static bool IsPackagedBuild { get; } = ResolvePackagedBuildFlag();

    /// <summary>
    /// Loads the embedded Ed25519 SPKI public key (PEM) compiled into the launcher.
    /// </summary>
    /// <returns>The UTF-8 PEM bytes, or <c>null</c> if the embedded resource is absent.</returns>
    public static byte[]? LoadEmbeddedPublicKeyPem()
    {
        var assembly = typeof(PakRepairAndUpdater).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(EmbeddedPublicKeyResourceSuffix, StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            return null;
        }

        using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            return null;
        }

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Returns <c>true</c> when the client folder already contains signed client integrity/pak signature files.
    /// </summary>
    /// <param name="clientDir">The desktop client root folder.</param>
    /// <returns><c>true</c> if any signature file exists.</returns>
    public static bool HasSignatureArtifacts(string clientDir)
    {
        return File.Exists(Path.Combine(clientDir, "Data", "hnmo.pak.manifest.json.sig"))
            || File.Exists(Path.Combine(clientDir, "Data", "hnmo.client.integrity.json"))
            || File.Exists(Path.Combine(clientDir, "Data", "hnmo.client.integrity.json.sig"));
    }

    /// <summary>
    /// Verifies that required client files, the data packs, and their Ed25519-signed manifest <c>.sig</c> are intact.
    /// </summary>
    public static PakVerifyResult VerifyLocalFiles(string clientDir) =>
        VerifyLocalFiles(clientDir, trustedPublicKeysPem: null, requireSignatures: IsPackagedBuild);

    /// <summary>
    /// Verifies that required client files, the data packs, and their Ed25519-signed manifest <c>.sig</c> are intact
    /// against <paramref name="trustedPublicKeysPem"/> (defaulting to embedded <c>integrity-pub.pem</c>).
    /// </summary>
    public static PakVerifyResult VerifyLocalFiles(string clientDir, IReadOnlyList<byte[]>? trustedPublicKeysPem, string? language = null) =>
        VerifyLocalFiles(clientDir, trustedPublicKeysPem, requireSignatures: IsPackagedBuild, language: language);

    /// <summary>
    /// Verifies local client files, performing full Ed25519 verification against the embedded (or test-override)
    /// public key whenever signatures are present or required.
    /// </summary>
    /// <param name="clientDir">The desktop client root folder.</param>
    /// <param name="publicKeyPemOverride">Optional SPKI PEM public key override (for unit tests).</param>
    /// <param name="requireSignatures">When <c>true</c>, missing pak/client integrity signatures fail verification.</param>
    /// <returns>Verification result.</returns>
    public static PakVerifyResult VerifyLocalFiles(string clientDir, byte[]? publicKeyPemOverride, bool requireSignatures) =>
        VerifyLocalFiles(
            clientDir,
            publicKeyPemOverride is null ? null : [publicKeyPemOverride],
            requireSignatures);

    /// <summary>
    /// Formats a human-readable integrity error listing missing required files and flagging
    /// unsigned test builds when <c>Data/hnmo.pak.manifest.json.sig</c> is absent.
    /// </summary>
    /// <param name="missing">Relative paths of missing required files.</param>
    /// <param name="language">Language code (<c>en</c> or <c>vi</c>).</param>
    /// <returns>Formatted error summary.</returns>
    public static string FormatMissingFilesMessage(IReadOnlyList<string> missing, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(missing);
        var normalized = missing
            .Select(path => path.Replace('\\', '/'))
            .ToArray();
        var listText = string.Join(", ", normalized);
        var hasMissingPakSig = normalized.Any(
            path => string.Equals(path, "Data/hnmo.pak.manifest.json.sig", StringComparison.OrdinalIgnoreCase));
        return hasMissingPakSig
            ? Text(
                language,
                $"Missing {missing.Count} required file(s): {listText} (unsigned test build).",
                $"Thiếu {missing.Count} tệp cần có: {listText} (bản dựng thử nghiệm chưa ký).")
            : Text(
                language,
                $"Missing {missing.Count} required file(s): {listText}.",
                $"Thiếu {missing.Count} tệp cần có: {listText}.");
    }

    /// <summary>
    /// Formats a localized client integrity failure message for display in the launcher UI.
    /// </summary>
    /// <param name="verify">The failed verification result.</param>
    /// <param name="language">Language code (<c>en</c> or <c>vi</c>).</param>
    /// <returns>Localized failure message naming any missing files and noting unsigned test builds.</returns>
    public static string FormatIntegrityFailureForDisplay(PakVerifyResult verify, string language)
    {
        ArgumentNullException.ThrowIfNull(verify);
        var isVi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
        var hasMissingPakSig = verify.MissingOrCorruptFiles.Any(
            path => string.Equals(path.Replace('\\', '/'), "Data/hnmo.pak.manifest.json.sig", StringComparison.OrdinalIgnoreCase))
            && verify.AreFilesMissing;

        if (hasMissingPakSig)
        {
            var normalized = verify.MissingOrCorruptFiles.Select(path => path.Replace('\\', '/'));
            var fileList = string.Join(", ", normalized);
            return isVi
                ? $"Không thể xác minh tính toàn vẹn client: thiếu {fileList} (bản dựng thử nghiệm chưa ký / unsigned test build). Vui lòng chạy Sửa lỗi tệp game hoặc tải lại client chính thức."
                : $"Client integrity verification failed: missing {fileList} (unsigned test build). Run Repair files or re-download the official client.";
        }

        return isVi
            ? $"Không thể xác minh tính toàn vẹn client ({verify.Message}). Vui lòng chạy Sửa lỗi tệp game hoặc tải lại client chính thức."
            : $"Client integrity verification failed ({verify.Message}). Run Repair files or re-download the official client.";
    }

    private static string Text(string? language, string english, string vietnamese) =>
        string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? vietnamese : english;

    /// <summary>The result for a file which is there, but isn't the one of the release.</summary>
    private static PakVerifyResult Damaged(string? language, string english, params string[] files) =>
        new(false, Text(language, english, $"Tệp {string.Join(", ", files).Replace('\\', '/')} bị hỏng hoặc không đúng bản phát hành. Hãy chạy Sửa lỗi tệp game."), files);

    private static PakVerifyResult VerifyLocalFiles(
        string clientDir,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        bool requireSignatures,
        string? language = null)
    {
        var missing = new List<string>();
        var gameExe = GameExeLocator.Resolve(null, clientDir);
        if (gameExe is null || !File.Exists(gameExe))
        {
            missing.Add(GameExeLocator.DefaultFileName);
        }

        var manifestPath = Path.Combine(clientDir, "Data", "hnmo.pak.manifest.json");
        var sigPath = Path.Combine(clientDir, "Data", "hnmo.pak.manifest.json.sig");
        var clientIntegrityPath = Path.Combine(clientDir, "Data", "hnmo.client.integrity.json");
        var clientIntegritySigPath = Path.Combine(clientDir, "Data", "hnmo.client.integrity.json.sig");

        foreach (var name in ClientPacks.Names)
        {
            if (!File.Exists(Path.Combine(clientDir, "Data", name)))
            {
                missing.Add(Path.Combine("Data", name));
            }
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
            return new PakVerifyResult(false, FormatMissingFilesMessage(missing, language), missing) { AreFilesMissing = true };
        }

        // The file which is read at the moment: a failure names this one.
        var reading = Path.Combine("Data", "hnmo.pak.manifest.json");
        try
        {
            var manifestBytes = File.ReadAllBytes(manifestPath);
            reading = Path.Combine("Data", "hnmo.pak.manifest.json.sig");
            var sigBytes = File.ReadAllBytes(sigPath);
            if (!ClientHostUpdater.VerifyDetachedEd25519(manifestBytes, sigBytes, trustedPublicKeysPem, out var sigError, PakSignDomain))
            {
                return Damaged(language, $"Data\\hnmo.pak manifest signature check failed ({sigError}). Please repair files.", Path.Combine("Data", "hnmo.pak.manifest.json.sig"));
            }

            reading = Path.Combine("Data", "hnmo.pak.manifest.json");
            if (ClientPacks.TryParseManifest(manifestBytes) is not { } packs)
            {
                return Damaged(language, "Pak manifest is invalid.", reading);
            }

            // Size, header and index first: that takes no time and names every damaged pack at once.
            var damaged = new List<(string File, string Difference)>();
            foreach (var pack in packs)
            {
                reading = Path.Combine("Data", pack.Name);
                if (ClientPacks.FindQuickMismatch(Path.Combine(clientDir, reading), pack) is { } difference)
                {
                    damaged.Add((reading, difference));
                }
            }

            if (damaged.Count > 0)
            {
                var english = string.Join(", ", damaged.Select(entry => $"{entry.File} {entry.Difference}"));
                return Damaged(language, $"{english}. Please repair files.", damaged.Select(entry => entry.File).ToArray());
            }

            var verifyClientIntegrity = requireSignatures
                || File.Exists(clientIntegrityPath)
                || File.Exists(clientIntegritySigPath);
            if (verifyClientIntegrity)
            {
                var clientIntegrityResult = VerifyDetachedClientIntegrity(
                    clientDir,
                    clientIntegrityPath,
                    clientIntegritySigPath,
                    trustedPublicKeysPem,
                    packs,
                    language,
                    ref reading);
                if (!clientIntegrityResult.IsValid)
                {
                    return clientIntegrityResult;
                }
            }
            else
            {
                // Without the list of all files, the manifest of the packs is what their content is compared with.
                var expected = packs.ToDictionary(pack => "Data/" + pack.Name, pack => pack.Sha256, StringComparer.OrdinalIgnoreCase);
                var changed = FindChangedFiles(Path.GetFullPath(clientDir), expected, ref reading);
                if (changed.Count > 0)
                {
                    return Mismatches(language, changed);
                }
            }

            return new PakVerifyResult(true, Text(language, "All client files verified.", "Mọi tệp game đều đúng."), Array.Empty<string>());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var lang = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
                ? LauncherLanguage.Vietnamese
                : LauncherLanguage.English;
            return new PakVerifyResult(false, $"{LauncherFailureMessages.FormatException(ex, lang)} ({reading.Replace('\\', '/')})", [reading]);
        }
        catch (Exception ex)
        {
            return Damaged(language, $"Verification failed: {ex.Message}", reading);
        }
    }

    /// <summary>
    /// Checks whether the server requires a newer client version than the local installation.
    /// </summary>
    /// <param name="localVersion">The local installed client version.</param>
    /// <param name="serverVersion">The server version.</param>
    /// <returns><c>true</c> if the server version is newer.</returns>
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
    /// <param name="serverVersion">The server version.</param>
    /// <param name="language">The UI language code.</param>
    /// <returns>The localized prompt.</returns>
    public static string FormatUpdatePrompt(string serverVersion, string language)
    {
        return string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
            ? $"Server này đang chạy {serverVersion}. Cập nhật rồi chơi"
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
    /// <param name="httpClient">The HTTP client instance.</param>
    /// <param name="latestJsonUrl">The endpoint URL.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Parsed release info, or <c>null</c> on HTTP failure.</returns>
    public static async Task<HubReleaseInfo?> FetchHubLatestAsync(
        HttpClient httpClient,
        string latestJsonUrl,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        CancellationToken cancellationToken = default)
    {
        var payload = await ClientHostUpdater.FetchRawJsonWithSignatureAsync(httpClient, latestJsonUrl, "Hub latest.json", cancellationToken).ConfigureAwait(false);
        if (payload is null)
        {
            return null;
        }

        var (latestBytes, sigBytes) = payload.Value;
        if (!ClientHostUpdater.VerifyDetachedEd25519(latestBytes, sigBytes, trustedPublicKeysPem, out var sigError, out _, LatestSignDomain))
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

        var downloadUrl = TryGetFirstString(root, "clientUrl", "client_url");
        var manifestUrl = TryGetFirstString(root, "clientManifestUrl", "client_manifest_url");

        if (Uri.TryCreate(latestJsonUrl, UriKind.Absolute, out var latestUri))
        {
            var hubBase = new Uri(latestUri, ".");
            if (string.IsNullOrWhiteSpace(manifestUrl))
            {
                manifestUrl = new Uri(hubBase, $"releases/{Uri.EscapeDataString(version)}/HNMO-client.manifest.json").AbsoluteUri;
            }

            if (string.IsNullOrWhiteSpace(downloadUrl))
            {
                downloadUrl = new Uri(hubBase, $"releases/{Uri.EscapeDataString(version)}/HNMO-client.zip").AbsoluteUri;
            }
        }

        return new HubReleaseInfo(version, downloadUrl, manifestUrl);
    }

    private static string? TryGetFirstString(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                var value = prop.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }

        return null;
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
    public static Task<ClientUpdateExecutionResult> ExecuteUpdateAsync(
        HttpClient httpClient,
        string? websiteUrl,
        string? hubLatestJsonUrl,
        string clientDir,
        string language,
        IProgress<ClientUpdateProgress>? progress = null,
        bool allowRunnerHandoff = false,
        string? relaunchArgs = null,
        IReadOnlyList<byte[]>? trustedPublicKeysPem = null,
        CancellationToken cancellationToken = default) =>
        ExecuteUpdateAsync(
            httpClient,
            websiteUrl,
            hubLatestJsonUrl,
            clientDir,
            language,
            progress,
            allowRunnerHandoff,
            relaunchArgs,
            relaunchServerKey: null,
            relaunchSeason: null,
            trustedPublicKeysPem,
            cancellationToken);

    internal static async Task<ClientUpdateExecutionResult> ExecuteUpdateAsync(
        HttpClient httpClient,
        string? websiteUrl,
        string? hubLatestJsonUrl,
        string clientDir,
        string language,
        IProgress<ClientUpdateProgress>? progress,
        bool allowRunnerHandoff,
        string? relaunchArgs,
        string? relaunchServerKey,
        string? relaunchSeason,
        IReadOnlyList<byte[]>? trustedPublicKeysPem = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var preRecovery = ClientUpdateTransactionStore.RecoverOnStartup(clientDir);
            if (preRecovery.State == ClientUpdateState.RestartPending)
            {
                return new ClientUpdateExecutionResult(
                    ClientUpdateOutcome.Updated,
                    preRecovery.EffectiveVersion,
                    0,
                    LauncherLocalization.Get("RestartingToFinishUpdate", language),
                    RestartRequired: true);
            }

            if (preRecovery.RecoveryRequired)
            {
                return new ClientUpdateExecutionResult(
                    ClientUpdateOutcome.Failed,
                    null,
                    0,
                    preRecovery.Message ?? LauncherLocalization.Get("RecoveryRequiredMsg", language),
                    DiagnosticReason: preRecovery.Message ?? "RecoveryRequired");
            }

            var source = await ResolveSignedUpdateSourceAsync(
                httpClient,
                websiteUrl,
                hubLatestJsonUrl,
                trustedPublicKeysPem,
                cancellationToken).ConfigureAwait(false);

            if (source is null)
            {
                var missingMsg = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
                    ? "Server chưa phát hành gói cập nhật client."
                    : "This server has not published a client update bundle yet.";
                return new ClientUpdateExecutionResult(ClientUpdateOutcome.ManifestUnavailable, null, 0, missingMsg);
            }

            var localInfo = ClientHostUpdater.ReadLocalVersionInfo(clientDir);
            var localVersion = localInfo.Version;

            if (source.ArchiveManifest is { } archive && source.ArchiveUrl is { } archiveUrl)
            {
                if (!localInfo.HasConflict && ClientHostUpdater.CompareVersions(localVersion, archive.Version) >= 0)
                {
                    var upToDateMsg = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
                        ? "Client đã ở phiên bản mới nhất."
                        : "Client is already up to date.";
                    return new ClientUpdateExecutionResult(ClientUpdateOutcome.UpToDate, archive.Version, 0, upToDateMsg);
                }

                var archiveResult = await ClientHostUpdater.ApplyArchiveWithHandoffAsync(
                    httpClient,
                    archiveUrl,
                    clientDir,
                    archive,
                    onlyChangedFiles: true,
                    progress,
                    allowRunnerHandoff,
                    relaunchArgs,
                    relaunchServerKey,
                    relaunchSeason,
                    trustedPublicKeysPem,
                    lockTimeout: null,
                    cancellationToken).ConfigureAwait(false);

                var okMsg = archiveResult.Apply.RestartRequired
                    ? LauncherLocalization.Get("RestartingToFinishUpdate", language)
                    : string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
                        ? $"Đã cập nhật lên {archive.Version} ({archiveResult.FilesApplied} tệp)."
                        : $"Updated to {archive.Version} ({archiveResult.FilesApplied} file(s)).";
                return new ClientUpdateExecutionResult(ClientUpdateOutcome.Updated, archive.Version, archiveResult.FilesApplied, okMsg, archiveResult.Apply.RestartRequired);
            }

            var manifest = source.PerFileManifest!;
            var filesBase = source.FilesBaseUrl!;
            var plan = ClientHostUpdater.PlanUpdate(manifest, clientDir, localVersion: null, allowDowngrade: false, bypassHashCache: true);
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
                source.ContentAddressedFiles,
                relaunchServerKey,
                relaunchSeason,
                lockTimeout: null,
                cancellationToken).ConfigureAwait(false);

            var perFileMsg = apply.RestartRequired
                ? LauncherLocalization.Get("RestartingToFinishUpdate", language)
                : string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
                    ? $"Đã cập nhật lên {manifest.Version} ({plan.FilesToDownload.Count} tệp)."
                    : $"Updated to {manifest.Version} ({plan.FilesToDownload.Count} file(s)).";
            return new ClientUpdateExecutionResult(ClientUpdateOutcome.Updated, manifest.Version, plan.FilesToDownload.Count, perFileMsg, apply.RestartRequired);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new ClientUpdateExecutionResult(ClientUpdateOutcome.Failed, null, 0, LauncherLocalization.Get("UpdateCancelled", language));
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException or CryptographicException or JsonException or TaskCanceledException or TimeoutException)
        {
            var lang = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? LauncherLanguage.Vietnamese : LauncherLanguage.English;
            return new ClientUpdateExecutionResult(ClientUpdateOutcome.Failed, null, 0, LauncherFailureMessages.FormatException(ex, lang), DiagnosticReason: ex.Message);
        }
    }

    internal static async Task<(bool MandatoryRequired, string? TargetVersion)> CheckMandatoryManifestUpdateAsync(
        HttpClient httpClient,
        string? websiteUrl,
        string? hubLatestJsonUrl,
        string clientDir,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(websiteUrl) && string.IsNullOrWhiteSpace(hubLatestJsonUrl))
        {
            return (false, null);
        }

        try
        {
            var source = await ResolveSignedUpdateSourceAsync(
                httpClient,
                websiteUrl,
                hubLatestJsonUrl,
                trustedPublicKeysPem,
                cancellationToken).ConfigureAwait(false);
            if (source is null)
            {
                return (false, null);
            }

            if (source.PerFileManifest is { } manifest)
            {
                var plan = ClientHostUpdater.PlanUpdate(manifest, clientDir, localVersion: null, allowDowngrade: false);
                return (plan.ForceRequired, plan.ForceRequired ? manifest.Version : null);
            }

            if (source.ArchiveManifest is { } archive)
            {
                var localInfo = ClientHostUpdater.ReadLocalVersionInfo(clientDir);
                var needed = localInfo.HasConflict || ClientHostUpdater.CompareVersions(localInfo.Version, archive.Version) < 0;
                return (needed, needed ? archive.Version : null);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Offline or unreachable check falls back to server-advertised version gate.
        }

        return (false, null);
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
        var preRecovery = ClientUpdateTransactionStore.RecoverOnStartup(clientDir);
        if (preRecovery.State == ClientUpdateState.RestartPending)
        {
            var pendingStatus = VerifyLocalFiles(clientDir, trustedPublicKeysPem, language);
            return new PakRepairExecutionResult(
                true,
                true,
                0,
                LauncherLocalization.Get("RestartingToFinishUpdate", language),
                pendingStatus);
        }

        if (preRecovery.RecoveryRequired)
        {
            var initialBlocked = VerifyLocalFiles(clientDir, trustedPublicKeysPem, language);
            return new PakRepairExecutionResult(
                false,
                false,
                0,
                preRecovery.Message ?? LauncherLocalization.Get("RecoveryRequiredMsg", language),
                initialBlocked);
        }

        var initial = VerifyLocalFiles(clientDir, trustedPublicKeysPem, language);
        if (initial.IsValid)
        {
            return new PakRepairExecutionResult(true, false, 0, initial.Message, initial);
        }

        try
        {
            var source = await ResolveSignedUpdateSourceAsync(
                httpClient,
                websiteUrl,
                hubLatestJsonUrl,
                trustedPublicKeysPem,
                cancellationToken).ConfigureAwait(false);

            if (source is null)
            {
                return new PakRepairExecutionResult(
                    false,
                    false,
                    0,
                    $"{initial.Message}{Environment.NewLine}{LauncherLocalization.Get("RepairFailed", language)}",
                    initial);
            }

            if (source.ArchiveManifest is { } archive && source.ArchiveUrl is { } archiveUrl)
            {
                var archiveResult = await ClientHostUpdater.ApplyArchiveWithHandoffAsync(
                    httpClient,
                    archiveUrl,
                    clientDir,
                    archive,
                    onlyChangedFiles: true,
                    progress,
                    allowRunnerHandoff,
                    relaunchArgs: null,
                    relaunchServerKey: null,
                    relaunchSeason: null,
                    trustedPublicKeysPem,
                    lockTimeout: null,
                    cancellationToken).ConfigureAwait(false);

                if (archiveResult.Apply.RestartRequired)
                {
                    return new PakRepairExecutionResult(
                        true,
                        true,
                        archiveResult.FilesApplied,
                        LauncherLocalization.Get("RestartingToFinishUpdate", language),
                        initial);
                }

                var afterArchive = VerifyLocalFiles(clientDir, trustedPublicKeysPem, language);
                return new PakRepairExecutionResult(afterArchive.IsValid, false, archiveResult.FilesApplied, afterArchive.Message, afterArchive);
            }

            var manifest = source.PerFileManifest!;
            var filesBase = source.FilesBaseUrl!;
            var plan = ClientHostUpdater.PlanUpdate(manifest, clientDir, localVersion: null, allowDowngrade: false, bypassHashCache: true);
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
                source.ContentAddressedFiles,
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

            var after = VerifyLocalFiles(clientDir, trustedPublicKeysPem, language);
            return new PakRepairExecutionResult(after.IsValid, false, plan.FilesToDownload.Count, after.Message, after);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new PakRepairExecutionResult(false, false, 0, LauncherLocalization.Get("UpdateCancelled", language), initial);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException or CryptographicException or JsonException or TaskCanceledException or TimeoutException)
        {
            var lang = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? LauncherLanguage.Vietnamese : LauncherLanguage.English;
            return new PakRepairExecutionResult(false, false, 0, $"{initial.Message}{Environment.NewLine}{LauncherFailureMessages.FormatException(ex, lang)}", initial);
        }
    }

    private sealed record ResolvedUpdateSource(
        ClientUpdateManifest? PerFileManifest,
        string? FilesBaseUrl,
        bool ContentAddressedFiles,
        ClientArchiveManifest? ArchiveManifest,
        string? ArchiveUrl)
    {
        public static ResolvedUpdateSource FromPerFile(ClientUpdateManifest manifest, string filesBaseUrl, bool contentAddressed) =>
            new(manifest, filesBaseUrl, contentAddressed, null, null);

        public static ResolvedUpdateSource FromArchive(ClientArchiveManifest manifest, string archiveUrl) =>
            new(null, null, false, manifest, archiveUrl);
    }

    private static async Task<ResolvedUpdateSource?> ResolveSignedUpdateSourceAsync(
        HttpClient httpClient,
        string? websiteUrl,
        string? hubLatestJsonUrl,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(websiteUrl))
        {
            var serverManifestUrl = websiteUrl.TrimEnd('/') + "/api/client-update/manifest.json";
            try
            {
                var (serverManifest, sigNotFound) = await ClientHostUpdater.TryFetchManifestAtUrlAsync(
                    httpClient,
                    serverManifestUrl,
                    trustedPublicKeysPem,
                    cancellationToken).ConfigureAwait(false);

                if (sigNotFound)
                {
                    if (string.IsNullOrWhiteSpace(hubLatestJsonUrl))
                    {
                        throw new InvalidDataException("Client update manifest signature missing (404).");
                    }

                    Trace.TraceWarning($"Client update manifest signature returned 404 at '{websiteUrl}'; falling back to release hub.");
                }
                else if (serverManifest is not null)
                {
                    var trimmedBase = websiteUrl.TrimEnd('/');
                    var filesBase = !string.IsNullOrWhiteSpace(serverManifest.GenerationId)
                        ? $"{trimmedBase}/api/client-update/generations/{Uri.EscapeDataString(serverManifest.GenerationId)}/files/"
                        : $"{trimmedBase}/api/client-update/files/";
                    return ResolvedUpdateSource.FromPerFile(serverManifest, filesBase, contentAddressed: false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                Trace.TraceWarning($"Client update manifest fetch from '{websiteUrl}' failed ({ex.Message}); falling back to release hub.");
            }
        }

        if (!string.IsNullOrWhiteSpace(hubLatestJsonUrl))
        {
            var hubLatest = await FetchHubLatestAsync(httpClient, hubLatestJsonUrl, trustedPublicKeysPem, cancellationToken).ConfigureAwait(false);
            if (hubLatest?.ClientManifestUrl is { Length: > 0 } manifestUrl)
            {
                return await ResolveHubManifestSourceAsync(httpClient, hubLatest, hubLatestJsonUrl, manifestUrl, trustedPublicKeysPem, cancellationToken).ConfigureAwait(false);
            }
        }

        return null;
    }

    private static async Task<ResolvedUpdateSource?> ResolveHubManifestSourceAsync(
        HttpClient httpClient,
        HubReleaseInfo hubLatest,
        string hubLatestJsonUrl,
        string manifestUrl,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        CancellationToken cancellationToken)
    {
        var payload = await ClientHostUpdater.FetchRawJsonWithSignatureAsync(httpClient, manifestUrl, "Client update manifest", cancellationToken).ConfigureAwait(false);
        if (payload is null)
        {
            return null;
        }

        var (manifestBytes, sigBytes) = payload.Value;

        if (ClientHostUpdater.VerifyDetachedEd25519(
            manifestBytes,
            sigBytes,
            trustedPublicKeysPem,
            out var archiveSigError,
            out var archiveKeyId,
            ClientHostUpdater.ClientManifestSignDomain))
        {
            var archive = ClientHostUpdater.ParseAndValidateArchiveManifest(manifestBytes, archiveKeyId, hubLatest.Version);
            var archiveUrl = new Uri(new Uri(manifestUrl), Uri.EscapeDataString(archive.File)).AbsoluteUri;
            return ResolvedUpdateSource.FromArchive(archive, archiveUrl);
        }

        if (ClientHostUpdater.VerifyDetachedEd25519(
            manifestBytes,
            sigBytes,
            trustedPublicKeysPem,
            out var perFileSigError,
            out _))
        {
            var perFile = ClientHostUpdater.ParseAndValidatePerFileManifest(manifestBytes);
            var (filesBase, contentAddressed) = DeriveHubPerFileBaseUrl(manifestUrl, hubLatestJsonUrl);
            return ResolvedUpdateSource.FromPerFile(perFile, filesBase, contentAddressed);
        }

        throw new InvalidDataException($"Client update manifest signature verification failed: {archiveSigError ?? perFileSigError}");
    }

    private static (string FilesBaseUrl, bool ContentAddressedFiles) DeriveHubPerFileBaseUrl(string manifestUrl, string hubLatestJsonUrl)
    {
        if (manifestUrl.EndsWith("/api/client-update/manifest.json", StringComparison.OrdinalIgnoreCase))
        {
            return (manifestUrl[..^"/manifest.json".Length] + "/files/", false);
        }

        var releasesIdx = manifestUrl.IndexOf("/releases/", StringComparison.OrdinalIgnoreCase);
        if (releasesIdx >= 0)
        {
            return (manifestUrl[..(releasesIdx + 1)] + "files/", true);
        }

        if (Uri.TryCreate(hubLatestJsonUrl, UriKind.Absolute, out var latestUri))
        {
            return (new Uri(latestUri, "files/").AbsoluteUri, true);
        }

        return (manifestUrl[..(manifestUrl.LastIndexOf('/') + 1)] + "files/", true);
    }

    private static PakVerifyResult VerifyDetachedClientIntegrity(
        string clientDir,
        string clientIntegrityPath,
        string clientIntegritySigPath,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        IReadOnlyList<ClientPack> packs,
        string? language,
        ref string reading)
    {
        if (!File.Exists(clientIntegrityPath))
        {
            return new PakVerifyResult(
                false,
                Text(language, "Missing Data\\hnmo.client.integrity.json. Please repair files.", $"Thiếu tệp {ClientIntegrityManifestRelPath}. Hãy chạy Sửa lỗi tệp game."),
                [ClientIntegrityManifestRelPath]) { AreFilesMissing = true };
        }

        if (!File.Exists(clientIntegritySigPath))
        {
            return new PakVerifyResult(
                false,
                Text(language, "Missing Data\\hnmo.client.integrity.json.sig. Please repair files.", $"Thiếu tệp {ClientIntegritySignatureRelPath}. Hãy chạy Sửa lỗi tệp game."),
                [ClientIntegritySignatureRelPath]) { AreFilesMissing = true };
        }

        reading = ClientIntegrityManifestRelPath;
        var integrityBytes = File.ReadAllBytes(clientIntegrityPath);
        reading = ClientIntegritySignatureRelPath;
        var sigBytes = File.ReadAllBytes(clientIntegritySigPath);
        if (!ClientHostUpdater.VerifyDetachedEd25519(integrityBytes, sigBytes, trustedPublicKeysPem, out var sigError, ClientIntegritySignDomain))
        {
            return Damaged(language, $"Client integrity manifest signature verification failed ({sigError}).", ClientIntegritySignatureRelPath);
        }

        reading = ClientIntegrityManifestRelPath;
        if (TryReadClientIntegrity(integrityBytes, out var problem) is not { } integrity)
        {
            return Damaged(language, problem, ClientIntegrityManifestRelPath);
        }

        // Two lists of the same packs, each signed: if they differ, they are of two releases.
        var foreign = packs
            .Where(pack => integrity.Files.TryGetValue("Data/" + pack.Name, out var listed) && !string.Equals(listed, pack.Sha256, StringComparison.OrdinalIgnoreCase))
            .Select(pack => "Data/" + pack.Name)
            .ToList();
        if (foreign.Count > 0)
        {
            return Mismatches(language, foreign);
        }

        var fullRoot = Path.GetFullPath(clientDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var mismatches = FindChangedFiles(fullRoot, integrity.Files, ref reading);
        mismatches.AddRange(RequiredClientIntegrityPaths.Where(required => !integrity.Files.ContainsKey(required)));
        return mismatches.Count > 0
            ? Mismatches(language, mismatches)
            : new PakVerifyResult(true, Text(language, "All client files verified.", "Mọi tệp game đều đúng."), Array.Empty<string>());
    }

    private static PakVerifyResult Mismatches(string? language, IReadOnlyList<string> files) =>
        new(
            false,
            Text(
                language,
                $"Client integrity verification failed for {string.Join(", ", files)}. Please repair files.",
                $"Các tệp này bị thiếu, hỏng hoặc không đúng bản phát hành: {string.Join(", ", files)}. Hãy chạy Sửa lỗi tệp game."),
            files);

    /// <summary>Returns the files which are missing or have another hash, in the order of the list.</summary>
    private static List<string> FindChangedFiles(string fullRoot, IReadOnlyDictionary<string, string> expected, ref string reading)
    {
        var paths = expected.Keys.ToDictionary(rel => rel, rel => Path.GetFullPath(Path.Combine(fullRoot, rel.Replace('/', Path.DirectorySeparatorChar))));
        var hashes = ClientPacks.HashFiles(paths.Values.Where(File.Exists));
        var changed = new List<string>();
        foreach (var (rel, sha256) in expected)
        {
            if (!hashes.TryGetValue(paths[rel], out var hash))
            {
                changed.Add(rel);
                continue;
            }

            if (hash.Error is { } error)
            {
                reading = rel;
                ExceptionDispatchInfo.Throw(error);
            }

            if (!string.Equals(hash.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
            {
                changed.Add(rel);
            }
        }

        return changed;
    }

    /// <summary>
    /// Reads the list of all files of a client, whose signature the caller has checked.
    /// </summary>
    /// <param name="integrityBytes">The content of <c>hnmo.client.integrity.json</c>.</param>
    /// <param name="problem">What is wrong with the list, or an empty text.</param>
    /// <returns>The version and the hash of each relative path, or <c>null</c>.</returns>
    internal static ClientIntegrityList? TryReadClientIntegrity(byte[] integrityBytes, out string problem)
    {
        problem = "Client integrity manifest format is invalid.";
        using var doc = JsonDocument.Parse(integrityBytes);
        var root = doc.RootElement;
        if (!root.TryGetProperty("schemaVersion", out var schemaProp)
            || !schemaProp.TryGetInt32(out var schemaVersion)
            || schemaVersion != 1
            || !root.TryGetProperty("artifactType", out var typeProp)
            || !string.Equals(typeProp.GetString(), "hnmo-desktop-client-integrity", StringComparison.Ordinal)
            || !root.TryGetProperty("files", out var filesProp)
            || filesProp.ValueKind != JsonValueKind.Array
            || filesProp.GetArrayLength() == 0)
        {
            return null;
        }

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in filesProp.EnumerateArray())
        {
            if (!entry.TryGetProperty("path", out var pProp)
                || !entry.TryGetProperty("sha256", out var hProp))
            {
                problem = "Malformed entry in client integrity manifest.";
                return null;
            }

            var rel = pProp.GetString();
            var expectedSha = hProp.GetString();
            if (string.IsNullOrWhiteSpace(rel) || string.IsNullOrWhiteSpace(expectedSha) || !IsSafeRelativePath(rel))
            {
                problem = $"Unsafe path in client integrity manifest: {rel}";
                return null;
            }

            if (!files.TryAdd(rel, expectedSha))
            {
                problem = $"Duplicate path in client integrity manifest: {rel}";
                return null;
            }
        }

        problem = string.Empty;
        return new ClientIntegrityList(TryGetFirstString(root, "version"), files);
    }

    private static bool IsSafeRelativePath(string rel)
    {
        if (Path.IsPathRooted(rel) || rel.Contains('\\') || rel.Contains(':') || rel.StartsWith('/'))
        {
            return false;
        }

        foreach (var seg in rel.Split('/'))
        {
            if (string.IsNullOrEmpty(seg) || seg == "." || seg == "..")
            {
                return false;
            }
        }

        return true;
    }

    private static bool ResolvePackagedBuildFlag()
    {
        foreach (var attr in typeof(PakRepairAndUpdater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (string.Equals(attr.Key, "HNMO.PackagedBuild", StringComparison.Ordinal))
            {
                return string.Equals(attr.Value, "true", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(attr.Value, "1", StringComparison.Ordinal);
            }
        }

        return false;
    }
}
