// <copyright file="ClientHostUpdater.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.Integrity;

/// <summary>
/// A file entry in a host's desktop client update manifest (<c>/api/client-update/manifest.json</c>).
/// </summary>
public sealed record ClientManifestFile(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("size")] long Size);

/// <summary>
/// Manifest published for desktop client updates (<c>/api/client-update/manifest.json</c>).
/// </summary>
public sealed record ClientUpdateManifest(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("minVersion")] string? MinVersion,
    [property: JsonPropertyName("forceUpdate")] bool ForceUpdate,
    [property: JsonPropertyName("brandName")] string? BrandName,
    [property: JsonPropertyName("files")] IReadOnlyList<ClientManifestFile> Files);

/// <summary>
/// Signed desktop client archive manifest (<c>HNMO-client.manifest.json</c>) published on release buckets.
/// </summary>
public sealed record ClientArchiveManifest(
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("artifactType")] string ArtifactType,
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("platform")] string Platform,
    [property: JsonPropertyName("arch")] string Arch,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("commit")] string Commit,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("keyId")] string KeyId);

/// <summary>
/// Result of staging and committing a signed desktop client archive (<c>HNMO-client.zip</c>).
/// </summary>
public sealed record ClientArchiveApplyResult(ClientApplyResult Apply, int FilesApplied);

/// <summary>
/// Result of comparing local desktop client files against a manifest.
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
/// A single staged file entry in an out-of-process client update plan.
/// </summary>
public sealed record ClientApplyPlanFile(
    [property: JsonPropertyName("stagedPath")] string StagedPath,
    [property: JsonPropertyName("relativePath")] string RelativePath,
    [property: JsonPropertyName("targetPath")] string TargetPath,
    [property: JsonPropertyName("sha256")] string Sha256);

/// <summary>
/// Serializable swap plan passed to the out-of-process runner when launcher or game binaries are locked.
/// </summary>
public sealed record ClientApplyPlan(
    [property: JsonPropertyName("clientDir")] string ClientDir,
    [property: JsonPropertyName("stagingRoot")] string StagingRoot,
    [property: JsonPropertyName("backupDir")] string BackupDir,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("files")] IReadOnlyList<ClientApplyPlanFile> Files,
    [property: JsonPropertyName("relaunchExe")] string? RelaunchExe,
    [property: JsonPropertyName("relaunchArgs")] string? RelaunchArgs);

/// <summary>
/// Result of applying a client update plan (immediate swap vs out-of-process runner handoff).
/// </summary>
public sealed record ClientApplyResult(
    bool AppliedImmediately,
    bool RestartRequired,
    string? PlanPath,
    int? RunnerPid);

/// <summary>
/// Fetches, Ed25519-verifies, streams by SHA-256, and atomically applies desktop client updates
/// with out-of-process locked-binary swapping and full rollback.
/// </summary>
public static class ClientHostUpdater
{
    /// <summary>Primary version file emitted by desktop packaging (<c>package-client.ps1</c>).</summary>
    public const string VersionFileName = "version.txt";

    /// <summary>Legacy launcher version file name preserved for backwards compatibility.</summary>
    public const string LegacyClientVersionFileName = "client-version.txt";

    /// <summary>Release version file read by the C++ client executable (<c>VersionFiles.h</c>).</summary>
    public const string ReleaseVersionFileName = "release-version.txt";

    /// <summary>Domain prefix signed inside <c>HNMO-client.manifest.json.sig</c> (matching <c>package-signing.py</c>).</summary>
    public const string ClientManifestSignDomain = "HNMO-CLIENT-MANIFEST-V1\n";

    private const string StagingFolderName = ".hnmo-update-staging";
    private const long MaxArchiveExtractedBytes = 4L * 1024 * 1024 * 1024;
    private const long MaxSingleArchiveEntryBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>Optional test hook executed mid-commit after the first file move to exercise rollback.</summary>
    internal static Action<string>? BeforeVersionStampForTests { get; set; }

    /// <summary>Validates that a manifest relative file path stays safely within the client root.</summary>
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

    /// <summary>Compares two semantic or string client version numbers.</summary>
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
    /// Reads the installed client version across <c>version.txt</c>, <c>client-version.txt</c>,
    /// <c>release-version.txt</c>, and <c>game\release-version.txt</c>.
    /// </summary>
    public static string ReadLocalVersion(string clientDir)
    {
        var primary = TryReadVersionFile(Path.Combine(clientDir, VersionFileName));
        var legacy = TryReadVersionFile(Path.Combine(clientDir, LegacyClientVersionFileName));
        if (primary is not null && legacy is not null)
        {
            return CompareVersions(primary, legacy) >= 0 ? primary : legacy;
        }

        if (primary is not null)
        {
            return primary;
        }

        if (legacy is not null)
        {
            return legacy;
        }

        return TryReadVersionFile(Path.Combine(clientDir, ReleaseVersionFileName))
            ?? TryReadVersionFile(Path.Combine(clientDir, "game", ReleaseVersionFileName))
            ?? "0.0.0";
    }

