// <copyright file="ClientHostUpdater.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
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
    [property: JsonPropertyName("files")] IReadOnlyList<ClientManifestFile> Files,
    [property: JsonPropertyName("generationId")] string? GenerationId = null);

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
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("expectedSize")] long ExpectedSize = -1);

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
    [property: JsonPropertyName("relaunchArgs")] string? RelaunchArgs,
    [property: JsonPropertyName("previousVersion")] string? PreviousVersion = null,
    [property: JsonPropertyName("relaunchServerKey")] string? RelaunchServerKey = null,
    [property: JsonPropertyName("relaunchSeason")] string? RelaunchSeason = null,
    [property: JsonPropertyName("manifestGenerationId")] string? ManifestGenerationId = null);

/// <summary>
/// Result of applying a client update plan (immediate swap vs out-of-process runner handoff).
/// </summary>
public sealed record ClientApplyResult(
    bool AppliedImmediately,
    bool RestartRequired,
    string? PlanPath,
    int? RunnerPid,
    ClientUpdateState FinalState = ClientUpdateState.Committed);

/// <summary>
/// Fetches, Ed25519-verifies, streams by SHA-256, and atomically applies desktop client updates
/// with out-of-process locked-binary swapping and full rollback.
/// </summary>
public static class ClientHostUpdater
{
    /// <summary>Primary version file emitted by desktop packaging (<c>package-client.ps1</c>).</summary>
    public const string VersionFileName = "version.txt";

    /// <summary>Fallback version file shipped alongside the launcher executable in clean client packages.</summary>
    public const string FallbackVersionFileName = VersionFileName;

    /// <summary>Legacy launcher version file name preserved for backwards compatibility.</summary>
    public const string LegacyClientVersionFileName = "client-version.txt";

    /// <summary>Release version file read by the C++ client executable (<c>VersionFiles.h</c>).</summary>
    public const string ReleaseVersionFileName = "release-version.txt";

    /// <summary>Domain prefix signed inside <c>HNMO-client.manifest.json.sig</c> (matching <c>package-signing.py</c>).</summary>
    public const string ClientManifestSignDomain = "HNMO-CLIENT-MANIFEST-V1\n";

    /// <summary>Subfolder inside <c>.hnmo-update-staging</c> storing resumable partial downloads (<c>.resume</c>).</summary>
    internal const string DownloadResumeCacheFolderName = "dl-cache";

    private const string StagingFolderName = ClientUpdateTransactionStore.StagingFolderName;
    private const string FileHashCacheFileName = "file-hashes.json";
    private const string PartMetaSuffix = ".part.meta.json";
    private const int MaxDownloadAttempts = 3;
    private const long MaxArchiveExtractedBytes = 4L * 1024 * 1024 * 1024;
    private const long MaxSingleArchiveEntryBytes = 2L * 1024 * 1024 * 1024;
    private const int MaxManifestBytes = 4 * 1024 * 1024;
    private const int MaxSignatureBytes = 64 * 1024;
    private const int MaxVersionFileBytes = 256;
    private const int MaxVersionStringLength = 64;
    private const int DefaultMaxManifestFileCount = 20_000;

    private static readonly StringComparer HashCachePathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private static readonly ConcurrentDictionary<string, FileHashCacheEntry> FileHashMemoryCache = new(HashCachePathComparer);

    /// <summary>Gets or sets an optional test hook executed mid-commit after the first file move to exercise rollback.</summary>
    internal static Action<string>? BeforeVersionStampForTests { get; set; }

    /// <summary>Gets or sets an optional test hook invoked whenever a full-file SHA-256 computation runs on disk.</summary>
    internal static Action<string>? OnFileHashedForTests { get; set; }

    internal static int MaxManifestFileCountForTests { get; set; } = DefaultMaxManifestFileCount;

    internal static long MaxTotalManifestBytesForTests { get; set; } = MaxArchiveExtractedBytes;

    internal static TimeSpan ChunkIdleTimeoutForTests { get; set; } = TimeSpan.FromSeconds(30);

    internal static HttpClient CreateDownloadHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    internal static bool IsSafeGenerationId(string? generationId) =>
        generationId is { Length: >= 8 and <= 64 }
        && generationId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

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

    /// <summary>Compares two semantic or string client version numbers cleanly.</summary>
    public static int CompareVersions(string? a, string? b)
    {
        if (TryParseSemVer(a, out var coreA, out var preA) && TryParseSemVer(b, out var coreB, out var preB))
        {
            var coreCmp = coreA.CompareTo(coreB);
            if (coreCmp != 0)
            {
                return coreCmp;
            }

            return ComparePrereleaseIdentifiers(preA, preB);
        }

        if (string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(b))
        {
            return 0;
        }

        return string.Compare(a?.Trim() ?? string.Empty, b?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool TryParseSemVer(string? raw, out Version coreVersion, out string[] prereleaseIdentifiers)
    {
        coreVersion = new Version(0, 0, 0, 0);
        prereleaseIdentifiers = Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim().TrimStart('v', 'V');
        if (trimmed.Length is 0 or > MaxVersionStringLength)
        {
            return false;
        }

        var plusIndex = trimmed.IndexOf('+', StringComparison.Ordinal);
        if (plusIndex >= 0)
        {
            var buildMeta = trimmed[(plusIndex + 1)..];
            if (!AreValidSemVerIdentifiers(buildMeta))
            {
                return false;
            }

            trimmed = trimmed[..plusIndex];
        }

        var dashIndex = trimmed.IndexOf('-', StringComparison.Ordinal);
        if (dashIndex >= 0)
        {
            var prerelease = trimmed[(dashIndex + 1)..];
            if (!AreValidSemVerIdentifiers(prerelease))
            {
                return false;
            }

            prereleaseIdentifiers = prerelease.Split('.');
            trimmed = trimmed[..dashIndex];
        }

        return TryParseStrictVersion(trimmed, out coreVersion);
    }

    private static bool AreValidSemVerIdentifiers(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        foreach (var id in raw.Split('.'))
        {
            if (id.Length == 0 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static int ComparePrereleaseIdentifiers(string[] a, string[] b)
    {
        if (a.Length == 0 && b.Length == 0)
        {
            return 0;
        }

        if (a.Length == 0)
        {
            return 1;
        }

        if (b.Length == 0)
        {
            return -1;
        }

        var shared = Math.Min(a.Length, b.Length);
        for (var i = 0; i < shared; i++)
        {
            var aIsNum = a[i].All(char.IsAsciiDigit);
            var bIsNum = b[i].All(char.IsAsciiDigit);
            if (aIsNum && bIsNum)
            {
                var na = a[i].TrimStart('0');
                var nb = b[i].TrimStart('0');
                if (na.Length != nb.Length)
                {
                    return na.Length.CompareTo(nb.Length);
                }

                var numCmp = string.Compare(na, nb, StringComparison.Ordinal);
                if (numCmp != 0)
                {
                    return numCmp;
                }
            }
            else if (aIsNum != bIsNum)
            {
                return aIsNum ? -1 : 1;
            }
            else
            {
                var strCmp = string.Compare(a[i], b[i], StringComparison.Ordinal);
                if (strCmp != 0)
                {
                    return strCmp;
                }
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    internal static bool TryParseStrictVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim().TrimStart('v', 'V');
        if (trimmed.Length is 0 or > MaxVersionStringLength)
        {
            return false;
        }

        var parts = trimmed.Split('.');
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        foreach (var part in parts)
        {
            if (part.Length is 0 or > 5 || !part.All(char.IsAsciiDigit))
            {
                return false;
            }
        }

        if (!Version.TryParse(trimmed, out var parsed) || parsed is null)
        {
            return false;
        }

        version = new Version(
            parsed.Major,
            parsed.Minor,
            Math.Max(0, parsed.Build),
            Math.Max(0, parsed.Revision));
        return true;
    }

    /// <summary>
    /// Reads the installed client version across <c>version.txt</c>, <c>client-version.txt</c>,
    /// <c>release-version.txt</c>, and <c>game\release-version.txt</c> without auto-picking unverified higher markers.
    /// </summary>
    /// <param name="clientDir">The client installation directory.</param>
    /// <returns>The trimmed version string, or <c>"0.0.0"</c> when missing, empty, or unreadable.</returns>
    public static string ReadLocalVersion(string clientDir) =>
        ReadLocalVersion(clientDir, log: null);

    /// <summary>
    /// Reads the installed client version across <c>version.txt</c>, <c>client-version.txt</c>,
    /// <c>release-version.txt</c>, and <c>game\release-version.txt</c>, logging warnings via
    /// <see cref="Trace"/> and <paramref name="log"/> on unreadable files or version conflicts.
    /// </summary>
    /// <param name="clientDir">The client installation directory.</param>
    /// <param name="log">Optional sink receiving warning messages for unreadable files or version conflicts.</param>
    /// <returns>The trimmed version string, or <c>"0.0.0"</c> when missing, empty, or unreadable.</returns>
    public static string ReadLocalVersion(string clientDir, Action<string>? log)
    {
        var info = ReadLocalVersionInfo(clientDir);
        if (!string.IsNullOrWhiteSpace(info.ConflictDetail))
        {
            Trace.TraceWarning(info.ConflictDetail);
            log?.Invoke(info.ConflictDetail);
        }

        return info.Version;
    }

    /// <summary>
    /// Resolves installed client version metadata including dual-marker conflict and verification requirements.
    /// </summary>
    /// <param name="clientDir">The client installation directory.</param>
    /// <returns>Version resolution metadata including conflict/verification flags.</returns>
    public static ClientVersionResolution ReadLocalVersionInfo(string clientDir)
    {
        if (string.IsNullOrWhiteSpace(clientDir))
        {
            return new ClientVersionResolution("0.0.0", HasConflict: false, NeedsVerification: false, Source: "missing");
        }

        var fullDir = Path.GetFullPath(clientDir);
        var primaryPath = Path.Combine(fullDir, VersionFileName);
        var legacyPath = Path.Combine(fullDir, LegacyClientVersionFileName);

        var primaryRaw = TryReadVersionFile(primaryPath, out var primaryError);
        var legacyRaw = TryReadVersionFile(legacyPath, out var legacyError);
        var primaryValid = TryParseStrictVersion(primaryRaw, out _);
        var legacyValid = TryParseStrictVersion(legacyRaw, out _);

        if (primaryError is not null || (File.Exists(primaryPath) && !primaryValid))
        {
            return new ClientVersionResolution(
                "0.0.0",
                HasConflict: true,
                NeedsVerification: true,
                Source: VersionFileName,
                ConflictDetail: primaryError is not null
                    ? $"Failed to read '{primaryPath}': {primaryError}"
                    : $"Primary version file '{primaryPath}' is empty or malformed.");
        }

        if (primaryValid && File.Exists(legacyPath))
        {
            if (legacyError is not null)
            {
                return new ClientVersionResolution(
                    primaryRaw!,
                    HasConflict: true,
                    NeedsVerification: true,
                    Source: VersionFileName,
                    ConflictDetail: $"Failed to read '{legacyPath}' while comparing with '{primaryPath}': {legacyError}");
            }

            if (legacyValid)
            {
                var cmp = CompareVersions(primaryRaw, legacyRaw);
                if (cmp == 0)
                {
                    return new ClientVersionResolution(primaryRaw!, HasConflict: false, NeedsVerification: false, Source: VersionFileName);
                }

                // Never auto-pick higher arbitrarily: check verified committed transaction/status + artifacts, else conservative lower.
                var lastCommitted = TryReadLastCommittedVersion(fullDir);
                if (lastCommitted is not null && CoreClientArtifactsExist(fullDir))
                {
                    var relRaw = TryReadVersionFile(Path.Combine(fullDir, ReleaseVersionFileName));
                    if (CompareVersions(primaryRaw, lastCommitted) == 0 && CompareVersions(relRaw, lastCommitted) == 0)
                    {
                        return new ClientVersionResolution(
                            primaryRaw!,
                            HasConflict: true,
                            NeedsVerification: true,
                            Source: VersionFileName,
                            ConflictDetail: $"Conflicting version markers ({VersionFileName}={primaryRaw}, {LegacyClientVersionFileName}={legacyRaw}); verified against committed status ({lastCommitted}).");
                    }

                    if (CompareVersions(legacyRaw, lastCommitted) == 0 && CompareVersions(relRaw, lastCommitted) == 0)
                    {
                        return new ClientVersionResolution(
                            legacyRaw!,
                            HasConflict: true,
                            NeedsVerification: true,
                            Source: LegacyClientVersionFileName,
                            ConflictDetail: $"Conflicting version markers ({VersionFileName}={primaryRaw}, {LegacyClientVersionFileName}={legacyRaw}); verified against committed status ({lastCommitted}).");
                    }
                }

                var conservative = cmp < 0 ? primaryRaw! : legacyRaw!;
                return new ClientVersionResolution(
                    conservative,
                    HasConflict: true,
                    NeedsVerification: true,
                    Source: "conflict-conservative",
                    ConflictDetail: $"Conflicting version markers ({VersionFileName}={primaryRaw}, {LegacyClientVersionFileName}={legacyRaw}); refusing unverified higher marker.");
            }
        }

        if (primaryValid)
        {
            return new ClientVersionResolution(primaryRaw!, HasConflict: false, NeedsVerification: false, Source: VersionFileName);
        }

        if (legacyError is not null || (File.Exists(legacyPath) && !legacyValid))
        {
            return new ClientVersionResolution(
                "0.0.0",
                HasConflict: true,
                NeedsVerification: true,
                Source: LegacyClientVersionFileName,
                ConflictDetail: legacyError is not null
                    ? $"Failed to read '{legacyPath}': {legacyError}"
                    : $"Legacy version file '{legacyPath}' is empty or malformed.");
        }

        if (legacyValid)
        {
            return new ClientVersionResolution(legacyRaw!, HasConflict: false, NeedsVerification: false, Source: LegacyClientVersionFileName);
        }

        var releaseRoot = TryReadVersionFile(Path.Combine(fullDir, ReleaseVersionFileName));
        if (TryParseStrictVersion(releaseRoot, out _))
        {
            return new ClientVersionResolution(releaseRoot!, HasConflict: false, NeedsVerification: false, Source: ReleaseVersionFileName);
        }

        var releaseGame = TryReadVersionFile(Path.Combine(fullDir, "game", ReleaseVersionFileName));
        if (TryParseStrictVersion(releaseGame, out _))
        {
            return new ClientVersionResolution(releaseGame!, HasConflict: false, NeedsVerification: false, Source: $"game/{ReleaseVersionFileName}");
        }

        return new ClientVersionResolution("0.0.0", HasConflict: false, NeedsVerification: false, Source: "fallback-zero");
    }

    private static string? TryReadLastCommittedVersion(string clientDir)
    {
        try
        {
            var path = Path.Combine(clientDir, ".hnmo-update-last.json");
            if (!File.Exists(path) || new FileInfo(path).Length > 16 * 1024)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var root = doc.RootElement;
            if (root.TryGetProperty("ok", out var okProp)
                && okProp.ValueKind == JsonValueKind.True
                && root.TryGetProperty("version", out var verProp)
                && verProp.ValueKind == JsonValueKind.String)
            {
                var ver = verProp.GetString()?.Trim();
                if (TryParseStrictVersion(ver, out _))
                {
                    if (root.TryGetProperty("state", out var stProp)
                        && stProp.ValueKind == JsonValueKind.String
                        && !string.Equals(stProp.GetString(), ClientUpdateState.Committed.ToString(), StringComparison.Ordinal))
                    {
                        return null;
                    }

                    return ver;
                }
            }
        }
        catch
        {
        }

        return null;
    }

    private static bool CoreClientArtifactsExist(string clientDir) =>
        File.Exists(Path.Combine(clientDir, "HNMO.exe"))
        || File.Exists(Path.Combine(clientDir, "game", "HNMO-game.exe"));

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
    public static ClientUpdatePlan PlanUpdate(ClientUpdateManifest manifest, string clientDir, string? localVersion = null) =>
        PlanUpdate(manifest, clientDir, localVersion, allowDowngrade: false, bypassHashCache: false);

    /// <summary>
    /// Plans which files must be downloaded based on version comparison and local SHA-256 hashes,
    /// refusing silent downgrades unless <paramref name="allowDowngrade"/> is explicitly enabled.
    /// </summary>
    public static ClientUpdatePlan PlanUpdate(ClientUpdateManifest manifest, string clientDir, string? localVersion, bool allowDowngrade) =>
        PlanUpdate(manifest, clientDir, localVersion, allowDowngrade, bypassHashCache: false);

    /// <summary>
    /// Plans which files must be downloaded based on version comparison and local SHA-256 hashes,
    /// optionally bypassing the <c>(size, LastWriteTimeUtc)</c> hash cache for full repair verification.
    /// </summary>
    public static ClientUpdatePlan PlanUpdate(
        ClientUpdateManifest manifest,
        string clientDir,
        string? localVersion,
        bool allowDowngrade,
        bool bypassHashCache)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var fullDir = Path.GetFullPath(clientDir);
        var versionInfo = localVersion is null
            ? ReadLocalVersionInfo(fullDir)
            : new ClientVersionResolution(localVersion, HasConflict: false, NeedsVerification: false, Source: "caller");
        var effectiveLocal = versionInfo.Version;

        if (!allowDowngrade
            && !versionInfo.HasConflict
            && TryParseStrictVersion(effectiveLocal, out var localParsed)
            && TryParseStrictVersion(manifest.Version, out var manifestParsed)
            && localParsed > manifestParsed)
        {
            return new ClientUpdatePlan(UpdateAvailable: false, ForceRequired: false, FilesToDownload: Array.Empty<ClientManifestFile>());
        }

        if (manifest.Files.Count > MaxManifestFileCountForTests)
        {
            throw new InvalidDataException($"Manifest exceeds maximum allowed file count ({MaxManifestFileCountForTests}).");
        }

        var belowMin = !string.IsNullOrWhiteSpace(manifest.MinVersion) && CompareVersions(effectiveLocal, manifest.MinVersion) < 0;
        var newerAvailable = CompareVersions(effectiveLocal, manifest.Version) < 0;
        var toDownload = new List<ClientManifestFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalSize = 0;
        Dictionary<string, FileHashCacheEntry>? diskCache = null;
        var diskCacheDirty = false;

        foreach (var entry in manifest.Files)
        {
            if (!IsSafeRelativePath(entry.Path))
            {
                throw new InvalidDataException($"Unsafe manifest file path: '{entry.Path}'.");
            }

            var norm = entry.Path.Replace('\\', '/');
            if (!seen.Add(norm))
            {
                throw new InvalidDataException($"Duplicate manifest file path: '{entry.Path}'.");
            }

            if (ClientUpdateTransactionStore.IsProtectedMetadataPath(norm))
            {
                throw new InvalidDataException($"Manifest path cannot target updater metadata: '{entry.Path}'.");
            }

            if (entry.Size < 0 || entry.Size > MaxSingleArchiveEntryBytes)
            {
                throw new InvalidDataException($"Invalid manifest size ({entry.Size}) for '{entry.Path}'.");
            }

            totalSize += entry.Size;
            if (totalSize > MaxTotalManifestBytesForTests)
            {
                throw new InvalidDataException($"Manifest total size exceeds allowed cap ({MaxTotalManifestBytesForTests} bytes).");
            }

            var target = Path.GetFullPath(Path.Combine(fullDir, norm.Replace('/', Path.DirectorySeparatorChar)));
            if (!ClientUpdateTransactionStore.IsPathInsideDirectory(fullDir, target))
            {
                throw new InvalidDataException($"Manifest path escapes client directory: '{entry.Path}'.");
            }

            if (ClientUpdateTransactionStore.ShouldPreserveUserTarget(norm, target))
            {
                continue;
            }

            ClientUpdateTransactionStore.ThrowIfReparsePointInTree(fullDir, target);
            if (!File.Exists(target))
            {
                toDownload.Add(entry);
                continue;
            }

            var targetInfo = new FileInfo(target);
            if (targetInfo.Length != entry.Size)
            {
                toDownload.Add(entry);
                continue;
            }

            var actualSha = ResolveLocalFileSha256(fullDir, target, targetInfo, bypassHashCache, ref diskCache, ref diskCacheDirty);
            if (!string.Equals(actualSha, entry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                toDownload.Add(entry);
            }
        }

        if (diskCacheDirty && diskCache is not null)
        {
            TrySaveDiskHashCache(fullDir, diskCache);
        }

        var updateAvailable = toDownload.Count > 0 || newerAvailable || versionInfo.HasConflict;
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
        var jsonBytes = await ReadBoundedBytesAsync(res.Content, MaxManifestBytes, $"{label} JSON", cancellationToken).ConfigureAwait(false);

        var sigUrl = jsonUrl + ".sig";
        using var sigRes = await http.GetAsync(sigUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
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

        var sigBytes = await ReadBoundedBytesAsync(sigRes.Content, MaxSignatureBytes, $"{label} signature", cancellationToken).ConfigureAwait(false);
        return (jsonBytes, sigBytes, false);
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(HttpContent content, int maxBytes, string label, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is { } len && len > maxBytes)
        {
            throw new InvalidDataException($"{label} exceeds maximum allowed size ({maxBytes} bytes).");
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(16384);
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                if (ms.Length + read > maxBytes)
                {
                    throw new InvalidDataException($"{label} exceeds maximum allowed size ({maxBytes} bytes).");
                }

                await ms.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            return ms.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal static ClientUpdateManifest ParseAndValidatePerFileManifest(byte[] manifestBytes)
    {
        var manifest = JsonSerializer.Deserialize<ClientUpdateManifest>(manifestBytes)
            ?? throw new InvalidDataException("Client update manifest JSON is empty or malformed.");

        if (string.IsNullOrWhiteSpace(manifest.Version) || manifest.Files is null)
        {
            throw new InvalidDataException("Client update manifest is missing version or files.");
        }

        if (manifest.GenerationId is not null && !IsSafeGenerationId(manifest.GenerationId))
        {
            throw new InvalidDataException("Client update manifest contains an unsafe generationId.");
        }

        if (manifest.Files.Count > MaxManifestFileCountForTests)
        {
            throw new InvalidDataException($"Client update manifest exceeds file limit ({MaxManifestFileCountForTests}).");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalSize = 0;

        foreach (var entry in manifest.Files)
        {
            if (!IsSafeRelativePath(entry.Path))
            {
                throw new InvalidDataException($"Unsafe manifest file path: '{entry.Path}'.");
            }

            var norm = entry.Path.Replace('\\', '/');
            if (!seen.Add(norm))
            {
                throw new InvalidDataException($"Duplicate manifest file path: '{entry.Path}'.");
            }

            if (ClientUpdateTransactionStore.IsProtectedMetadataPath(norm))
            {
                throw new InvalidDataException($"Manifest path cannot target updater metadata: '{entry.Path}'.");
            }

            if (entry.Size < 0 || entry.Size > MaxSingleArchiveEntryBytes)
            {
                throw new InvalidDataException($"Invalid manifest size ({entry.Size}) for '{entry.Path}'.");
            }

            totalSize += entry.Size;
            if (totalSize > MaxTotalManifestBytesForTests)
            {
                throw new InvalidDataException($"Client update manifest total size exceeds cap ({MaxTotalManifestBytesForTests} bytes).");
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
    public static async Task<ClientApplyResult> ApplyUpdateAsync(
        HttpClient http,
        string baseUrl,
        string clientDir,
        ClientUpdateManifest manifest,
        ClientUpdatePlan plan,
        IProgress<ClientUpdateProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var filesBase = !string.IsNullOrWhiteSpace(manifest.GenerationId)
            ? $"{baseUrl.TrimEnd('/')}/api/client-update/generations/{Uri.EscapeDataString(manifest.GenerationId)}/files/"
            : $"{baseUrl.TrimEnd('/')}/api/client-update/files/";
        return await ApplyUpdateWithHandoffAsync(
            http,
            filesBase,
            clientDir,
            manifest,
            plan,
            progress,
            allowRunnerHandoff: false,
            relaunchArgs: null,
            contentAddressedFiles: false,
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
    public static Task<ClientApplyResult> ApplyUpdateWithHandoffAsync(
        HttpClient http,
        string filesBaseUrl,
        string clientDir,
        ClientUpdateManifest manifest,
        ClientUpdatePlan plan,
        IProgress<ClientUpdateProgress>? progress,
        bool allowRunnerHandoff,
        string? relaunchArgs,
        bool contentAddressedFiles,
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
            contentAddressedFiles,
            relaunchServerKey: null,
            relaunchSeason: null,
            lockTimeout: null,
            cancellationToken);

    internal static async Task<ClientApplyResult> ApplyUpdateWithHandoffAsync(
        HttpClient http,
        string filesBaseUrl,
        string clientDir,
        ClientUpdateManifest manifest,
        ClientUpdatePlan plan,
        IProgress<ClientUpdateProgress>? progress,
        bool allowRunnerHandoff,
        string? relaunchArgs,
        bool contentAddressedFiles,
        string? relaunchServerKey,
        string? relaunchSeason,
        TimeSpan? lockTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(plan);

        var rootFull = Path.GetFullPath(clientDir);
        if (ClientUpdateTransactionStore.IsRecoveryRequired(rootFull))
        {
            throw new IOException("Previous client update requires recovery before applying a new update.");
        }

        await using var lockHandle = await ClientUpdateTransactionStore.AcquireUpdateLockAsync(rootFull, lockTimeout, cancellationToken).ConfigureAwait(false);

        if (ClientUpdateTransactionStore.IsRecoveryRequired(rootFull))
        {
            throw new IOException("Previous client update requires recovery before applying a new update.");
        }

        var previousVersion = ReadLocalVersion(rootFull);
        var normalizedBase = filesBaseUrl.EndsWith('/') ? filesBaseUrl : filesBaseUrl + "/";
        var txId = Guid.NewGuid().ToString("N");
        var stagingRoot = Path.Combine(rootFull, StagingFolderName, txId);
        var resumeCacheDir = Path.Combine(rootFull, StagingFolderName, DownloadResumeCacheFolderName);
        ClientUpdateTransactionStore.ThrowIfReparsePointInTree(rootFull, stagingRoot);
        ClientUpdateTransactionStore.ThrowIfReparsePointInTree(rootFull, resumeCacheDir);
        var stagedFilesDir = Path.Combine(stagingRoot, "files");
        var backupDir = Path.Combine(stagingRoot, "backup");
        var versionBackupDir = Path.Combine(stagingRoot, "backup-versions");
        Directory.CreateDirectory(stagedFilesDir);
        PruneDownloadResumeCache(rootFull);

        var requiredBytes = plan.FilesToDownload.Sum(f => Math.Max(0L, f.Size)) * 2L + ClientUpdateTransactionStore.MinimumFreeSpaceReserveBytes;
        ClientUpdateTransactionStore.EnsureSufficientDiskSpace(rootFull, requiredBytes);

        var stagedEntries = new List<ClientApplyPlanFile>(plan.FilesToDownload.Count);
        var journal = new ClientUpdateJournal(
            ClientUpdateTransactionStore.JournalSchemaVersion,
            txId,
            rootFull,
            stagingRoot,
            backupDir,
            versionBackupDir,
            previousVersion,
            manifest.Version.Trim(),
            manifest.GenerationId,
            ClientUpdateState.Downloading,
            Array.Empty<ClientUpdateJournalFile>(),
            Array.Empty<ClientVersionBackupEntry>(),
            relaunchServerKey,
            relaunchSeason,
            RunnerPid: null,
            LastError: null,
            DateTimeOffset.UtcNow);
        ClientUpdateTransactionStore.WriteJournalAtomic(rootFull, journal);

        var keepStaging = false;
        try
        {
            ClientUpdateTransactionStore.FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.BeforeDownload, rootFull);

            var total = plan.FilesToDownload.Count;
            var completed = 0;

            foreach (var entry in plan.FilesToDownload)
            {
                if (!IsSafeRelativePath(entry.Path))
                {
                    throw new InvalidDataException($"Unsafe manifest file path: '{entry.Path}'.");
                }

                var norm = entry.Path.Replace('\\', '/');
                if (ClientUpdateTransactionStore.IsProtectedMetadataPath(norm))
                {
                    throw new InvalidDataException($"Manifest path cannot target updater metadata: '{entry.Path}'.");
                }

                if (entry.Size < 0 || entry.Size > MaxSingleArchiveEntryBytes)
                {
                    throw new InvalidDataException($"Invalid manifest size ({entry.Size}) for '{entry.Path}'.");
                }

                var target = Path.GetFullPath(Path.Combine(rootFull, norm.Replace('/', Path.DirectorySeparatorChar)));
                if (!ClientUpdateTransactionStore.IsPathInsideDirectory(rootFull, target))
                {
                    throw new InvalidDataException($"Manifest path escapes client directory: '{entry.Path}'.");
                }

                if (ClientUpdateTransactionStore.ShouldPreserveUserTarget(norm, target))
                {
                    completed++;
                    progress?.Report(new ClientUpdateProgress(completed, total, entry.Path));
                    continue;
                }

                ClientUpdateTransactionStore.ThrowIfReparsePointInTree(rootFull, target);

                var stagedPath = Path.GetFullPath(Path.Combine(stagedFilesDir, norm.Replace('/', Path.DirectorySeparatorChar)));
                if (!ClientUpdateTransactionStore.IsPathInsideDirectory(stagedFilesDir, stagedPath))
                {
                    throw new InvalidDataException($"Staged path escapes staging directory: '{entry.Path}'.");
                }

                var fileUrl = contentAddressedFiles
                    ? normalizedBase + entry.Sha256.ToLowerInvariant()
                    : normalizedBase + string.Join('/', norm.Split('/').Select(Uri.EscapeDataString));
                await StreamDownloadAndVerifyAsync(http, fileUrl, stagedPath, entry.Sha256, entry.Size, cancellationToken, resumeCacheDir).ConfigureAwait(false);
                stagedEntries.Add(new ClientApplyPlanFile(stagedPath, norm, target, entry.Sha256, entry.Size));

                completed++;
                progress?.Report(new ClientUpdateProgress(completed, total, entry.Path));
            }

            ClientUpdateTransactionStore.FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.AfterDownload, rootFull);

            journal = journal with { State = ClientUpdateState.Staged };
            ClientUpdateTransactionStore.WriteJournalAtomic(rootFull, journal);

            VerifyStagedEntries(stagedEntries, stagedFilesDir);
            journal = journal with { State = ClientUpdateState.Verified };
            ClientUpdateTransactionStore.WriteJournalAtomic(rootFull, journal);

            var apply = await CommitOrHandoffStagedEntriesAsync(
                journal,
                stagedEntries,
                allowRunnerHandoff,
                relaunchArgs,
                relaunchServerKey,
                relaunchSeason,
                lockHandle,
                cancellationToken).ConfigureAwait(false);
            InvalidateHashCacheForTargets(rootFull, stagedEntries.Select(e => e.TargetPath));
            keepStaging = apply.RestartRequired || ClientUpdateTransactionStore.IsRecoveryRequired(rootFull);
            return apply;
        }
        catch
        {
            var latest = ClientUpdateTransactionStore.TryReadJournal(rootFull);
            if (latest is { State: ClientUpdateState.Applying or ClientUpdateState.RollingBack or ClientUpdateState.RecoveryRequired or ClientUpdateState.RestartPending })
            {
                keepStaging = true;
            }
            else if (latest is { State: ClientUpdateState.Downloading or ClientUpdateState.Staged or ClientUpdateState.Verified })
            {
                ClientUpdateTransactionStore.DeleteJournalIfExists(rootFull);
            }

            if (!keepStaging)
            {
                KeepFinishedDownloads(rootFull, stagingRoot);
            }

            throw;
        }
        finally
        {
            var latest = ClientUpdateTransactionStore.TryReadJournal(rootFull);
            var activeOrRecovery = latest is { State: ClientUpdateState.Applying or ClientUpdateState.RestartPending or ClientUpdateState.HealthChecking or ClientUpdateState.RollingBack or ClientUpdateState.RecoveryRequired };
            if (!keepStaging && !activeOrRecovery)
            {
                ClientUpdateTransactionStore.DeleteJournalIfExists(rootFull);
                TryDeleteDirectory(stagingRoot);
            }
        }
    }

    /// <summary>
    /// Streams, SHA-256 verifies, safely unpacks, and commits (or hands off to runner) a signed hub <c>HNMO-client.zip</c> archive.
    /// </summary>
    public static Task<ClientArchiveApplyResult> ApplyArchiveWithHandoffAsync(
        HttpClient http,
        string archiveUrl,
        string clientDir,
        ClientArchiveManifest manifest,
        bool onlyChangedFiles,
        IProgress<ClientUpdateProgress>? progress,
        bool allowRunnerHandoff,
        string? relaunchArgs,
        CancellationToken cancellationToken = default) =>
        ApplyArchiveWithHandoffAsync(
            http,
            archiveUrl,
            clientDir,
            manifest,
            onlyChangedFiles,
            progress,
            allowRunnerHandoff,
            relaunchArgs,
            relaunchServerKey: null,
            relaunchSeason: null,
            trustedPublicKeysPem: null,
            lockTimeout: null,
            cancellationToken);

    internal static async Task<ClientArchiveApplyResult> ApplyArchiveWithHandoffAsync(
        HttpClient http,
        string archiveUrl,
        string clientDir,
        ClientArchiveManifest manifest,
        bool onlyChangedFiles,
        IProgress<ClientUpdateProgress>? progress,
        bool allowRunnerHandoff,
        string? relaunchArgs,
        string? relaunchServerKey,
        string? relaunchSeason,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        TimeSpan? lockTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(manifest);

        var rootFull = Path.GetFullPath(clientDir);
        if (ClientUpdateTransactionStore.IsRecoveryRequired(rootFull))
        {
            throw new IOException("Previous client update requires recovery before applying a new update.");
        }

        await using var lockHandle = await ClientUpdateTransactionStore.AcquireUpdateLockAsync(rootFull, lockTimeout, cancellationToken).ConfigureAwait(false);

        if (ClientUpdateTransactionStore.IsRecoveryRequired(rootFull))
        {
            throw new IOException("Previous client update requires recovery before applying a new update.");
        }

        var previousVersion = ReadLocalVersion(rootFull);
        var txId = Guid.NewGuid().ToString("N");
        var stagingRoot = Path.Combine(rootFull, StagingFolderName, txId);
        var resumeCacheDir = Path.Combine(rootFull, StagingFolderName, DownloadResumeCacheFolderName);
        ClientUpdateTransactionStore.ThrowIfReparsePointInTree(rootFull, stagingRoot);
        ClientUpdateTransactionStore.ThrowIfReparsePointInTree(rootFull, resumeCacheDir);
        var stagedFilesDir = Path.Combine(stagingRoot, "files");
        var backupDir = Path.Combine(stagingRoot, "backup");
        var versionBackupDir = Path.Combine(stagingRoot, "backup-versions");
        var stagedZipPath = Path.Combine(stagingRoot, "HNMO-client.zip");
        Directory.CreateDirectory(stagedFilesDir);
        PruneDownloadResumeCache(rootFull);

        // Only the files which changed, if the download site and the archive allow it; otherwise the whole archive.
        var remoteArchive = onlyChangedFiles
            ? await RemoteClientArchive.TryOpenAsync(http, archiveUrl, manifest, trustedPublicKeysPem, cancellationToken).ConfigureAwait(false)
            : null;
        var changedFiles = remoteArchive is null
            ? []
            : PlanUpdate(
                new ClientUpdateManifest(manifest.Version, MinVersion: null, ForceUpdate: false, BrandName: null, remoteArchive.Files),
                rootFull,
                previousVersion,
                allowDowngrade: true,
                bypassHashCache: true).FilesToDownload;
        var requiredBytes = remoteArchive is null
            ? Math.Max(0L, manifest.Size) * 3L
            : changedFiles.Sum(file => file.Size) + Math.Max(
                changedFiles.Select(file => remoteArchive.DownloadSizeOf([file])).DefaultIfEmpty().Max(),
                changedFiles.Sum(file => LengthOrZero(Path.Combine(rootFull, file.Path))));
        ClientUpdateTransactionStore.EnsureSufficientDiskSpace(rootFull, requiredBytes + ClientUpdateTransactionStore.MinimumFreeSpaceReserveBytes);

        var journal = new ClientUpdateJournal(
            ClientUpdateTransactionStore.JournalSchemaVersion,
            txId,
            rootFull,
            stagingRoot,
            backupDir,
            versionBackupDir,
            previousVersion,
            manifest.Version.Trim(),
            ManifestGenerationId: null,
            ClientUpdateState.Downloading,
            Array.Empty<ClientUpdateJournalFile>(),
            Array.Empty<ClientVersionBackupEntry>(),
            relaunchServerKey,
            relaunchSeason,
            RunnerPid: null,
            LastError: null,
            DateTimeOffset.UtcNow);
        ClientUpdateTransactionStore.WriteJournalAtomic(rootFull, journal);

        var keepStaging = false;
        try
        {
            ClientUpdateTransactionStore.FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.BeforeDownload, rootFull);

            List<ClientApplyPlanFile> stagedEntries;
            if (remoteArchive is not null)
            {
                stagedEntries = await StageChangedFilesAsync(remoteArchive, changedFiles, rootFull, stagedFilesDir, resumeCacheDir, progress, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                progress?.Report(new ClientUpdateProgress(0, 2, manifest.File));
                await StreamDownloadAndVerifyAsync(http, archiveUrl, stagedZipPath, manifest.Sha256, manifest.Size, cancellationToken, resumeCacheDir).ConfigureAwait(false);
                progress?.Report(new ClientUpdateProgress(1, 2, manifest.File));
                stagedEntries = ExtractAndStageArchiveEntries(stagedZipPath, rootFull, stagedFilesDir, onlyChangedFiles, cancellationToken);
                TryDeleteFile(stagedZipPath);
            }

            ClientUpdateTransactionStore.FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.AfterDownload, rootFull);

            journal = journal with { State = ClientUpdateState.Staged };
            ClientUpdateTransactionStore.WriteJournalAtomic(rootFull, journal);

            VerifyStagedEntries(stagedEntries, stagedFilesDir);
            journal = journal with { State = ClientUpdateState.Verified };
            ClientUpdateTransactionStore.WriteJournalAtomic(rootFull, journal);

            var apply = await CommitOrHandoffStagedEntriesAsync(
                journal,
                stagedEntries,
                allowRunnerHandoff,
                relaunchArgs,
                relaunchServerKey,
                relaunchSeason,
                lockHandle,
                cancellationToken).ConfigureAwait(false);
            InvalidateHashCacheForTargets(rootFull, stagedEntries.Select(e => e.TargetPath));
            keepStaging = apply.RestartRequired || ClientUpdateTransactionStore.IsRecoveryRequired(rootFull);
            var steps = remoteArchive is null ? 2 : Math.Max(1, changedFiles.Count);
            progress?.Report(new ClientUpdateProgress(steps, steps, manifest.File));
            return new ClientArchiveApplyResult(apply, stagedEntries.Count);
        }
        catch
        {
            var latest = ClientUpdateTransactionStore.TryReadJournal(rootFull);
            if (latest is { State: ClientUpdateState.Applying or ClientUpdateState.RollingBack or ClientUpdateState.RecoveryRequired or ClientUpdateState.RestartPending })
            {
                keepStaging = true;
            }
            else if (latest is { State: ClientUpdateState.Downloading or ClientUpdateState.Staged or ClientUpdateState.Verified })
            {
                ClientUpdateTransactionStore.DeleteJournalIfExists(rootFull);
            }

            if (!keepStaging)
            {
                KeepFinishedDownloads(rootFull, stagingRoot);
            }

            throw;
        }
        finally
        {
            var latest = ClientUpdateTransactionStore.TryReadJournal(rootFull);
            var activeOrRecovery = latest is { State: ClientUpdateState.Applying or ClientUpdateState.RestartPending or ClientUpdateState.HealthChecking or ClientUpdateState.RollingBack or ClientUpdateState.RecoveryRequired };
            if (!keepStaging && !activeOrRecovery)
            {
                ClientUpdateTransactionStore.DeleteJournalIfExists(rootFull);
                TryDeleteDirectory(stagingRoot);
            }
        }
    }

    private static async Task<ClientApplyResult> CommitOrHandoffStagedEntriesAsync(
        ClientUpdateJournal journal,
        List<ClientApplyPlanFile> stagedEntries,
        bool allowRunnerHandoff,
        string? relaunchArgs,
        string? relaunchServerKey,
        string? relaunchSeason,
        IAsyncDisposable lockHandle,
        CancellationToken cancellationToken)
    {
        var rootFull = journal.ClientDir;
        if (stagedEntries.Count == 0)
        {
            CommitStagedFilesWithJournal(journal, stagedEntries, completeHealthCheckImmediately: true);
            return new ClientApplyResult(AppliedImmediately: true, RestartRequired: false, PlanPath: null, RunnerPid: null, FinalState: ClientUpdateState.Committed);
        }

        var hasLockedTarget = stagedEntries.Any(e => IsTargetLockedForReplace(e.TargetPath));
        if (hasLockedTarget)
        {
            if (!allowRunnerHandoff)
            {
                throw new IOException("One or more client files are currently in use and cannot be replaced without closing HNMO.");
            }

            var planPath = Path.Combine(journal.StagingRoot, "client-update-plan.json");
            var exePath = Path.Combine(rootFull, "HNMO.exe");
            var applyPlan = new ClientApplyPlan(
                rootFull,
                journal.StagingRoot,
                journal.BackupDir,
                journal.TargetVersion,
                stagedEntries,
                File.Exists(exePath) ? exePath : Environment.ProcessPath,
                relaunchArgs,
                journal.PreviousVersion,
                relaunchServerKey,
                relaunchSeason,
                journal.ManifestGenerationId);
            await File.WriteAllTextAsync(planPath, JsonSerializer.Serialize(applyPlan, new JsonSerializerOptions { WriteIndented = true }), cancellationToken).ConfigureAwait(false);

            var pendingJournal = journal with { State = ClientUpdateState.RestartPending };
            ClientUpdateTransactionStore.WriteJournalAtomic(rootFull, pendingJournal);

            // Release our exclusive install lock right before runner waits on parent exit.
            await lockHandle.DisposeAsync().ConfigureAwait(false);

            var (runnerPid, runnerProcessName, runnerStartTimeUtcTicks) = SpawnOutOfProcessRunner(journal.StagingRoot, rootFull, planPath);
            try
            {
                ClientUpdateTransactionStore.WriteJournalAtomic(
                    rootFull,
                    pendingJournal with
                    {
                        RunnerPid = runnerPid,
                        RunnerProcessName = runnerProcessName,
                        RunnerStartTimeUtcTicks = runnerStartTimeUtcTicks,
                    });
            }
            catch
            {
                // Non-fatal if runner already grabbed journal ownership.
            }

            return new ClientApplyResult(AppliedImmediately: false, RestartRequired: true, PlanPath: planPath, RunnerPid: runnerPid, FinalState: ClientUpdateState.RestartPending);
        }

        CommitStagedFilesWithJournal(journal, stagedEntries, completeHealthCheckImmediately: true);
        return new ClientApplyResult(AppliedImmediately: true, RestartRequired: false, PlanPath: null, RunnerPid: null, FinalState: ClientUpdateState.Committed);
    }

    /// <summary>Downloads the changed files of a release one by one out of its archive.</summary>
    private static async Task<List<ClientApplyPlanFile>> StageChangedFilesAsync(
        RemoteClientArchive archive,
        IReadOnlyList<ClientManifestFile> changedFiles,
        string rootFull,
        string stagedFilesDir,
        string resumeCacheDir,
        IProgress<ClientUpdateProgress>? progress,
        CancellationToken cancellationToken)
    {
        var stagedEntries = new List<ClientApplyPlanFile>(changedFiles.Count);
        foreach (var file in changedFiles)
        {
            progress?.Report(new ClientUpdateProgress(stagedEntries.Count, changedFiles.Count, file.Path));
            var relative = file.Path.Replace('/', Path.DirectorySeparatorChar);
            var stagedPath = Path.GetFullPath(Path.Combine(stagedFilesDir, relative));
            var tempMeta = stagedPath + PartMetaSuffix;
            if (!TryRestoreFinishedDownload(resumeCacheDir, file, stagedPath))
            {
                await archive.DownloadAsync(file, stagedPath, resumeCacheDir, cancellationToken).ConfigureAwait(false);
            }

            TryWriteDownloadResumeMeta(tempMeta, new DownloadResumeMeta(string.Empty, file.Size, file.Sha256, ETag: null, LastModified: null));
            stagedEntries.Add(new ClientApplyPlanFile(stagedPath, file.Path, Path.GetFullPath(Path.Combine(rootFull, relative)), file.Sha256, file.Size));
        }

        return stagedEntries;
    }

    private static bool TryRestoreFinishedDownload(string resumeCacheDir, ClientManifestFile file, string stagedPath)
    {
        var cacheDataPath = Path.Combine(resumeCacheDir, file.Sha256.ToLowerInvariant() + ".resume");
        var tempPart = stagedPath + ".part";
        var tempMeta = stagedPath + PartMetaSuffix;
        Directory.CreateDirectory(Path.GetDirectoryName(stagedPath)!);
        RestoreCachedResumeFile(cacheDataPath, Path.Combine(resumeCacheDir, file.Sha256.ToLowerInvariant() + ".meta.json"), tempPart, tempMeta, string.Empty, file.Size, file.Sha256);
        return TryPromoteCompletedPart(tempPart, stagedPath, file.Sha256, file.Size);
    }

    private static long LengthOrZero(string path) => File.Exists(path) ? new FileInfo(path).Length : 0L;

    /// <summary>
    /// Moves what an update had downloaded before it stopped into the resume cache, so that the next attempt fetches only
    /// the rest. The hash is checked again before a file is used.
    /// </summary>
    /// <param name="clientDir">Client installation directory.</param>
    /// <param name="stagingRoot">The folder of the update which stopped.</param>
    internal static void KeepFinishedDownloads(string clientDir, string stagingRoot)
    {
        try
        {
            var container = ClientUpdateTransactionStore.StagingContainerDir(clientDir);
            var root = Path.GetFullPath(stagingRoot);
            var filesDir = Path.Combine(root, "files");
            var cacheDir = Path.Combine(container, DownloadResumeCacheFolderName);
            if (!ClientUpdateTransactionStore.IsPathInsideDirectory(container, root) || !Directory.Exists(root))
            {
                return;
            }

            ClientUpdateTransactionStore.ThrowIfReparsePointInTree(clientDir, root);
            ClientUpdateTransactionStore.ThrowIfReparsePointInTree(clientDir, cacheDir);
            var metas = Directory.EnumerateFiles(root, "*" + PartMetaSuffix, SearchOption.TopDirectoryOnly)
                .Concat(Directory.Exists(filesDir) ? Directory.EnumerateFiles(filesDir, "*" + PartMetaSuffix, SearchOption.AllDirectories) : [])
                .ToList();
            foreach (var metaPath in metas)
            {
                ClientUpdateTransactionStore.ThrowIfReparsePointInTree(clientDir, metaPath);
                var finished = metaPath[..^PartMetaSuffix.Length];
                var data = File.Exists(finished) ? finished : finished + ".part";
                if (!File.Exists(data)
                    || JsonSerializer.Deserialize<DownloadResumeMeta>(File.ReadAllText(metaPath, Encoding.UTF8)) is not { } meta
                    || !IsValidSha256Hex(meta.ExpectedSha256)
                    || new FileInfo(data).Length is var length && (length == 0 || length > meta.ExpectedSize))
                {
                    continue;
                }

                Directory.CreateDirectory(cacheDir);
                var cached = Path.Combine(cacheDir, meta.ExpectedSha256.ToLowerInvariant());
                File.Move(data, cached + ".resume", overwrite: true);
                File.Move(metaPath, cached + ".meta.json", overwrite: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Trace.TraceWarning($"Finished downloads could not be kept: {exception.Message}");
        }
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

            if (ClientUpdateTransactionStore.IsProtectedMetadataPath(rel))
            {
                throw new InvalidDataException($"Archive path cannot target updater metadata: '{rel}'.");
            }

            var target = Path.GetFullPath(Path.Combine(rootFull, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!ClientUpdateTransactionStore.IsPathInsideDirectory(rootFull, target))
            {
                throw new InvalidDataException($"Archive path escapes client directory: '{rel}'.");
            }

            if (ClientUpdateTransactionStore.ShouldPreserveUserTarget(rel, target))
            {
                continue;
            }

            ClientUpdateTransactionStore.ThrowIfReparsePointInTree(rootFull, target);

            var stagedPath = Path.GetFullPath(Path.Combine(stagedFilesDir, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!ClientUpdateTransactionStore.IsPathInsideDirectory(stagedFilesDir, stagedPath))
            {
                throw new InvalidDataException($"Staged archive path escapes staging directory: '{rel}'.");
            }

            if (entry.Length > MaxSingleArchiveEntryBytes)
            {
                throw new InvalidDataException($"Client archive entry '{rel}' exceeds maximum allowed size.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(stagedPath)!);
            var (shaHex, extractedBytes) = ExtractArchiveEntryWithSha256(entry, stagedPath, rel, ref totalBytes, cancellationToken);
            if (!onlyChangedFiles
                || !File.Exists(target)
                || !string.Equals(ComputeFileSha256(target), shaHex, StringComparison.OrdinalIgnoreCase))
            {
                stagedEntries.Add(new ClientApplyPlanFile(stagedPath, rel, target, shaHex, extractedBytes));
            }
            else
            {
                TryDeleteFile(stagedPath);
            }
        }

        return stagedEntries;
    }

    private static (string ShaHex, long EntryBytes) ExtractArchiveEntryWithSha256(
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

            return (Convert.ToHexString(hasher.GetHashAndReset()), entryBytes);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal static bool IsVersionStampRelativePath(string rel) =>
        rel.Equals(VersionFileName, StringComparison.OrdinalIgnoreCase)
        || rel.Equals(LegacyClientVersionFileName, StringComparison.OrdinalIgnoreCase)
        || rel.Equals(ReleaseVersionFileName, StringComparison.OrdinalIgnoreCase)
        || rel.Equals($"game/{ReleaseVersionFileName}", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Executes an out-of-process staged swap plan (invoked by <c>HNMO.exe --apply-client-update</c>),
    /// waiting for <paramref name="waitPid"/> to exit, re-verifying staged hashes, replacing locked files
    /// with durable journal &amp; rollback protection, and relaunching.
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

        ClientApplyPlan? plan;
        try
        {
            plan = JsonSerializer.Deserialize<ClientApplyPlan>(await File.ReadAllTextAsync(planFilePath).ConfigureAwait(false));
        }
        catch (Exception)
        {
            return 1;
        }

        if (plan is null || string.IsNullOrWhiteSpace(plan.ClientDir) || string.IsNullOrWhiteSpace(plan.StagingRoot))
        {
            return 1;
        }

        var fullClientDir = Path.GetFullPath(plan.ClientDir);
        var stagingContainer = Path.GetFullPath(ClientUpdateTransactionStore.StagingContainerDir(fullClientDir));
        var fullPlanPath = Path.GetFullPath(planFilePath);
        if (!ClientUpdateTransactionStore.IsPathInsideDirectory(stagingContainer, fullPlanPath))
        {
            return 1;
        }

        ClientUpdateTransactionStore.ThrowIfReparsePointInTree(fullClientDir, fullPlanPath);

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

        await using var lockHandle = await ClientUpdateTransactionStore.AcquireUpdateLockAsync(
            fullClientDir,
            TimeSpan.FromSeconds(15),
            CancellationToken.None).ConfigureAwait(false);

        // Wait briefly for OS handles (AV/Explorer/child cleanup) to release after process exit.
        var deadline = DateTime.UtcNow + (maxLockWait ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < deadline && plan.Files.Any(f => IsFileHandleLocked(f.TargetPath)))
        {
            await Task.Delay(200).ConfigureAwait(false);
        }

        var stagedFilesDir = Path.Combine(Path.GetFullPath(plan.StagingRoot), "files");
        var versionBackupDir = Path.Combine(Path.GetFullPath(plan.StagingRoot), "backup-versions");
        var previousVersion = !string.IsNullOrWhiteSpace(plan.PreviousVersion)
            ? plan.PreviousVersion!
            : ReadLocalVersion(fullClientDir);

        var (selfProcessName, selfStartTimeUtcTicks) = CaptureCurrentProcessIdentity();
        var existingJournal = ClientUpdateTransactionStore.TryReadJournal(fullClientDir);
        var journal = (existingJournal ?? new ClientUpdateJournal(
            ClientUpdateTransactionStore.JournalSchemaVersion,
            Path.GetFileName(Path.GetFullPath(plan.StagingRoot)),
            fullClientDir,
            Path.GetFullPath(plan.StagingRoot),
            Path.GetFullPath(plan.BackupDir),
            versionBackupDir,
            previousVersion,
            plan.Version.Trim(),
            plan.ManifestGenerationId,
            ClientUpdateState.Verified,
            Array.Empty<ClientUpdateJournalFile>(),
            Array.Empty<ClientVersionBackupEntry>(),
            plan.RelaunchServerKey,
            plan.RelaunchSeason,
            Environment.ProcessId,
            LastError: null,
            DateTimeOffset.UtcNow,
            selfProcessName,
            selfStartTimeUtcTicks)) with
        {
            RunnerPid = Environment.ProcessId,
            RunnerProcessName = selfProcessName,
            RunnerStartTimeUtcTicks = selfStartTimeUtcTicks,
        };

        try
        {
            VerifyStagedEntries(plan.Files, stagedFilesDir);
            var leaveForRelaunchHealthCheck = relaunchAfter && !string.IsNullOrWhiteSpace(plan.RelaunchExe) && File.Exists(plan.RelaunchExe);
            CommitStagedFilesWithJournal(journal, plan.Files, completeHealthCheckImmediately: !leaveForRelaunchHealthCheck);
            InvalidateHashCacheForTargets(fullClientDir, plan.Files.Select(f => f.TargetPath));
            TryDeleteFile(fullPlanPath);

            if (leaveForRelaunchHealthCheck)
            {
                // Leave journal in RestartPending + backup intact until relaunched process passes startup HealthChecking.
                TryDeleteDirectory(stagedFilesDir);
                var psi = new ProcessStartInfo(plan.RelaunchExe!)
                {
                    WorkingDirectory = fullClientDir,
                    UseShellExecute = false,
                };
                if (!string.IsNullOrWhiteSpace(plan.RelaunchArgs))
                {
                    var extra = new List<string> { plan.RelaunchArgs! };
                    if (!string.IsNullOrWhiteSpace(plan.RelaunchServerKey))
                    {
                        extra.Add($"--relaunch-server \"{plan.RelaunchServerKey!.Replace("\"", "\\\"", StringComparison.Ordinal)}\"");
                    }

                    if (!string.IsNullOrWhiteSpace(plan.RelaunchSeason))
                    {
                        extra.Add($"--relaunch-season \"{plan.RelaunchSeason!.Replace("\"", "\\\"", StringComparison.Ordinal)}\"");
                    }

                    psi.Arguments = string.Join(' ', extra);
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(plan.RelaunchServerKey))
                    {
                        psi.ArgumentList.Add("--relaunch-server");
                        psi.ArgumentList.Add(plan.RelaunchServerKey);
                    }

                    if (!string.IsNullOrWhiteSpace(plan.RelaunchSeason))
                    {
                        psi.ArgumentList.Add("--relaunch-season");
                        psi.ArgumentList.Add(plan.RelaunchSeason);
                    }
                }

                await lockHandle.DisposeAsync().ConfigureAwait(false);
                Process.Start(psi);
                return 0;
            }

            ClientUpdateTransactionStore.DeleteJournalIfExists(fullClientDir);
            ClientUpdateTransactionStore.CleanupCompletedJobFolders(fullClientDir, preserveJobRoot: null);
            return 0;
        }
        catch (Exception ex)
        {
            var recovery = ClientUpdateTransactionStore.IsRecoveryRequired(fullClientDir);
            ClientUpdateTransactionStore.WriteLastUpdateStatus(
                fullClientDir,
                ok: false,
                previousVersion,
                ex.Message,
                recovery ? ClientUpdateState.RecoveryRequired : ClientUpdateState.Failed);
            if (!recovery)
            {
                ClientUpdateTransactionStore.DeleteJournalIfExists(fullClientDir);
                ClientUpdateTransactionStore.CleanupCompletedJobFolders(fullClientDir, preserveJobRoot: null);
            }

            return recovery ? 2 : 1;
        }
    }

    /// <summary>Recovers or cleans up staging directories safely on startup (never destroying recovery evidence).</summary>
    public static void CleanupStaleStagingDirectories(string clientDir)
    {
        ClientUpdateTransactionStore.RecoverOnStartup(clientDir);
    }

    /// <summary>Computes the uppercase hex SHA-256 digest of a file on disk via streaming.</summary>
    public static string ComputeFileSha256(string filePath)
    {
        OnFileHashedForTests?.Invoke(Path.GetFullPath(filePath));
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Invalidates in-memory and disk file hash cache entries for modified targets.</summary>
    /// <param name="clientDir">Installation root directory.</param>
    /// <param name="targetPaths">Committed or rolled-back target file paths.</param>
    internal static void InvalidateHashCacheForTargets(string clientDir, IEnumerable<string> targetPaths)
    {
        var changed = false;
        Dictionary<string, FileHashCacheEntry>? diskCache = null;
        foreach (var target in targetPaths)
        {
            var fullTarget = Path.GetFullPath(target);
            FileHashMemoryCache.TryRemove(fullTarget, out _);
            diskCache ??= TryLoadDiskHashCache(clientDir);
            if (diskCache.Remove(fullTarget))
            {
                changed = true;
            }
        }

        if (changed && diskCache is not null)
        {
            TrySaveDiskHashCache(clientDir, diskCache);
        }
    }

    /// <summary>
    /// Prunes expired, orphaned, excess, or completed <c>.resume</c>/<c>.meta.json</c>/<c>.tmp</c> files inside
    /// <c>.hnmo-update-staging/dl-cache</c>.
    /// </summary>
    /// <param name="clientDir">Client installation directory.</param>
    /// <param name="maxAge">Maximum age before idle partial resume entries expire (defaults to 7 days).</param>
    /// <param name="maxEntries">Maximum number of newest partial resume entries to retain (defaults to 8).</param>
    /// <param name="clearAll">When <see langword="true"/>, removes all resume cache files (e.g., on completed update commit).</param>
    internal static void PruneDownloadResumeCache(string clientDir, TimeSpan? maxAge = null, int maxEntries = 8, bool clearAll = false)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(clientDir))
            {
                return;
            }

            var fullClientDir = Path.GetFullPath(clientDir);
            var stagingDir = Path.Combine(fullClientDir, StagingFolderName);
            var cacheDir = Path.Combine(stagingDir, DownloadResumeCacheFolderName);
            if (!ClientUpdateTransactionStore.IsPathInsideDirectory(fullClientDir, cacheDir))
            {
                return;
            }

            ClientUpdateTransactionStore.ThrowIfReparsePointInTree(fullClientDir, stagingDir);
            ClientUpdateTransactionStore.ThrowIfReparsePointInTree(fullClientDir, cacheDir);

            if (!Directory.Exists(cacheDir))
            {
                return;
            }

            if (clearAll)
            {
                foreach (var file in Directory.EnumerateFiles(cacheDir, "*", SearchOption.TopDirectoryOnly))
                {
                    ClientUpdateTransactionStore.ThrowIfReparsePointInTree(fullClientDir, file);
                    TryDeleteFile(file);
                }

                return;
            }

            var ttl = maxAge ?? TimeSpan.FromDays(7);
            var cutoffUtc = DateTime.UtcNow - ttl;
            var keepResumePaths = new List<(string ResumePath, string MetaPath, DateTime LastWriteUtc)>();

            foreach (var file in Directory.EnumerateFiles(cacheDir, "*", SearchOption.TopDirectoryOnly))
            {
                ClientUpdateTransactionStore.ThrowIfReparsePointInTree(fullClientDir, file);
                var name = Path.GetFileName(file);
                if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(file);
                    continue;
                }

                if (name.EndsWith(".resume", StringComparison.OrdinalIgnoreCase))
                {
                    var stem = name[..^".resume".Length];
                    var metaPath = Path.Combine(cacheDir, stem + ".meta.json");
                    var lastWriteUtc = File.GetLastWriteTimeUtc(file);
                    if (lastWriteUtc < cutoffUtc)
                    {
                        TryDeleteFile(file);
                        ClientUpdateTransactionStore.ThrowIfReparsePointInTree(fullClientDir, metaPath);
                        TryDeleteFile(metaPath);
                        continue;
                    }

                    keepResumePaths.Add((file, metaPath, lastWriteUtc));
                    continue;
                }

                if (name.EndsWith(".meta.json", StringComparison.OrdinalIgnoreCase))
                {
                    var stem = name[..^".meta.json".Length];
                    var resumePath = Path.Combine(cacheDir, stem + ".resume");
                    if (!File.Exists(resumePath) || File.GetLastWriteTimeUtc(file) < cutoffUtc)
                    {
                        TryDeleteFile(file);
                    }

                    continue;
                }

                if (File.GetLastWriteTimeUtc(file) < cutoffUtc)
                {
                    TryDeleteFile(file);
                }
            }

            var cap = Math.Max(0, maxEntries);
            if (keepResumePaths.Count > cap)
            {
                // The large ones are worth keeping: the data packs, not the licence texts beside them.
                foreach (var excess in keepResumePaths.OrderByDescending(x => LengthOrZero(x.ResumePath)).ThenByDescending(x => x.LastWriteUtc).Skip(cap))
                {
                    ClientUpdateTransactionStore.ThrowIfReparsePointInTree(fullClientDir, excess.ResumePath);
                    ClientUpdateTransactionStore.ThrowIfReparsePointInTree(fullClientDir, excess.MetaPath);
                    TryDeleteFile(excess.ResumePath);
                    TryDeleteFile(excess.MetaPath);
                }
            }
        }
        catch (Exception ex)
        {
            // Preserve non-fatal cleanup contract on callers while surfacing unsafe reparse/I/O errors clearly.
            Trace.TraceWarning($"Skipping download resume cache pruning for '{clientDir}': {ex.Message}");
        }
    }

    /// <summary>Downloads a file with HTTP <c>Range</c> resume support and verifies size and SHA-256 before promoting to <paramref name="stagedPath"/>.</summary>
    /// <param name="http">HTTP client used for download requests.</param>
    /// <param name="fileUrl">Source file URL.</param>
    /// <param name="stagedPath">Final staged destination path.</param>
    /// <param name="expectedSha256">Expected hexadecimal SHA-256 digest.</param>
    /// <param name="expectedSize">Expected payload byte length.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous download and verification operation.</returns>
    internal static Task StreamDownloadAndVerifyAsync(
        HttpClient http,
        string fileUrl,
        string stagedPath,
        string expectedSha256,
        long expectedSize,
        CancellationToken cancellationToken) =>
        StreamDownloadAndVerifyAsync(http, fileUrl, stagedPath, expectedSha256, expectedSize, cancellationToken, resumeCacheDir: null);

    /// <summary>Downloads a file with HTTP <c>Range</c> + ETag/<c>If-Range</c> resume support and optional shared resume cache directory.</summary>
    /// <param name="http">HTTP client used for download requests.</param>
    /// <param name="fileUrl">Source file URL.</param>
    /// <param name="stagedPath">Final staged destination path.</param>
    /// <param name="expectedSha256">Expected hexadecimal SHA-256 digest.</param>
    /// <param name="expectedSize">Expected payload byte length.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="resumeCacheDir">Optional cross-attempt partial download cache directory.</param>
    /// <returns>A task representing the asynchronous download and verification operation.</returns>
    internal static async Task StreamDownloadAndVerifyAsync(
        HttpClient http,
        string fileUrl,
        string stagedPath,
        string expectedSha256,
        long expectedSize,
        CancellationToken cancellationToken,
        string? resumeCacheDir)
    {
        if (expectedSize < 0)
        {
            throw new InvalidDataException($"Manifest entry for '{Path.GetFileName(stagedPath)}' has negative expected size.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(stagedPath)!);
        var tempPart = stagedPath + ".part";
        var tempMeta = stagedPath + PartMetaSuffix;
        string? cacheDataPath = null;
        string? cacheMetaPath = null;
        if (!string.IsNullOrWhiteSpace(resumeCacheDir) && IsValidSha256Hex(expectedSha256))
        {
            var cacheKey = expectedSha256.ToLowerInvariant();
            cacheDataPath = Path.Combine(resumeCacheDir, cacheKey + ".resume");
            cacheMetaPath = Path.Combine(resumeCacheDir, cacheKey + ".meta.json");
            RestoreCachedResumeFile(cacheDataPath, cacheMetaPath, tempPart, tempMeta, fileUrl, expectedSize, expectedSha256);
        }

        if (TryPromoteCompletedPart(tempPart, stagedPath, expectedSha256, expectedSize))
        {
            FinishMeta();
            TryDeleteResumeCache(cacheDataPath, cacheMetaPath);
            return;
        }

        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        var deleteCacheOnExit = false;
        try
        {
            for (var attempt = 1; attempt <= MaxDownloadAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var meta = TryReadDownloadResumeMeta(tempMeta, fileUrl, expectedSize, expectedSha256);
                var existingOffset = File.Exists(tempPart) ? new FileInfo(tempPart).Length : 0L;
                if (existingOffset > expectedSize || existingOffset > MaxSingleArchiveEntryBytes)
                {
                    TryDeleteFile(tempPart);
                    TryDeleteFile(tempMeta);
                    existingOffset = 0;
                    meta = null;
                }

                if (TryPromoteCompletedPart(tempPart, stagedPath, expectedSha256, expectedSize))
                {
                    FinishMeta();
                    TryDeleteResumeCache(cacheDataPath, cacheMetaPath);
                    return;
                }

                long totalBytes = 0;
                HttpStatusCode? lastStatus = null;
                try
                {
                    using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    headerCts.CancelAfter(ChunkIdleTimeoutForTests);

                    using var req = new HttpRequestMessage(HttpMethod.Get, fileUrl);
                    if (existingOffset > 0 && existingOffset < expectedSize)
                    {
                        req.Headers.Range = new RangeHeaderValue(existingOffset, null);
                        if (meta is not null)
                        {
                            if (!string.IsNullOrWhiteSpace(meta.ETag)
                                && EntityTagHeaderValue.TryParse(meta.ETag, out var etagVal)
                                && !etagVal.IsWeak)
                            {
                                req.Headers.IfRange = new RangeConditionHeaderValue(etagVal);
                            }
                            else if (!string.IsNullOrWhiteSpace(meta.LastModified)
                                && DateTimeOffset.TryParse(meta.LastModified, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var lastModVal))
                            {
                                req.Headers.IfRange = new RangeConditionHeaderValue(lastModVal);
                            }
                        }
                    }

                    using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, headerCts.Token).ConfigureAwait(false);
                    lastStatus = res.StatusCode;

                    if (res.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                    {
                        TryDeleteFile(tempPart);
                        TryDeleteFile(tempMeta);
                        TryDeleteResumeCache(cacheDataPath, cacheMetaPath);
                        if (attempt < MaxDownloadAttempts)
                        {
                            continue;
                        }

                        res.EnsureSuccessStatusCode();
                    }

                    var isPartial = res.StatusCode == HttpStatusCode.PartialContent;
                    if (isPartial)
                    {
                        if (existingOffset <= 0)
                        {
                            deleteCacheOnExit = true;
                            throw new InvalidDataException($"Unexpected 206 Partial Content without a Range request for '{Path.GetFileName(stagedPath)}'.");
                        }

                        var respEtag = res.Headers.ETag?.ToString();
                        if (meta is not null
                            && !string.IsNullOrWhiteSpace(meta.ETag)
                            && !string.IsNullOrWhiteSpace(respEtag)
                            && !string.Equals(meta.ETag, respEtag, StringComparison.Ordinal))
                        {
                            TryDeleteFile(tempPart);
                            TryDeleteFile(tempMeta);
                            TryDeleteResumeCache(cacheDataPath, cacheMetaPath);
                            if (attempt < MaxDownloadAttempts)
                            {
                                continue;
                            }

                            deleteCacheOnExit = true;
                            throw new InvalidDataException($"ETag changed during resumed download for '{Path.GetFileName(stagedPath)}'.");
                        }

                        var contentRange = res.Content.Headers.ContentRange;
                        if (contentRange is null
                            || !string.Equals(contentRange.Unit, "bytes", StringComparison.OrdinalIgnoreCase)
                            || contentRange.From != existingOffset
                            || (contentRange.Length is { } fullRangeLen && fullRangeLen != expectedSize)
                            || (contentRange.To is { } rangeTo && rangeTo < existingOffset))
                        {
                            deleteCacheOnExit = true;
                            throw new InvalidDataException($"Content-Range mismatch for '{Path.GetFileName(stagedPath)}'.");
                        }

                        var remainingExpected = expectedSize - existingOffset;
                        if (res.Content.Headers.ContentLength is { } partialLen && partialLen != remainingExpected)
                        {
                            deleteCacheOnExit = true;
                            throw new InvalidDataException(
                                string.Format(CultureInfo.InvariantCulture, "Content-Length mismatch for '{0}': expected {1}, got {2}.", Path.GetFileName(stagedPath), remainingExpected, partialLen));
                        }

                        totalBytes = existingOffset;
                        var updatedMeta = new DownloadResumeMeta(
                            fileUrl,
                            expectedSize,
                            expectedSha256,
                            respEtag ?? meta?.ETag,
                            res.Content.Headers.LastModified?.ToString("R") ?? meta?.LastModified);
                        TryWriteDownloadResumeMeta(tempMeta, updatedMeta);
                    }
                    else
                    {
                        res.EnsureSuccessStatusCode();

                        if (res.Content.Headers.ContentLength is { } contentLen)
                        {
                            if (contentLen > MaxSingleArchiveEntryBytes)
                            {
                                deleteCacheOnExit = true;
                                throw new InvalidDataException($"Payload for '{Path.GetFileName(stagedPath)}' exceeds maximum allowed size.");
                            }

                            if (contentLen != expectedSize)
                            {
                                deleteCacheOnExit = true;
                                throw new InvalidDataException(
                                    string.Format(CultureInfo.InvariantCulture, "Content-Length mismatch for '{0}': expected {1}, got {2}.", Path.GetFileName(stagedPath), expectedSize, contentLen));
                            }
                        }

                        totalBytes = 0;
                        var freshMeta = new DownloadResumeMeta(
                            fileUrl,
                            expectedSize,
                            expectedSha256,
                            res.Headers.ETag?.ToString(),
                            res.Content.Headers.LastModified?.ToString("R"));
                        TryWriteDownloadResumeMeta(tempMeta, freshMeta);
                    }

                    await using (var network = await res.Content.ReadAsStreamAsync(headerCts.Token).ConfigureAwait(false))
                    await using (var fs = isPartial
                        ? new FileStream(tempPart, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 81920, useAsync: true)
                        : new FileStream(tempPart, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                    {
                        if (isPartial)
                        {
                            fs.SetLength(existingOffset);
                            fs.Seek(existingOffset, SeekOrigin.Begin);
                        }

                        while (true)
                        {
                            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                            readCts.CancelAfter(ChunkIdleTimeoutForTests);
                            int read;
                            try
                            {
                                read = await network.ReadAsync(buffer.AsMemory(0, buffer.Length), readCts.Token).ConfigureAwait(false);
                            }
                            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && readCts.IsCancellationRequested)
                            {
                                throw new TimeoutException($"Timed out reading '{Path.GetFileName(stagedPath)}'.", ex);
                            }

                            if (read <= 0)
                            {
                                break;
                            }

                            totalBytes += read;
                            if (totalBytes > expectedSize || totalBytes > MaxSingleArchiveEntryBytes)
                            {
                                deleteCacheOnExit = true;
                                throw new InvalidDataException(
                                    string.Format(CultureInfo.InvariantCulture, "Size mismatch for '{0}': expected {1}, exceeded during stream ({2}).", Path.GetFileName(stagedPath), expectedSize, totalBytes));
                            }

                            await fs.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        }

                        await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
                    }

                    if (totalBytes != expectedSize)
                    {
                        if (totalBytes > existingOffset && attempt < MaxDownloadAttempts)
                        {
                            continue;
                        }

                        if (totalBytes == 0)
                        {
                            deleteCacheOnExit = true;
                        }

                        throw new InvalidDataException(
                            string.Format(CultureInfo.InvariantCulture, "Size mismatch for '{0}': expected {1}, got {2}.", Path.GetFileName(stagedPath), expectedSize, totalBytes));
                    }

                    var actualHash = expectedSize == 0
                        ? Convert.ToHexString(SHA256.HashData(Array.Empty<byte>()))
                        : ComputeFileSha256(tempPart);
                    if (!string.Equals(actualHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        deleteCacheOnExit = true;
                        TryDeleteFile(tempPart);
                        TryDeleteFile(tempMeta);
                        throw new InvalidDataException(
                            string.Format(CultureInfo.InvariantCulture, "SHA-256 mismatch for '{0}': expected {1}, got {2}.", Path.GetFileName(stagedPath), expectedSha256, actualHash));
                    }

                    File.Move(tempPart, stagedPath, overwrite: true);
                    FinishMeta();
                    TryDeleteResumeCache(cacheDataPath, cacheMetaPath);
                    return;
                }
                catch (Exception ex) when ((ex is IOException or TimeoutException or HttpRequestException) && !cancellationToken.IsCancellationRequested)
                {
                    var canRetryStatus = lastStatus is null
                        || lastStatus == HttpStatusCode.OK
                        || lastStatus == HttpStatusCode.PartialContent
                        || IsTransientStatus(lastStatus.Value);
                    var currentLen = File.Exists(tempPart) ? new FileInfo(tempPart).Length : 0L;
                    if (canRetryStatus
                        && currentLen > existingOffset
                        && currentLen < expectedSize
                        && attempt < MaxDownloadAttempts)
                    {
                        continue;
                    }

                    throw;
                }
            }
        }
        catch
        {
            if (deleteCacheOnExit)
            {
                TryDeleteResumeCache(cacheDataPath, cacheMetaPath);
            }
            else if (cacheDataPath is not null && cacheMetaPath is not null)
            {
                PersistResumeCacheFile(tempPart, tempMeta, cacheDataPath, cacheMetaPath, fileUrl, expectedSize, expectedSha256);
            }

            TryDeleteFile(tempPart);
            TryDeleteFile(tempMeta);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        // With a cache, the description stays beside the finished file, for KeepFinishedDownloads.
        void FinishMeta()
        {
            if (cacheDataPath is null)
            {
                TryDeleteFile(tempMeta);
            }
            else
            {
                TryWriteDownloadResumeMeta(tempMeta, new DownloadResumeMeta(fileUrl, expectedSize, expectedSha256, ETag: null, LastModified: null));
            }
        }
    }

    private static string ResolveLocalFileSha256(
        string clientDir,
        string filePath,
        FileInfo fileInfo,
        bool bypassHashCache,
        ref Dictionary<string, FileHashCacheEntry>? diskCache,
        ref bool diskCacheDirty)
    {
        var fullPath = Path.GetFullPath(filePath);
        var size = fileInfo.Length;
        var ticks = fileInfo.LastWriteTimeUtc.Ticks;

        if (!bypassHashCache)
        {
            if (FileHashMemoryCache.TryGetValue(fullPath, out var memHit)
                && memHit.Size == size
                && memHit.LastWriteTimeUtcTicks == ticks)
            {
                return memHit.Sha256;
            }

            diskCache ??= TryLoadDiskHashCache(clientDir);
            if (diskCache.TryGetValue(fullPath, out var diskHit)
                && diskHit.Size == size
                && diskHit.LastWriteTimeUtcTicks == ticks)
            {
                FileHashMemoryCache[fullPath] = diskHit;
                return diskHit.Sha256;
            }
        }

        var sha = ComputeFileSha256(fullPath);
        var entry = new FileHashCacheEntry(size, ticks, sha);
        FileHashMemoryCache[fullPath] = entry;
        diskCache ??= TryLoadDiskHashCache(clientDir);
        diskCache[fullPath] = entry;
        diskCacheDirty = true;
        return sha;
    }

    private static Dictionary<string, FileHashCacheEntry> TryLoadDiskHashCache(string clientDir)
    {
        var dict = new Dictionary<string, FileHashCacheEntry>(HashCachePathComparer);
        try
        {
            var cachePath = Path.Combine(clientDir, StagingFolderName, FileHashCacheFileName);
            if (!File.Exists(cachePath))
            {
                return dict;
            }

            var parsed = JsonSerializer.Deserialize<Dictionary<string, FileHashCacheEntry>>(File.ReadAllText(cachePath, Encoding.UTF8));
            if (parsed is not null)
            {
                foreach (var pair in parsed)
                {
                    dict[pair.Key] = pair.Value;
                }
            }
        }
        catch
        {
            // Cache corruption is non-fatal; fall back cleanly to computing SHA-256 on disk.
        }

        return dict;
    }

    private static void TrySaveDiskHashCache(string clientDir, Dictionary<string, FileHashCacheEntry> cache)
    {
        try
        {
            if (!Directory.Exists(clientDir))
            {
                return;
            }

            var stagingContainer = Path.Combine(clientDir, StagingFolderName);
            Directory.CreateDirectory(stagingContainer);
            var cachePath = Path.Combine(stagingContainer, FileHashCacheFileName);
            WriteAtomicText(cachePath, JsonSerializer.Serialize(cache));
        }
        catch
        {
            // Best-effort cache persistence only.
        }
    }

    private static void VerifyStagedEntries(IReadOnlyList<ClientApplyPlanFile> files, string stagedFilesDir)
    {
        var fullStagedRoot = Path.GetFullPath(stagedFilesDir);
        var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in files)
        {
            if (!IsSafeRelativePath(entry.RelativePath) || ClientUpdateTransactionStore.IsProtectedMetadataPath(entry.RelativePath))
            {
                throw new InvalidDataException($"Unsafe staged relative path: '{entry.RelativePath}'.");
            }

            var stagedFull = Path.GetFullPath(entry.StagedPath);
            if (!ClientUpdateTransactionStore.IsPathInsideDirectory(fullStagedRoot, stagedFull))
            {
                throw new InvalidDataException($"Staged file escapes staging root: '{entry.RelativePath}'.");
            }

            if (!File.Exists(stagedFull))
            {
                throw new FileNotFoundException($"Staged update file missing: {entry.RelativePath}", stagedFull);
            }

            ClientUpdateTransactionStore.ThrowIfReparsePointInTree(fullStagedRoot, stagedFull);

            var targetFull = Path.GetFullPath(entry.TargetPath);
            if (!seenTargets.Add(targetFull))
            {
                throw new InvalidDataException($"Duplicate target path in staged plan: '{entry.RelativePath}'.");
            }

            if (entry.ExpectedSize >= 0 && new FileInfo(stagedFull).Length != entry.ExpectedSize)
            {
                throw new InvalidDataException($"Staged file size mismatch for '{entry.RelativePath}'.");
            }

            var actualSha = ComputeFileSha256(stagedFull);
            if (!string.Equals(actualSha, entry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Staged SHA-256 mismatch for '{entry.RelativePath}': expected {entry.Sha256}, got {actualSha}.");
            }
        }
    }

    private static void CommitStagedFilesWithJournal(
        ClientUpdateJournal baseJournal,
        IReadOnlyList<ClientApplyPlanFile> files,
        bool completeHealthCheckImmediately)
    {
        var clientDir = Path.GetFullPath(baseJournal.ClientDir);
        var backupDir = Path.GetFullPath(baseJournal.BackupDir);
        Directory.CreateDirectory(backupDir);

        var requiredBackupBytes = files.Sum(f => File.Exists(f.TargetPath) ? new FileInfo(f.TargetPath).Length : 0L)
            + ClientUpdateTransactionStore.MinimumFreeSpaceReserveBytes;
        ClientUpdateTransactionStore.EnsureSufficientDiskSpace(clientDir, requiredBackupBytes);

        var versionBackups = ClientUpdateTransactionStore.BackupVersionMarkers(clientDir, baseJournal.VersionBackupDir);
        var journalFiles = files.Select(f => new ClientUpdateJournalFile(
            f.RelativePath,
            f.StagedPath,
            Path.GetFullPath(f.TargetPath),
            f.Sha256,
            f.ExpectedSize,
            BackupPath: Path.Combine(backupDir, f.RelativePath.Replace('/', Path.DirectorySeparatorChar)),
            TargetExistedBefore: File.Exists(f.TargetPath),
            AppliedToTarget: false,
            RolledBack: false)).ToList();

        var activeJournal = baseJournal with
        {
            State = ClientUpdateState.Applying,
            Files = journalFiles,
            VersionBackups = versionBackups,
            LastError = null,
        };

        ClientUpdateTransactionStore.FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.BeforeJournalWrite, clientDir);
        ClientUpdateTransactionStore.WriteJournalAtomic(clientDir, activeJournal);

        try
        {
            for (var i = 0; i < journalFiles.Count; i++)
            {
                var entry = journalFiles[i];
                var targetFull = entry.TargetPath;
                if (!ClientUpdateTransactionStore.IsPathInsideDirectory(clientDir, targetFull))
                {
                    throw new InvalidDataException($"Target path escapes client directory: '{entry.RelativePath}'.");
                }

                if (ClientUpdateTransactionStore.ShouldPreserveUserTarget(entry.RelativePath, targetFull))
                {
                    journalFiles[i] = entry with { AppliedToTarget = true };
                    activeJournal = activeJournal with { Files = journalFiles };
                    ClientUpdateTransactionStore.WriteJournalAtomic(clientDir, activeJournal);
                    continue;
                }

                ClientUpdateTransactionStore.ThrowIfReparsePointInTree(clientDir, targetFull);
                if (!File.Exists(entry.StagedPath))
                {
                    throw new FileNotFoundException($"Staged update file missing: {entry.RelativePath}", entry.StagedPath);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(targetFull)!);
                string? recordedBackup = null;
                if (File.Exists(targetFull))
                {
                    ClientUpdateTransactionStore.FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.BeforeFileBackup, clientDir);
                    recordedBackup = entry.BackupPath!;
                    Directory.CreateDirectory(Path.GetDirectoryName(recordedBackup)!);
                    File.Move(targetFull, recordedBackup, overwrite: true);
                }

                entry = entry with
                {
                    TargetExistedBefore = recordedBackup is not null,
                    BackupPath = recordedBackup,
                };
                journalFiles[i] = entry;
                activeJournal = activeJournal with { Files = journalFiles };
                ClientUpdateTransactionStore.WriteJournalAtomic(clientDir, activeJournal);

                ClientUpdateTransactionStore.FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.BeforeFileMove, clientDir);
                File.Move(entry.StagedPath, targetFull, overwrite: true);

                journalFiles[i] = entry with { AppliedToTarget = true };
                activeJournal = activeJournal with { Files = journalFiles };
                ClientUpdateTransactionStore.WriteJournalAtomic(clientDir, activeJournal);

                if (i == 0)
                {
                    ClientUpdateTransactionStore.FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.MidApplyAfterFirstMove, clientDir);
                }
            }

            BeforeVersionStampForTests?.Invoke(clientDir);
            ClientUpdateTransactionStore.FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.BeforeVersionStamp, clientDir);
            WriteLocalVersionFiles(clientDir, baseJournal.TargetVersion);
            ClientUpdateTransactionStore.FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.AfterVersionStamp, clientDir);

            if (completeHealthCheckImmediately)
            {
                activeJournal = activeJournal with { State = ClientUpdateState.HealthChecking };
                ClientUpdateTransactionStore.WriteJournalAtomic(clientDir, activeJournal);

                var committedJournal = activeJournal with { State = ClientUpdateState.Committed };
                ClientUpdateTransactionStore.WriteJournalAtomic(clientDir, committedJournal);
                ClientUpdateTransactionStore.WriteLastUpdateStatus(clientDir, ok: true, baseJournal.TargetVersion, error: null, ClientUpdateState.Committed);
                ClientUpdateTransactionStore.DeleteJournalIfExists(clientDir);
                PruneDownloadResumeCache(clientDir, clearAll: true);
            }
            else
            {
                var pendingHealth = activeJournal with { State = ClientUpdateState.RestartPending };
                ClientUpdateTransactionStore.WriteJournalAtomic(clientDir, pendingHealth);
                ClientUpdateTransactionStore.WriteLastUpdateStatus(clientDir, ok: true, baseJournal.TargetVersion, error: null, ClientUpdateState.RestartPending);
            }
        }
        catch (Exception ex)
        {
            var failedJournal = activeJournal with { LastError = ex.Message };
            var rollbackClean = ClientUpdateTransactionStore.TryRollbackJournal(failedJournal, out var rbErr);
            if (!rollbackClean)
            {
                throw new IOException($"{ex.Message} (Rollback also failed and requires recovery: {rbErr})", ex);
            }

            ClientUpdateTransactionStore.DeleteJournalIfExists(clientDir);
            ClientUpdateTransactionStore.WriteLastUpdateStatus(clientDir, ok: false, baseJournal.PreviousVersion, ex.Message, ClientUpdateState.Failed);
            throw;
        }
    }

    private static bool TryPromoteCompletedPart(string tempPart, string stagedPath, string expectedSha256, long expectedSize)
    {
        if (!File.Exists(tempPart))
        {
            return false;
        }

        var len = new FileInfo(tempPart).Length;
        if (len != expectedSize)
        {
            return false;
        }

        var actualHash = expectedSize == 0
            ? Convert.ToHexString(SHA256.HashData(Array.Empty<byte>()))
            : ComputeFileSha256(tempPart);
        if (!string.Equals(actualHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            TryDeleteFile(tempPart);
            return false;
        }

        File.Move(tempPart, stagedPath, overwrite: true);
        return true;
    }

    private static DownloadResumeMeta? TryReadDownloadResumeMeta(string metaPath, string url, long expectedSize, string expectedSha256)
    {
        try
        {
            if (!File.Exists(metaPath))
            {
                return null;
            }

            var meta = JsonSerializer.Deserialize<DownloadResumeMeta>(File.ReadAllText(metaPath, Encoding.UTF8));
            if (meta is null
                || !string.Equals(meta.Url, url, StringComparison.Ordinal)
                || meta.ExpectedSize != expectedSize
                || !string.Equals(meta.ExpectedSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return meta;
        }
        catch
        {
            return null;
        }
    }

    private static void TryWriteDownloadResumeMeta(string metaPath, DownloadResumeMeta meta)
    {
        try
        {
            WriteAtomicText(metaPath, JsonSerializer.Serialize(meta));
        }
        catch
        {
        }
    }

    private static void RestoreCachedResumeFile(
        string cacheDataPath,
        string cacheMetaPath,
        string tempPart,
        string tempMeta,
        string url,
        long expectedSize,
        string expectedSha256)
    {
        try
        {
            if (File.Exists(tempPart) || !File.Exists(cacheDataPath))
            {
                return;
            }

            // A finished file is the same wherever it came from; a part is continued only at its own address.
            var len = new FileInfo(cacheDataPath).Length;
            if (len != expectedSize && TryReadDownloadResumeMeta(cacheMetaPath, url, expectedSize, expectedSha256) is null)
            {
                TryDeleteResumeCache(cacheDataPath, cacheMetaPath);
                return;
            }

            if (len <= 0 || len > expectedSize)
            {
                TryDeleteResumeCache(cacheDataPath, cacheMetaPath);
                return;
            }

            // Moved, not copied: the packs are large, and KeepFinishedDownloads brings them back if this attempt stops too.
            File.Move(cacheMetaPath, tempMeta, overwrite: true);
            File.Move(cacheDataPath, tempPart, overwrite: true);
        }
        catch
        {
        }
    }

    private static void PersistResumeCacheFile(
        string tempPart,
        string tempMeta,
        string cacheDataPath,
        string cacheMetaPath,
        string url,
        long expectedSize,
        string expectedSha256)
    {
        try
        {
            if (!File.Exists(tempPart))
            {
                return;
            }

            var len = new FileInfo(tempPart).Length;
            if (len <= 0 || len >= expectedSize)
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(cacheDataPath)!);
            var existingMeta = TryReadDownloadResumeMeta(tempMeta, url, expectedSize, expectedSha256)
                ?? new DownloadResumeMeta(url, expectedSize, expectedSha256, ETag: null, LastModified: null);
            File.Move(tempPart, cacheDataPath, overwrite: true);
            WriteAtomicText(cacheMetaPath, JsonSerializer.Serialize(existingMeta));
        }
        catch
        {
        }
    }

    private static void TryDeleteResumeCache(string? cacheDataPath, string? cacheMetaPath)
    {
        if (!string.IsNullOrWhiteSpace(cacheDataPath))
        {
            TryDeleteFile(cacheDataPath);
            TryDeleteFile(cacheDataPath + ".tmp");
        }

        if (!string.IsNullOrWhiteSpace(cacheMetaPath))
        {
            TryDeleteFile(cacheMetaPath);
        }
    }

    private static (int Pid, string? ProcessName, long? StartTimeUtcTicks) SpawnOutOfProcessRunner(string stagingRoot, string clientDir, string planPath)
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

        // Copy satellite resource directories (e.g. vi, de, zh) if present while skipping game/data/staging dirs.
        foreach (var subDir in Directory.EnumerateDirectories(sourceDir))
        {
            var name = Path.GetFileName(subDir);
            if (name.Equals("runtimes", StringComparison.OrdinalIgnoreCase)
                || name.Equals(StagingFolderName, StringComparison.OrdinalIgnoreCase)
                || name.Equals("game", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Data", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Data_S9", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (Directory.EnumerateFiles(subDir, "*.resources.dll", SearchOption.AllDirectories).Any())
            {
                CopyDirectory(subDir, Path.Combine(runnerDir, name));
            }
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
        string? processName = null;
        long? startTimeUtcTicks = null;
        try
        {
            processName = proc.ProcessName;
            startTimeUtcTicks = proc.StartTime.ToUniversalTime().Ticks;
        }
        catch
        {
        }

        return (proc.Id, processName, startTimeUtcTicks);
    }

    private static (string? ProcessName, long? StartTimeUtcTicks) CaptureCurrentProcessIdentity()
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            return (current.ProcessName, current.StartTime.ToUniversalTime().Ticks);
        }
        catch
        {
            return (null, null);
        }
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

    private static string? TryReadVersionFile(string path) => TryReadVersionFile(path, out _);

    private static string? TryReadVersionFile(string path, out string? error)
    {
        if (!File.Exists(path))
        {
            error = null;
            return null;
        }

        try
        {
            var info = new FileInfo(path);
            if (info.Length is 0 or > MaxVersionFileBytes)
            {
                error = null;
                return null;
            }

            var text = File.ReadAllText(path, Encoding.UTF8).Trim().TrimStart('\uFEFF');
            var firstLine = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            error = null;
            return TryParseStrictVersion(firstLine, out _) ? firstLine : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return null;
        }
        catch (Exception)
        {
            error = null;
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

    private static void TryDeleteFile(string path) =>
        ClientUpdateTransactionStore.TryDeleteFile(path);

    private static void TryDeleteDirectory(string path) =>
        ClientUpdateTransactionStore.TryDeleteDirectory(path);

    private sealed record FileHashCacheEntry(
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("lastWriteTimeUtcTicks")] long LastWriteTimeUtcTicks,
        [property: JsonPropertyName("sha256")] string Sha256);

    private sealed record DownloadResumeMeta(
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("expectedSize")] long ExpectedSize,
        [property: JsonPropertyName("expectedSha256")] string ExpectedSha256,
        [property: JsonPropertyName("etag")] string? ETag,
        [property: JsonPropertyName("lastModified")] string? LastModified);
}