    /// <summary>Writes synchronized version stamp files atomically inside <paramref name="clientDir"/>.</summary>
    public static void WriteLocalVersionFiles(string clientDir, string version)
    {
        var clean = version.Trim();
        WriteAtomicText(Path.Combine(clientDir, VersionFileName), clean);
        WriteAtomicText(Path.Combine(clientDir, ReleaseVersionFileName), clean);

        var gameDir = Path.Combine(clientDir, "game");
        if (Directory.Exists(gameDir))
        {
            WriteAtomicText(Path.Combine(gameDir, ReleaseVersionFileName), clean);
        }

        var legacyPath = Path.Combine(clientDir, LegacyClientVersionFileName);
        if (File.Exists(legacyPath))
        {
            WriteAtomicText(legacyPath, clean);
        }
    }

    /// <summary>Computes the 16-hex-char key id of a PEM-encoded Ed25519 public key.</summary>
    public static string? ComputeKeyId(byte[] publicKeyPem)
    {
        try
        {
            var body = string.Concat(Encoding.ASCII.GetString(publicKeyPem)
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith("-----", StringComparison.Ordinal)));
            return body.Length == 0
                ? null
                : Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(body))).ToLowerInvariant()[..16];
        }
        catch (Exception ex) when (ex is FormatException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>
    /// Verifies a detached Ed25519 signature (JSON <c>{schemaVersion,algorithm,keyId,signature}</c> or raw Base64)
    /// against <paramref name="trustedPublicKeysPem"/> (defaulting to embedded <c>integrity-pub.pem</c>).
    /// </summary>
    public static bool VerifyDetachedEd25519(
        byte[] payloadBytes,
        byte[]? signatureFileBytes,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        out string? error,
        string? domainPrefix = null) =>
        VerifyDetachedEd25519(payloadBytes, signatureFileBytes, trustedPublicKeysPem, out error, out _, domainPrefix);

    /// <summary>
    /// Verifies a detached Ed25519 signature and reports the matching signer <paramref name="signerKeyId"/> when present.
    /// </summary>
    public static bool VerifyDetachedEd25519(
        byte[] payloadBytes,
        byte[]? signatureFileBytes,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        out string? error,
        out string? signerKeyId,
        string? domainPrefix = null)
    {
        signerKeyId = null;
        var keys = ResolveTrustedKeys(trustedPublicKeysPem);
        if (keys.Count == 0)
        {
            error = "No trusted Ed25519 public keys are available.";
            return false;
        }

        if (signatureFileBytes is null || signatureFileBytes.Length == 0)
        {
            error = "Missing Ed25519 signature file.";
            return false;
        }

        string? keyId = null;
        byte[] rawSig;
        var text = Encoding.UTF8.GetString(signatureFileBytes).Trim();
        if (text.Length == 0)
        {
            error = "Empty Ed25519 signature file.";
            return false;
        }

        try
        {
            if (text.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    error = "Invalid signature JSON object.";
                    return false;
                }

                if (root.TryGetProperty("schemaVersion", out var sv) && (!sv.TryGetInt32(out var ver) || ver != 1))
                {
                    error = "Unsupported signature schemaVersion.";
                    return false;
                }

                if (root.TryGetProperty("algorithm", out var alg)
                    && !string.Equals(alg.GetString(), "Ed25519", StringComparison.Ordinal))
                {
                    error = "Unsupported signature algorithm.";
                    return false;
                }

                if (!root.TryGetProperty("signature", out var sigEl) || sigEl.ValueKind != JsonValueKind.String)
                {
                    error = "Missing signature payload.";
                    return false;
                }

                if (root.TryGetProperty("keyId", out var kidEl))
                {
                    if (kidEl.ValueKind != JsonValueKind.String || kidEl.GetString() is not { Length: 16 } kid)
                    {
                        error = "Malformed keyId in signature file.";
                        return false;
                    }

                    keyId = kid;
                }

                rawSig = Convert.FromBase64String(sigEl.GetString()!);
            }
            else
            {
                rawSig = Convert.FromBase64String(text);
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            error = "Signature file is unreadable or malformed.";
            return false;
        }

        if (rawSig.Length != 64)
        {
            error = "Invalid Ed25519 signature length.";
            return false;
        }

        byte[] signedData;
        if (!string.IsNullOrEmpty(domainPrefix))
        {
            var prefixBytes = Encoding.UTF8.GetBytes(domainPrefix);
            signedData = new byte[prefixBytes.Length + payloadBytes.Length];
            Buffer.BlockCopy(prefixBytes, 0, signedData, 0, prefixBytes.Length);
            Buffer.BlockCopy(payloadBytes, 0, signedData, prefixBytes.Length, payloadBytes.Length);
        }
        else
        {
            signedData = payloadBytes;
        }

        if (keyId is not null)
        {
            if (!keys.TryGetValue(keyId, out var pem))
            {
                error = $"Signature uses unknown Ed25519 key id '{keyId}'.";
                return false;
            }

            if (IntegrityVerifier.VerifySignature(signedData, rawSig, pem))
            {
                error = null;
                signerKeyId = keyId;
                return true;
            }

            error = "Ed25519 signature verification failed.";
            return false;
        }

        foreach (var pair in keys)
        {
            if (IntegrityVerifier.VerifySignature(signedData, rawSig, pair.Value))
            {
                error = null;
                signerKeyId = pair.Key;
                return true;
            }
        }

        error = "Ed25519 signature verification failed.";
        return false;
    }

    /// <summary>Plans which files must be downloaded based on version comparison and local SHA-256 hashes.</summary>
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

    /// <summary>
    /// Fetches and Ed25519-verifies <c>/api/client-update/manifest.json</c> + <c>.sig</c> from a server website URL.
    /// </summary>
    public static Task<ClientUpdateManifest?> FetchManifestAsync(HttpClient http, string baseUrl, CancellationToken cancellationToken = default) =>
        FetchManifestAsync(http, baseUrl, trustedPublicKeysPem: null, cancellationToken);

    /// <summary>
    /// Fetches and Ed25519-verifies <c>/api/client-update/manifest.json</c> + <c>.sig</c> using <paramref name="trustedPublicKeysPem"/>.
    /// </summary>
    public static Task<ClientUpdateManifest?> FetchManifestAsync(
        HttpClient http,
        string baseUrl,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        CancellationToken cancellationToken = default)
    {
        var url = baseUrl.TrimEnd('/') + "/api/client-update/manifest.json";
        return FetchManifestAtUrlAsync(http, url, trustedPublicKeysPem, cancellationToken);
    }

    /// <summary>
    /// Fetches and strictly Ed25519-verifies a manifest JSON and its detached <c>.sig</c> file at <paramref name="manifestUrl"/>.
    /// </summary>
    public static async Task<ClientUpdateManifest?> FetchManifestAtUrlAsync(
        HttpClient http,
        string manifestUrl,
        IReadOnlyList<byte[]>? trustedPublicKeysPem = null,
        CancellationToken cancellationToken = default)
    {
        var (manifest, sigNotFound) = await TryFetchManifestAtUrlAsync(http, manifestUrl, trustedPublicKeysPem, cancellationToken).ConfigureAwait(false);
        if (sigNotFound)
        {
            throw new InvalidDataException("Client update manifest signature missing (404).");
        }

        return manifest;
    }

    /// <summary>
    /// Fetches and strictly Ed25519-verifies a hub <c>HNMO-client.manifest.json</c> + <c>.sig</c>
    /// signed with <see cref="ClientManifestSignDomain"/>.
    /// </summary>
    public static async Task<ClientArchiveManifest?> FetchClientArchiveManifestAsync(
        HttpClient http,
        string manifestUrl,
        string? expectedVersion = null,
        IReadOnlyList<byte[]>? trustedPublicKeysPem = null,
        CancellationToken cancellationToken = default)
    {
        var payload = await FetchRawJsonWithSignatureAsync(http, manifestUrl, "Client archive manifest", cancellationToken).ConfigureAwait(false);
        if (payload is null)
        {
            return null;
        }

        var (manifestBytes, sigBytes) = payload.Value;
        if (!VerifyDetachedEd25519(manifestBytes, sigBytes, trustedPublicKeysPem, out var sigError, out var signerKeyId, ClientManifestSignDomain))
        {
            throw new InvalidDataException($"Client archive manifest signature verification failed: {sigError}");
        }

        return ParseAndValidateArchiveManifest(manifestBytes, signerKeyId, expectedVersion);
    }

    internal static async Task<(ClientUpdateManifest? Manifest, bool SignatureNotFound)> TryFetchManifestAtUrlAsync(
        HttpClient http,
        string manifestUrl,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        CancellationToken cancellationToken)
    {
        var payload = await TryFetchRawJsonWithSignatureAsync(http, manifestUrl, "Client update manifest", cancellationToken).ConfigureAwait(false);
        if (payload is null)
        {
            return (null, false);
        }

        if (payload.Value.SignatureNotFound)
        {
            return (null, true);
        }

        if (!VerifyDetachedEd25519(payload.Value.JsonBytes, payload.Value.SigBytes, trustedPublicKeysPem, out var sigError, out _))
        {
            throw new InvalidDataException($"Client update manifest signature verification failed: {sigError}");
        }

        return (ParseAndValidatePerFileManifest(payload.Value.JsonBytes), false);
    }

    internal static async Task<(byte[] JsonBytes, byte[] SigBytes)?> FetchRawJsonWithSignatureAsync(
        HttpClient http,
        string jsonUrl,
        string label,
        CancellationToken cancellationToken)
    {
        var result = await TryFetchRawJsonWithSignatureAsync(http, jsonUrl, label, cancellationToken).ConfigureAwait(false);
        if (result is null)
        {
            return null;
        }

        if (result.Value.SignatureNotFound)
        {
            throw new InvalidDataException($"{label} signature missing (404).");
        }

        return (result.Value.JsonBytes, result.Value.SigBytes);
    }

    internal static async Task<(byte[] JsonBytes, byte[] SigBytes, bool SignatureNotFound)?> TryFetchRawJsonWithSignatureAsync(
        HttpClient http,
        string jsonUrl,
        string label,
        CancellationToken cancellationToken)
    {
        using var res = await http.GetAsync(jsonUrl, cancellationToken).ConfigureAwait(false);
        if (res.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        res.EnsureSuccessStatusCode();
        var jsonBytes = await res.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);

        var sigUrl = jsonUrl + ".sig";
        using var sigRes = await http.GetAsync(sigUrl, cancellationToken).ConfigureAwait(false);
        if (!sigRes.IsSuccessStatusCode)
        {
            if (sigRes.StatusCode == HttpStatusCode.NotFound)
            {
                return (jsonBytes, Array.Empty<byte>(), true);
            }

            if (IsTransientStatus(sigRes.StatusCode))
            {
                sigRes.EnsureSuccessStatusCode();
            }

            throw new InvalidDataException($"{label} signature missing ({(int)sigRes.StatusCode}).");
        }

        var sigBytes = await sigRes.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return (jsonBytes, sigBytes, false);
    }

    internal static ClientUpdateManifest ParseAndValidatePerFileManifest(byte[] manifestBytes)
    {
        var manifest = JsonSerializer.Deserialize<ClientUpdateManifest>(manifestBytes)
            ?? throw new InvalidDataException("Client update manifest JSON is empty or malformed.");

        if (string.IsNullOrWhiteSpace(manifest.Version) || manifest.Files is null)
        {
            throw new InvalidDataException("Client update manifest is missing version or files.");
        }

        foreach (var entry in manifest.Files)
        {
            if (!IsSafeRelativePath(entry.Path))
            {
                throw new InvalidDataException($"Unsafe manifest file path: '{entry.Path}'.");
            }

            if (!IsValidSha256Hex(entry.Sha256))
            {
                throw new InvalidDataException($"Invalid SHA-256 hash for manifest entry '{entry.Path}'.");
            }
        }

        return manifest;
    }

    internal static ClientArchiveManifest ParseAndValidateArchiveManifest(
        byte[] manifestBytes,
        string? signerKeyId,
        string? expectedVersion)
    {
        var archive = JsonSerializer.Deserialize<ClientArchiveManifest>(manifestBytes)
            ?? throw new InvalidDataException("Client archive manifest JSON is empty or malformed.");

        if (archive.SchemaVersion != 1 || !string.Equals(archive.ArtifactType, "hnmo-desktop-client", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Client archive manifest has invalid schemaVersion or artifactType.");
        }

        if (string.IsNullOrWhiteSpace(archive.File)
            || string.IsNullOrWhiteSpace(archive.Platform)
            || string.IsNullOrWhiteSpace(archive.Arch)
            || string.IsNullOrWhiteSpace(archive.Version)
            || string.IsNullOrWhiteSpace(archive.KeyId)
            || !IsValidSha256Hex(archive.Sha256)
            || archive.Size <= 0)
        {
            throw new InvalidDataException("Client archive manifest is missing required fields.");
        }

        if (archive.File.Contains('/') || archive.File.Contains('\\') || !IsSafeRelativePath(archive.File))
        {
            throw new InvalidDataException($"Unsafe client archive file name: '{archive.File}'.");
        }

        if (!string.IsNullOrWhiteSpace(signerKeyId)
            && !string.Equals(archive.KeyId, signerKeyId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Client archive manifest keyId '{archive.KeyId}' does not match signature keyId '{signerKeyId}'.");
        }

        if (!string.IsNullOrWhiteSpace(expectedVersion)
            && !string.Equals(archive.Version.Trim(), expectedVersion.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Client archive manifest version '{archive.Version}' does not match expected '{expectedVersion}'.");
        }

        return archive;
    }

    internal static bool IsTransientStatus(HttpStatusCode statusCode) =>
        (int)statusCode >= 500
        || statusCode == HttpStatusCode.RequestTimeout
        || statusCode == HttpStatusCode.TooManyRequests;

    internal static bool IsValidSha256Hex(string? sha256) =>
        sha256 is { Length: 64 } && sha256.All(Uri.IsHexDigit);

    /// <summary>Downloads, verifies, and applies a planned client update in-process (atomic rollback on failure).</summary>
    public static Task ApplyUpdateAsync(
        HttpClient http,
        string baseUrl,
        string clientDir,
        ClientUpdateManifest manifest,
        ClientUpdatePlan plan,
        CancellationToken cancellationToken = default) =>
        ApplyUpdateAsync(http, baseUrl, clientDir, manifest, plan, progress: null, cancellationToken);

    /// <summary>Downloads, verifies, and applies a planned client update, reporting per-file progress.</summary>
    public static async Task ApplyUpdateAsync(
        HttpClient http,
        string baseUrl,
        string clientDir,
        ClientUpdateManifest manifest,
        ClientUpdatePlan plan,
        IProgress<ClientUpdateProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var filesBase = baseUrl.TrimEnd('/') + "/api/client-update/files/";
        await ApplyUpdateWithHandoffAsync(
            http,
            filesBase,
            clientDir,
            manifest,
            plan,
            progress,
            allowRunnerHandoff: false,
            relaunchArgs: null,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Streams all update files to staging with incremental SHA-256 verification, then atomically commits
    /// with backup/rollback or spawns an out-of-process runner when launcher/game binaries are locked.
    /// </summary>
    public static Task<ClientApplyResult> ApplyUpdateWithHandoffAsync(
        HttpClient http,
        string filesBaseUrl,
        string clientDir,
        ClientUpdateManifest manifest,
        ClientUpdatePlan plan,
        IProgress<ClientUpdateProgress>? progress,
        bool allowRunnerHandoff,
        string? relaunchArgs,
        CancellationToken cancellationToken = default) =>
        ApplyUpdateWithHandoffAsync(
            http,
            filesBaseUrl,
            clientDir,
            manifest,
            plan,
            progress,
            allowRunnerHandoff,
            relaunchArgs,
            contentAddressedFiles: false,
            cancellationToken);

    /// <summary>
    /// Streams update files (by path or content-addressed <c>&lt;sha256&gt;</c> object key) to staging with SHA-256 verification,
    /// then commits atomically or hands off to the out-of-process runner when binaries are locked.
    /// </summary>
    public static async Task<ClientApplyResult> ApplyUpdateWithHandoffAsync(
        HttpClient http,
        string filesBaseUrl,
        string clientDir,
        ClientUpdateManifest manifest,
        ClientUpdatePlan plan,
        IProgress<ClientUpdateProgress>? progress,
        bool allowRunnerHandoff,
        string? relaunchArgs,
        bool contentAddressedFiles,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(plan);

        var rootFull = Path.GetFullPath(clientDir);
        var normalizedBase = filesBaseUrl.EndsWith('/') ? filesBaseUrl : filesBaseUrl + "/";
        var stagingRoot = Path.Combine(rootFull, StagingFolderName, Guid.NewGuid().ToString("N"));
        var stagedFilesDir = Path.Combine(stagingRoot, "files");
        var backupDir = Path.Combine(stagingRoot, "backup");
        Directory.CreateDirectory(stagedFilesDir);

        var stagedEntries = new List<ClientApplyPlanFile>(plan.FilesToDownload.Count);
        var keepStaging = false;

        try
        {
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

                var stagedPath = Path.GetFullPath(Path.Combine(stagedFilesDir, entry.Path.Replace('/', Path.DirectorySeparatorChar)));
                if (!stagedPath.StartsWith(stagedFilesDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Staged path escapes staging directory: '{entry.Path}'.");
                }

                var fileUrl = contentAddressedFiles
                    ? normalizedBase + entry.Sha256.ToLowerInvariant()
                    : normalizedBase + string.Join('/', entry.Path.Split('/').Select(Uri.EscapeDataString));
                await StreamDownloadAndVerifyAsync(http, fileUrl, stagedPath, entry.Sha256, entry.Size, cancellationToken).ConfigureAwait(false);
                stagedEntries.Add(new ClientApplyPlanFile(stagedPath, entry.Path, target, entry.Sha256));

                completed++;
                progress?.Report(new ClientUpdateProgress(completed, total, entry.Path));
            }

            var apply = await CommitOrHandoffStagedEntriesAsync(
                rootFull,
                stagingRoot,
                backupDir,
                manifest.Version,
                stagedEntries,
                allowRunnerHandoff,
                relaunchArgs,
                cancellationToken).ConfigureAwait(false);
            keepStaging = apply.RestartRequired;
            return apply;
        }
        finally
        {
            if (!keepStaging)
            {
                TryDeleteDirectory(stagingRoot);
            }
        }
    }

    /// <summary>
    /// Streams, SHA-256 verifies, safely unpacks, and commits (or hands off to runner) a signed hub <c>HNMO-client.zip</c> archive.
    /// </summary>
    public static async Task<ClientArchiveApplyResult> ApplyArchiveWithHandoffAsync(
        HttpClient http,
        string archiveUrl,
        string clientDir,
        ClientArchiveManifest manifest,
        bool onlyChangedFiles,
        IProgress<ClientUpdateProgress>? progress,
        bool allowRunnerHandoff,
        string? relaunchArgs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(manifest);

        var rootFull = Path.GetFullPath(clientDir);
        var stagingRoot = Path.Combine(rootFull, StagingFolderName, Guid.NewGuid().ToString("N"));
        var stagedFilesDir = Path.Combine(stagingRoot, "files");
        var backupDir = Path.Combine(stagingRoot, "backup");
        var stagedZipPath = Path.Combine(stagingRoot, "HNMO-client.zip");
        Directory.CreateDirectory(stagedFilesDir);

        var keepStaging = false;
        try
        {
            progress?.Report(new ClientUpdateProgress(0, 2, manifest.File));
            await StreamDownloadAndVerifyAsync(http, archiveUrl, stagedZipPath, manifest.Sha256, manifest.Size, cancellationToken).ConfigureAwait(false);
            progress?.Report(new ClientUpdateProgress(1, 2, manifest.File));

            var stagedEntries = ExtractAndStageArchiveEntries(stagedZipPath, rootFull, stagedFilesDir, onlyChangedFiles, cancellationToken);
            TryDeleteFile(stagedZipPath);

            var apply = await CommitOrHandoffStagedEntriesAsync(
                rootFull,
                stagingRoot,
                backupDir,
                manifest.Version,
                stagedEntries,
                allowRunnerHandoff,
                relaunchArgs,
                cancellationToken).ConfigureAwait(false);
            keepStaging = apply.RestartRequired;
            progress?.Report(new ClientUpdateProgress(2, 2, manifest.File));
            return new ClientArchiveApplyResult(apply, stagedEntries.Count);
        }
        finally
        {
            if (!keepStaging)
            {
                TryDeleteDirectory(stagingRoot);
            }
        }
    }

    private static async Task<ClientApplyResult> CommitOrHandoffStagedEntriesAsync(
        string rootFull,
        string stagingRoot,
        string backupDir,
        string version,
        List<ClientApplyPlanFile> stagedEntries,
        bool allowRunnerHandoff,
        string? relaunchArgs,
        CancellationToken cancellationToken)
    {
        if (stagedEntries.Count == 0)
        {
            WriteLocalVersionFiles(rootFull, version);
            return new ClientApplyResult(AppliedImmediately: true, RestartRequired: false, PlanPath: null, RunnerPid: null);
        }

        var hasLockedTarget = stagedEntries.Any(e => IsTargetLockedForReplace(e.TargetPath));
        if (hasLockedTarget)
        {
            if (!allowRunnerHandoff)
            {
                throw new IOException("One or more client files are currently in use and cannot be replaced without closing HNMO.");
            }

            var planPath = Path.Combine(stagingRoot, "client-update-plan.json");
            var exePath = Path.Combine(rootFull, "HNMO.exe");
            var applyPlan = new ClientApplyPlan(
                rootFull,
                stagingRoot,
                backupDir,
                version,
                stagedEntries,
                File.Exists(exePath) ? exePath : Environment.ProcessPath,
                relaunchArgs);
            await File.WriteAllTextAsync(planPath, JsonSerializer.Serialize(applyPlan, new JsonSerializerOptions { WriteIndented = true }), cancellationToken).ConfigureAwait(false);

            var runnerPid = SpawnOutOfProcessRunner(stagingRoot, rootFull, planPath);
            return new ClientApplyResult(AppliedImmediately: false, RestartRequired: true, PlanPath: planPath, RunnerPid: runnerPid);
        }

        CommitStagedFilesAtomically(rootFull, backupDir, version, stagedEntries);
        return new ClientApplyResult(AppliedImmediately: true, RestartRequired: false, PlanPath: null, RunnerPid: null);
    }

    private static List<ClientApplyPlanFile> ExtractAndStageArchiveEntries(
        string stagedZipPath,
        string rootFull,
        string stagedFilesDir,
        bool onlyChangedFiles,
        CancellationToken cancellationToken)
    {
        using var zip = ZipFile.OpenRead(stagedZipPath);
        var fileEntries = new List<(ZipArchiveEntry Entry, string NormalizedPath)>(zip.Entries.Count);
        foreach (var entry in zip.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name) || entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                continue;
            }

            var norm = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (norm.StartsWith("./", StringComparison.Ordinal))
            {
                norm = norm[2..];
            }

            fileEntries.Add((entry, norm));
        }

        if (fileEntries.Count == 0)
        {
            throw new InvalidDataException("Client archive contains no files.");
        }

        // CI packaging zips the HNMO-client folder itself (HNMO-client/HNMO.exe, etc.); strip uniform wrapper prefix.
        var hasRootWrapper = fileEntries.All(x => x.NormalizedPath.StartsWith("HNMO-client/", StringComparison.OrdinalIgnoreCase));
        var stagedEntries = new List<ClientApplyPlanFile>(fileEntries.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;

        foreach (var (entry, rawNorm) in fileEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rel = hasRootWrapper ? rawNorm["HNMO-client/".Length..] : rawNorm;
            if (!IsSafeRelativePath(rel))
            {
                throw new InvalidDataException($"Unsafe entry path in client archive: '{rawNorm}'.");
            }

            if (!seen.Add(rel))
            {
                throw new InvalidDataException($"Duplicate entry path in client archive: '{rel}'.");
            }

            // Skip static version stamp files inside archive; CommitStagedFilesAtomically writes synchronized version stamps after commit.
            if (IsVersionStampRelativePath(rel))
            {
                continue;
            }

            var target = Path.GetFullPath(Path.Combine(rootFull, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Archive path escapes client directory: '{rel}'.");
            }

            var stagedPath = Path.GetFullPath(Path.Combine(stagedFilesDir, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!stagedPath.StartsWith(stagedFilesDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Staged archive path escapes staging directory: '{rel}'.");
            }

            if (entry.Length > MaxSingleArchiveEntryBytes)
            {
                throw new InvalidDataException($"Client archive entry '{rel}' exceeds maximum allowed size.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(stagedPath)!);
            var shaHex = ExtractArchiveEntryWithSha256(entry, stagedPath, rel, ref totalBytes, cancellationToken);
            if (!onlyChangedFiles
                || !File.Exists(target)
                || !string.Equals(ComputeFileSha256(target), shaHex, StringComparison.OrdinalIgnoreCase))
            {
                stagedEntries.Add(new ClientApplyPlanFile(stagedPath, rel, target, shaHex));
            }
            else
            {
                TryDeleteFile(stagedPath);
            }
        }

        return stagedEntries;
    }

    private static string ExtractArchiveEntryWithSha256(
        ZipArchiveEntry entry,
        string stagedPath,
        string relPath,
        ref long totalBytes,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long entryBytes = 0;
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var src = entry.Open();
            using var dst = new FileStream(stagedPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = src.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                entryBytes += read;
                totalBytes += read;
                if (entryBytes > MaxSingleArchiveEntryBytes || totalBytes > MaxArchiveExtractedBytes)
                {
                    throw new InvalidDataException($"Client archive exceeded extracted size limit while extracting '{relPath}'.");
                }

                dst.Write(buffer, 0, read);
                hasher.AppendData(buffer, 0, read);
            }

            return Convert.ToHexString(hasher.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static bool IsVersionStampRelativePath(string rel) =>
        rel.Equals(VersionFileName, StringComparison.OrdinalIgnoreCase)
        || rel.Equals(LegacyClientVersionFileName, StringComparison.OrdinalIgnoreCase)
        || rel.Equals(ReleaseVersionFileName, StringComparison.OrdinalIgnoreCase)
        || rel.Equals($"game/{ReleaseVersionFileName}", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Executes an out-of-process staged swap plan (invoked by <c>HNMO.exe --apply-client-update</c>),
    /// waiting for <paramref name="waitPid"/> to exit, replacing locked files with rollback protection, and relaunching.
    /// </summary>
    public static async Task<int> RunApplyStagedPlanAsync(
        string planFilePath,
        int waitPid,
        bool relaunchAfter = true,
        TimeSpan? maxLockWait = null)
    {
        if (!File.Exists(planFilePath))
        {
            return 1;
        }

        var plan = JsonSerializer.Deserialize<ClientApplyPlan>(await File.ReadAllTextAsync(planFilePath).ConfigureAwait(false));
        if (plan is null || string.IsNullOrWhiteSpace(plan.ClientDir))
        {
            return 1;
        }

        if (waitPid > 0 && waitPid != Environment.ProcessId)
        {
            try
            {
                using var parentProc = Process.GetProcessById(waitPid);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await parentProc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Parent already exited or cannot be awaited.
            }
        }

        // Wait briefly for OS handles (AV/Explorer/child cleanup) to release after process exit.
        var deadline = DateTime.UtcNow + (maxLockWait ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < deadline && plan.Files.Any(f => IsFileHandleLocked(f.TargetPath)))
        {
            await Task.Delay(200).ConfigureAwait(false);
        }

        try
        {
            CommitStagedFilesAtomically(plan.ClientDir, plan.BackupDir, plan.Version, plan.Files);
            WriteLastUpdateStatus(plan.ClientDir, ok: true, plan.Version, error: null);
            TryDeleteDirectory(Path.Combine(plan.StagingRoot, "files"));
            TryDeleteDirectory(plan.BackupDir);
            TryDeleteFile(planFilePath);

            if (relaunchAfter && !string.IsNullOrWhiteSpace(plan.RelaunchExe) && File.Exists(plan.RelaunchExe))
            {
                var psi = new ProcessStartInfo(plan.RelaunchExe)
                {
                    WorkingDirectory = plan.ClientDir,
                    UseShellExecute = false,
                };
                if (!string.IsNullOrWhiteSpace(plan.RelaunchArgs))
                {
                    psi.Arguments = plan.RelaunchArgs;
                }

                Process.Start(psi);
            }

            return 0;
        }
        catch (Exception ex)
        {
            WriteLastUpdateStatus(plan.ClientDir, ok: false, plan.Version, error: ex.Message);
            return 1;
        }
    }

    /// <summary>Removes completed staging folders on startup while preserving any active runner state.</summary>
    public static void CleanupStaleStagingDirectories(string clientDir)
    {
        try
        {
            var stagingRoot = Path.Combine(clientDir, StagingFolderName);
            if (!Directory.Exists(stagingRoot))
            {
                return;
            }

            foreach (var dir in Directory.EnumerateDirectories(stagingRoot))
            {
                if (!File.Exists(Path.Combine(dir, "client-update-plan.json")))
                {
                    TryDeleteDirectory(dir);
                }
            }
        }
        catch (Exception)
        {
            // Non-critical startup cleanup.
        }
    }

    /// <summary>Computes the uppercase hex SHA-256 digest of a file on disk via streaming.</summary>
    public static string ComputeFileSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void CommitStagedFilesAtomically(
        string clientDir,
        string backupDir,
        string newVersion,
        IReadOnlyList<ClientApplyPlanFile> files)
    {
        var moved = new List<(string Target, string? Backup)>(files.Count);
        Directory.CreateDirectory(backupDir);

        try
        {
            foreach (var f in files)
            {
                if (!File.Exists(f.StagedPath))
                {
                    throw new FileNotFoundException($"Staged update file missing: {f.RelativePath}", f.StagedPath);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(f.TargetPath)!);
                string? backupPath = null;
                if (File.Exists(f.TargetPath))
                {
                    backupPath = Path.Combine(backupDir, f.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                    File.Move(f.TargetPath, backupPath, overwrite: true);
                }

                moved.Add((f.TargetPath, backupPath));
                File.Move(f.StagedPath, f.TargetPath, overwrite: true);
            }

            BeforeVersionStampForTests?.Invoke(clientDir);
            WriteLocalVersionFiles(clientDir, newVersion);
        }
        catch
        {
            for (var i = moved.Count - 1; i >= 0; i--)
            {
                var (target, backup) = moved[i];
                try
                {
                    if (backup is not null && File.Exists(backup))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.Move(backup, target, overwrite: true);
                    }
                    else if (File.Exists(target))
                    {
                        File.Delete(target);
                    }
                }
                catch (Exception)
                {
                    // Best-effort restore for every moved entry.
                }
            }

            throw;
        }
    }

    private static async Task StreamDownloadAndVerifyAsync(
        HttpClient http,
        string fileUrl,
        string stagedPath,
        string expectedSha256,
        long expectedSize,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(stagedPath)!);
        var tempPart = stagedPath + ".part";
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            using var res = await http.GetAsync(fileUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            res.EnsureSuccessStatusCode();

            long totalBytes = 0;
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var network = await res.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var fs = new FileStream(tempPart, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                while (true)
                {
                    var read = await network.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    await fs.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    hasher.AppendData(buffer, 0, read);
                    totalBytes += read;
                }
            }

            if (expectedSize > 0 && totalBytes != expectedSize)
            {
                throw new InvalidDataException(
                    string.Format(CultureInfo.InvariantCulture, "Size mismatch for '{0}': expected {1}, got {2}.", Path.GetFileName(stagedPath), expectedSize, totalBytes));
            }

            var actualHash = Convert.ToHexString(hasher.GetHashAndReset());
            if (!string.Equals(actualHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    string.Format(CultureInfo.InvariantCulture, "SHA-256 mismatch for '{0}': expected {1}, got {2}.", Path.GetFileName(stagedPath), expectedSha256, actualHash));
            }

            File.Move(tempPart, stagedPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPart);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static int SpawnOutOfProcessRunner(string stagingRoot, string clientDir, string planPath)
    {
        var runnerDir = Path.Combine(stagingRoot, "runner");
        Directory.CreateDirectory(runnerDir);

        var sourceDir = AppContext.BaseDirectory;
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var ext = Path.GetExtension(file);
            if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".json", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(file, Path.Combine(runnerDir, Path.GetFileName(file)), overwrite: true);
            }
        }

        var runtimesSrc = Path.Combine(sourceDir, "runtimes");
        if (Directory.Exists(runtimesSrc))
        {
            CopyDirectory(runtimesSrc, Path.Combine(runnerDir, "runtimes"));
        }

        var procPath = Environment.ProcessPath ?? "dotnet";
        var isDotnetHost = Path.GetFileNameWithoutExtension(procPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        var runnerExe = Path.Combine(runnerDir, Path.GetFileName(procPath));
        var startInfo = isDotnetHost || !File.Exists(runnerExe)
            ? new ProcessStartInfo(procPath)
            : new ProcessStartInfo(runnerExe);

        if (isDotnetHost || !File.Exists(runnerExe))
        {
            var assemblyDll = Path.Combine(runnerDir, Path.GetFileName(typeof(ClientHostUpdater).Assembly.Location));
            startInfo.ArgumentList.Add(assemblyDll);
        }

        startInfo.ArgumentList.Add("--apply-client-update");
        startInfo.ArgumentList.Add(planPath);
        startInfo.ArgumentList.Add("--wait-pid");
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        startInfo.WorkingDirectory = runnerDir;
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;

        using var proc = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start client update runner process.");
        return proc.Id;
    }

    private static bool IsTargetLockedForReplace(string targetPath)
    {
        if (!File.Exists(targetPath))
        {
            return false;
        }

        var fullTarget = Path.GetFullPath(targetPath);
        if (Environment.ProcessPath is { Length: > 0 } procPath
            && string.Equals(fullTarget, Path.GetFullPath(procPath), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IsFileHandleLocked(fullTarget);
    }

    private static bool IsFileHandleLocked(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static Dictionary<string, byte[]> ResolveTrustedKeys(IReadOnlyList<byte[]>? trustedPublicKeysPem)
    {
        var dict = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (trustedPublicKeysPem is { Count: > 0 })
        {
            foreach (var pem in trustedPublicKeysPem)
            {
                if (ComputeKeyId(pem) is { } id)
                {
                    dict[id] = pem;
                }
            }

            return dict;
        }

        if (IntegrityVerifier.LoadEmbeddedPublicKeyPem() is { } embedded && ComputeKeyId(embedded) is { } embeddedId)
        {
            dict[embeddedId] = embedded;
        }

        return dict;
    }

    private static string? TryReadVersionFile(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var text = File.ReadAllText(path, Encoding.UTF8).Trim().TrimStart('\uFEFF');
            var firstLine = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            return !string.IsNullOrWhiteSpace(firstLine) ? firstLine : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void WriteAtomicText(string targetPath, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        var tmp = targetPath + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmp, targetPath, overwrite: true);
    }

    private static void WriteLastUpdateStatus(string clientDir, bool ok, string version, string? error)
    {
        try
        {
            var statusPath = Path.Combine(clientDir, ".hnmo-update-last.json");
            WriteAtomicText(statusPath, JsonSerializer.Serialize(new { ok, version, error, utc = DateTimeOffset.UtcNow }));
        }
        catch (Exception)
        {
            // Status recording is best-effort.
        }
    }

    private static void CopyDirectory(string sourceDir, string targetDir)
    {
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(targetDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception)
        {
        }
    }
}
