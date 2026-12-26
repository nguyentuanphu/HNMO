// <copyright file="PakRepairAndUpdater.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Integrity;

/// <summary>
/// Verifies <c>Data/hnmo.pak</c> manifests, computes incremental updates using size+mtime hash caching
/// (bypassed during Repair), downloads files with HTTP Range + ETag resume, validates Ed25519 signatures,
/// and applies updates transactionally with automatic rollback.
/// </summary>
public static class PakRepairAndUpdater
{
    /// <summary>Signed domain prefix for <c>hnmo.pak.manifest.json</c>.</summary>
    public const string PakManifestDomain = "HNMO-PAK-MANIFEST-V1\n";

    /// <summary>Signed domain prefix for client update manifests.</summary>
    public const string ClientManifestDomain = "HNMO-CLIENT-MANIFEST-V1\n";

    /// <summary>Signed domain prefix for <c>latest.json</c> pointers.</summary>
    public const string LatestDomain = "HNMO-LATEST-V1\n";

    private const string PakCacheFileName = ".hnmo-pak-hash-cache.json";
    private const long MaxSingleFileDownloadBytes = 2L * 1024 * 1024 * 1024;

    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };
    private static readonly string[] VersionMarkerFiles = ["version.txt", "release-version.txt", "client-version.txt"];

    /// <summary>
    /// Compares two semantic version strings per SemVer 2.0.0 (stripping leading <c>v</c>/<c>V</c>,
    /// ignoring <c>+build</c> metadata, and ranking <c>-prerelease</c> identifiers accurately).
    /// </summary>
    /// <param name="left">First version.</param>
    /// <param name="right">Second version.</param>
    /// <returns>&lt; 0 if <paramref name="left"/> &lt; <paramref name="right"/>, 0 if equal, &gt; 0 otherwise.</returns>
    public static int CompareVersions(string? left, string? right)
    {
        if (TryParseSemVer(left, out var coreA, out var preA) && TryParseSemVer(right, out var coreB, out var preB))
        {
            var len = Math.Max(coreA.Length, coreB.Length);
            for (var i = 0; i < len; i++)
            {
                var va = i < coreA.Length ? coreA[i] : 0;
                var vb = i < coreB.Length ? coreB[i] : 0;
                if (va != vb)
                {
                    return va.CompareTo(vb);
                }
            }

            return ComparePrereleaseIdentifiers(preA, preB);
        }

        if (string.IsNullOrWhiteSpace(left) && string.IsNullOrWhiteSpace(right))
        {
            return 0;
        }

        return string.Compare(left?.Trim() ?? string.Empty, right?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseSemVer(string? raw, out int[] coreParts, out string[] prereleaseIdentifiers)
    {
        coreParts = Array.Empty<int>();
        prereleaseIdentifiers = Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim().TrimStart('v', 'V');
        if (trimmed.Length == 0)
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

        var split = trimmed.Split('.');
        if (split.Length is < 2 or > 4)
        {
            return false;
        }

        var nums = new int[split.Length];
        for (var i = 0; i < split.Length; i++)
        {
            if (split[i].Length is 0 or > 9 || !split[i].All(char.IsAsciiDigit) ||
                !int.TryParse(split[i], NumberStyles.None, CultureInfo.InvariantCulture, out nums[i]))
            {
                return false;
            }
        }

        coreParts = nums;
        return true;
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

    /// <summary>
    /// Determines whether the installed client is older than the server's required minimum version.
    /// </summary>
    /// <param name="installedVersion">Installed client version string.</param>
    /// <param name="minClientVersion">Minimum version required by server.</param>
    /// <returns><c>true</c> if update is mandatory; otherwise <c>false</c>.</returns>
    public static bool NeedsUpdateForServer(string? installedVersion, string? minClientVersion)
    {
        if (string.IsNullOrWhiteSpace(minClientVersion))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(installedVersion))
        {
            return true;
        }

        return CompareVersions(installedVersion, minClientVersion) < 0;
    }

    /// <summary>
    /// Resolves the primary CTA button mode for the current launcher and server state.
    /// </summary>
    /// <param name="isBusy">Whether an update or verification job is actively running.</param>
    /// <param name="server">Currently selected server, if any.</param>
    /// <param name="installedVersion">Installed client version.</param>
    /// <param name="gameFilesHealthy">Whether <c>HNMO-game.app</c>/<c>Main</c> and <c>Data/hnmo.pak</c> are present and healthy.</param>
    /// <returns>Resolved <see cref="PrimaryCtaAction"/>.</returns>
    public static PrimaryCtaAction ResolvePrimaryCta(
        bool isBusy,
        SavedServerEntry? server,
        string? installedVersion,
        bool gameFilesHealthy)
    {
        if (isBusy)
        {
            return PrimaryCtaAction.Updating;
        }

        if (!gameFilesHealthy)
        {
            return server?.ClientManifestUrl is not null || server?.PakManifestUrl is not null
                ? PrimaryCtaAction.UpdateAndPlay
                : PrimaryCtaAction.DownloadClient;
        }

        if (server is null)
        {
            return PrimaryCtaAction.CheckConnection;
        }

        var selectedSeason = ServerCatalog.ResolveSelectedSeasonOption(server);
        var minVer = !string.IsNullOrWhiteSpace(selectedSeason.MinClientVersion)
            ? selectedSeason.MinClientVersion
            : server.MinClientVersion;

        if (NeedsUpdateForServer(installedVersion, minVer))
        {
            return PrimaryCtaAction.UpdateAndPlay;
        }

        if (string.Equals(server.Status, "offline", StringComparison.OrdinalIgnoreCase))
        {
            return PrimaryCtaAction.CheckConnection;
        }

        return PrimaryCtaAction.Play;
    }

    /// <summary>
    /// Reads the installed client version from <c>version.txt</c> or <c>release-version.txt</c> inside <paramref name="clientRoot"/>.
    /// </summary>
    /// <param name="clientRoot">Client root folder.</param>
    /// <returns>Trimmed version string, or <c>"0.0.0"</c> if missing.</returns>
    public static string ReadInstalledClientVersion(string clientRoot)
    {
        var fullRoot = Path.GetFullPath(clientRoot);
        foreach (var file in VersionMarkerFiles)
        {
            var path = Path.Combine(fullRoot, file);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                foreach (var raw in File.ReadLines(path, Encoding.UTF8))
                {
                    if (!string.IsNullOrWhiteSpace(raw))
                    {
                        var normalized = ServerCatalog.NormalizeVersionString(raw);
                        if (normalized is not null)
                        {
                            return normalized;
                        }
                    }
                }
            }
            catch (IOException)
            {
            }
        }

        return "0.0.0";
    }

    /// <summary>
    /// Sanitizes and resolves a manifest relative path under <paramref name="rootDirectory"/>,
    /// throwing if path traversal, rooted paths, or backslashes/escapes are detected.
    /// </summary>
    /// <param name="rootDirectory">Target base directory.</param>
    /// <param name="relativePath">Untrusted relative path from manifest.</param>
    /// <returns>Canonicalized safe path inside <paramref name="rootDirectory"/>.</returns>
    public static string ResolveSafeRelativePath(string rootDirectory, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new InvalidOperationException("Manifest path cannot be empty.");
        }

        if (Path.IsPathRooted(relativePath) ||
            relativePath.StartsWith('/') ||
            relativePath.StartsWith('\\') ||
            relativePath.Contains(':', StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Manifest path must be relative: {relativePath}");
        }

        var normalized = relativePath.Replace('\\', '/');
        var parts = normalized.Split('/', StringSplitOptions.None);
        foreach (var part in parts)
        {
            if (string.IsNullOrEmpty(part) || part == "." || part == "..")
            {
                throw new InvalidOperationException($"Manifest path contains unsafe segment: {relativePath}");
            }
        }

        var baseFull = Path.GetFullPath(rootDirectory);
        var baseWithSep = baseFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(baseFull, normalized.Replace('/', Path.DirectorySeparatorChar)));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!candidate.StartsWith(baseWithSep, comparison))
        {
            throw new InvalidOperationException($"Manifest path escapes client root: {relativePath}");
        }

        return candidate;
    }

    /// <summary>
    /// Builds deterministic canonical JSON bytes (sorted keys, no indentation, optional excluded signature field)
    /// matching HNMO's Ed25519 manifest signing contract.
    /// </summary>
    /// <param name="root">JSON object element.</param>
    /// <param name="excludeProperty">Property name to omit (e.g. <c>signature</c>).</param>
    /// <returns>UTF-8 canonical JSON string.</returns>
    public static string BuildCanonicalJson(JsonElement root, string? excludeProperty = "signature")
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = false }))
        {
            WriteCanonicalElement(writer, root, isRoot: true, excludeProperty);
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>
    /// Verifies a signed JSON envelope (with Base64 <c>signature</c> property or explicit detached signature)
    /// using <see cref="IntegrityVerifier.VerifySignature"/> and the specified domain separator.
    /// </summary>
    /// <param name="domainPrefix">Required domain prefix (e.g. <see cref="ClientManifestDomain"/>).</param>
    /// <param name="jsonBytes">UTF-8 manifest JSON bytes.</param>
    /// <param name="publicKeyPem">Ed25519 public key PEM bytes, or <c>null</c> to load embedded key.</param>
    /// <param name="detachedSignatureBase64">Optional detached signature overriding embedded <c>signature</c> property.</param>
    /// <returns><c>true</c> if signature is valid under the expected domain; otherwise <c>false</c>.</returns>
    public static bool VerifySignedJson(
        string domainPrefix,
        byte[] jsonBytes,
        byte[]? publicKeyPem = null,
        string? detachedSignatureBase64 = null)
    {
        var pem = publicKeyPem ?? IntegrityVerifier.LoadEmbeddedPublicKeyPem();
        if (pem is null || jsonBytes.Length == 0)
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonBytes);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            string? sigB64 = detachedSignatureBase64;
            if (string.IsNullOrWhiteSpace(sigB64) &&
                doc.RootElement.TryGetProperty("signature", out var sigEl) &&
                sigEl.ValueKind == JsonValueKind.String)
            {
                sigB64 = sigEl.GetString();
            }

            if (string.IsNullOrWhiteSpace(sigB64))
            {
                return false;
            }

            var signatureBytes = Convert.FromBase64String(sigB64.Trim());
            var canonical = BuildCanonicalJson(doc.RootElement, excludeProperty: "signature");
            var prefixedMessage = Encoding.UTF8.GetBytes(domainPrefix + canonical);
            return IntegrityVerifier.VerifySignature(prefixedMessage, signatureBytes, pem);
        }
        catch (Exception exception) when (exception is JsonException or FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Verifies a detached Ed25519 signature (<c>manifest.json.sig</c>) against exact <paramref name="manifestBytes"/>,
    /// supporting Bridge's JSON envelope (<c>{ schemaVersion, algorithm, keyId, signature }</c>) as well as
    /// plain Base64 signature text, and checking <c>HNMO-CLIENT-MANIFEST-V1</c>-prefixed bytes as fallback.
    /// </summary>
    /// <param name="manifestBytes">Exact UTF-8 manifest JSON bytes received from the server.</param>
    /// <param name="detachedSignatureBytes">Detached signature file bytes (<c>manifest.json.sig</c>).</param>
    /// <param name="publicKeyPem">Ed25519 public key PEM bytes, or <c>null</c> to load embedded key.</param>
    /// <returns><c>true</c> if signature and optional <c>keyId</c> verify against <paramref name="publicKeyPem"/>; otherwise <c>false</c>.</returns>
    public static bool VerifyDetachedManifestSignature(
        byte[] manifestBytes,
        byte[] detachedSignatureBytes,
        byte[]? publicKeyPem = null) =>
        VerifyDetachedWithDomain(
            manifestBytes,
            detachedSignatureBytes,
            publicKeyPem,
            ClientManifestDomain,
            allowUnprefixed: true);

    /// <summary>
    /// Verifies a detached Ed25519 signature (<c>Data/hnmo.pak.manifest.json.sig</c>) against exact
    /// <paramref name="manifestBytes"/> prefixed with <see cref="PakManifestDomain"/>, matching
    /// <c>package-signing.py sign-pak</c> and <c>HnmoPak.cpp</c>.
    /// </summary>
    /// <param name="manifestBytes">Exact UTF-8 <c>hnmo.pak.manifest.json</c> bytes.</param>
    /// <param name="detachedSignatureBytes">Detached signature file bytes (<c>hnmo.pak.manifest.json.sig</c>).</param>
    /// <param name="publicKeyPem">Ed25519 public key PEM bytes, or <c>null</c> to load embedded key.</param>
    /// <returns><c>true</c> if signature and optional <c>keyId</c> verify under <see cref="PakManifestDomain"/>; otherwise <c>false</c>.</returns>
    public static bool VerifyDetachedPakSignature(
        byte[] manifestBytes,
        byte[] detachedSignatureBytes,
        byte[]? publicKeyPem = null) =>
        VerifyDetachedWithDomain(
            manifestBytes,
            detachedSignatureBytes,
            publicKeyPem,
            PakManifestDomain,
            allowUnprefixed: false);

    /// <summary>
    /// Verifies local <c>Data/hnmo.pak</c> against <c>Data/hnmo.pak.manifest.json</c> and (by default)
    /// detached Ed25519 signature <c>Data/hnmo.pak.manifest.json.sig</c> under <see cref="PakManifestDomain"/>.
    /// Supports fast size+mtime caching during Play checks while forcing full SHA-256 verification when
    /// <paramref name="forceFullHash"/> is <c>true</c>.
    /// </summary>
    /// <param name="clientRoot">Resolved client root folder.</param>
    /// <param name="forceFullHash">If <c>true</c>, bypasses size+mtime cache and computes full SHA-256.</param>
    /// <param name="requireManifestSignature">Whether <c>hnmo.pak.manifest.json.sig</c> must pass Ed25519 signature check.</param>
    /// <param name="publicKeyPem">Optional public key PEM override.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="userDataDirectory">Optional writable user-data directory holding the hash cache.</param>
    /// <returns>Verification outcome.</returns>
    public static async Task<PakVerificationResult> VerifyLocalFilesAsync(
        string clientRoot,
        bool forceFullHash = false,
        bool requireManifestSignature = true,
        byte[]? publicKeyPem = null,
        CancellationToken cancellationToken = default,
        string? userDataDirectory = null)
    {
        var fullRoot = Path.GetFullPath(clientRoot);
        var pakPath = Path.Combine(fullRoot, "Data", "hnmo.pak");
        var manifestPath = Path.Combine(fullRoot, "Data", "hnmo.pak.manifest.json");
        var sigPath = Path.Combine(fullRoot, "Data", "hnmo.pak.manifest.json.sig");
        var mismatches = new List<string>();

        if (!File.Exists(pakPath))
        {
            mismatches.Add("Data/hnmo.pak (missing)");
        }

        if (!File.Exists(manifestPath))
        {
            mismatches.Add("Data/hnmo.pak.manifest.json (missing)");
        }

        if (requireManifestSignature && !File.Exists(sigPath))
        {
            mismatches.Add("Data/hnmo.pak.manifest.json.sig (missing)");
        }

        if (mismatches.Count > 0)
        {
            var missingList = string.Join(", ", mismatches);
            var unsignedNote = requireManifestSignature && !File.Exists(sigPath)
                ? " (unsigned test build)"
                : string.Empty;
            return new PakVerificationResult(
                false,
                0,
                UsedCachedHash: false,
                mismatches,
                $"Missing {mismatches.Count} required file(s): {missingList}{unsignedNote}.");
        }

        byte[] manifestBytes;
        try
        {
            manifestBytes = await File.ReadAllBytesAsync(manifestPath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            mismatches.Add("Data/hnmo.pak.manifest.json (unreadable)");
            return new PakVerificationResult(false, 0, UsedCachedHash: false, mismatches, exception.Message);
        }

        if (requireManifestSignature)
        {
            byte[] sigBytes;
            try
            {
                sigBytes = await File.ReadAllBytesAsync(sigPath, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                mismatches.Add("Data/hnmo.pak.manifest.json.sig (unreadable)");
                return new PakVerificationResult(false, 0, UsedCachedHash: false, mismatches, exception.Message);
            }

            if (!VerifyDetachedPakSignature(manifestBytes, sigBytes, publicKeyPem))
            {
                mismatches.Add("Data/hnmo.pak.manifest.json.sig (invalid signature)");
                return new PakVerificationResult(false, 0, UsedCachedHash: false, mismatches, "Pak manifest signature verification failed.");
            }
        }

        try
        {
            using var doc = JsonDocument.Parse(manifestBytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                mismatches.Add("Data/hnmo.pak.manifest.json (invalid manifest)");
                return new PakVerificationResult(false, 0, UsedCachedHash: false, mismatches, "Pak manifest must be a JSON object.");
            }

            if (root.TryGetProperty("schemaVersion", out var svEl) &&
                (svEl.ValueKind != JsonValueKind.Number || !svEl.TryGetInt32(out var sv) || sv != 1))
            {
                mismatches.Add("Data/hnmo.pak.manifest.json (unsupported schemaVersion)");
                return new PakVerificationResult(false, 0, UsedCachedHash: false, mismatches, "Pak manifest schemaVersion is unsupported.");
            }

            var cachePath = Path.Combine(HostProfileLoader.GetUserDataDirectory(userDataDirectory), PakCacheFileName);
            var pakInfo = new FileInfo(pakPath);
            var format = GetOptionalString(root, "format");
            if (string.Equals(format, "HNMOPAK1", StringComparison.Ordinal))
            {
                return await VerifyHnmopak1Async(root, pakPath, pakInfo, cachePath, forceFullHash, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (format is not null)
            {
                mismatches.Add("Data/hnmo.pak.manifest.json (unsupported format)");
                return new PakVerificationResult(false, 0, UsedCachedHash: false, mismatches, "Pak manifest format is unsupported.");
            }

            return await VerifyLegacyPakShaAsync(root, pakPath, pakInfo, cachePath, forceFullHash, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            mismatches.Add("Data/hnmo.pak.manifest.json (malformed JSON)");
            return new PakVerificationResult(false, 0, UsedCachedHash: false, mismatches, exception.Message);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            mismatches.Add("Data/hnmo.pak (unreadable)");
            return new PakVerificationResult(false, 0, UsedCachedHash: false, mismatches, exception.Message);
        }
    }

    /// <summary>
    /// Computes an incremental update plan from signed client manifest JSON bytes, checking size+mtime caches
    /// unless <paramref name="forceFullHash"/> is enabled. Supports both inline-signed Hub manifests and
    /// Bridge detached <c>manifest.json.sig</c> manifests with relative file paths resolved via <paramref name="filesBaseUrl"/>.
    /// </summary>
    /// <param name="clientRoot">Resolved client root directory.</param>
    /// <param name="manifestBytes">Signed client manifest JSON bytes.</param>
    /// <param name="requireSignature">Whether Ed25519 signature verification is mandatory.</param>
    /// <param name="publicKeyPem">Optional public key PEM override.</param>
    /// <param name="forceFullHash">Whether to bypass size+mtime hash cache (e.g. Repair mode).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="filesBaseUrl">Optional HTTP/HTTPS base URL for resolving relative <c>path</c> entries when <c>url</c> is omitted.</param>
    /// <param name="detachedSignatureBytes">Optional detached signature bytes (<c>manifest.json.sig</c>) when not embedded in JSON.</param>
    /// <param name="userDataDirectory">Optional writable user-data directory holding the hash cache.</param>
    /// <returns>The computed <see cref="ClientUpdatePlan"/>.</returns>
    public static async Task<ClientUpdatePlan> PlanUpdateAsync(
        string clientRoot,
        byte[] manifestBytes,
        bool requireSignature = true,
        byte[]? publicKeyPem = null,
        bool forceFullHash = false,
        CancellationToken cancellationToken = default,
        string? filesBaseUrl = null,
        byte[]? detachedSignatureBytes = null,
        string? userDataDirectory = null)
    {
        if (requireSignature)
        {
            var inlineOk = VerifySignedJson(ClientManifestDomain, manifestBytes, publicKeyPem);
            var detachedOk = !inlineOk &&
                detachedSignatureBytes is { Length: > 0 } &&
                VerifyDetachedManifestSignature(manifestBytes, detachedSignatureBytes, publicKeyPem);
            if (!inlineOk && !detachedOk)
            {
                throw new InvalidOperationException("Client update manifest failed Ed25519 signature verification.");
            }
        }

        using var doc = JsonDocument.Parse(manifestBytes);
        var root = doc.RootElement;
        var version = GetOptionalString(root, "version") ?? "0.0.0";
        var generationId = GetOptionalString(root, "generationId") ?? version;

        if (!root.TryGetProperty("files", out var filesEl) || filesEl.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Client update manifest contains no files array.");
        }

        var fullRoot = Path.GetFullPath(clientRoot);
        var cachePath = Path.Combine(HostProfileLoader.GetUserDataDirectory(userDataDirectory), PakCacheFileName);
        var toUpdate = new List<ClientManifestFileEntry>();
        long totalDownloadBytes = 0;

        foreach (var item in filesEl.EnumerateArray())
        {
            var relPath = GetOptionalString(item, "path") ?? GetOptionalString(item, "relativePath");
            var sha = GetOptionalString(item, "sha256");
            var url = GetOptionalString(item, "url");
            var size = item.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var s) ? s : -1;
            var executable = item.TryGetProperty("executable", out var exEl) && exEl.ValueKind == JsonValueKind.True;

            if (string.IsNullOrWhiteSpace(relPath) || string.IsNullOrWhiteSpace(sha) || size < 0 || size > MaxSingleFileDownloadBytes)
            {
                throw new InvalidOperationException("Manifest contains an invalid file entry.");
            }

            var targetPath = ResolveSafeRelativePath(fullRoot, relPath);
            if (string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(filesBaseUrl))
            {
                var escapedRel = string.Join('/', relPath.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));
                url = filesBaseUrl.TrimEnd('/') + "/" + escapedRel;
            }

            if (string.IsNullOrWhiteSpace(url) ||
                !Uri.TryCreate(url, UriKind.Absolute, out var parsedUrl) ||
                !ClientHostUpdater.IsTrustedUpdateTransportUri(parsedUrl))
            {
                throw new UntrustedUpdateUrlException($"Manifest download URL must use https (or loopback http for local testing): {relPath}");
            }

            var upToDate = false;
            if (File.Exists(targetPath))
            {
                var fi = new FileInfo(targetPath);
                if (fi.Length == size)
                {
                    if (!forceFullHash)
                    {
                        var cached = TryReadPakHashCache(cachePath, targetPath);
                        if (cached is not null &&
                            cached.Size == fi.Length &&
                            cached.LastWriteTimeUtcTicks == fi.LastWriteTimeUtc.Ticks &&
                            string.Equals(cached.Sha256, sha, StringComparison.OrdinalIgnoreCase))
                        {
                            upToDate = true;
                        }
                    }

                    if (!upToDate)
                    {
                        var actual = await ComputeSha256HexAsync(targetPath, cancellationToken).ConfigureAwait(false);
                        if (string.Equals(actual, sha, StringComparison.OrdinalIgnoreCase))
                        {
                            WritePakHashCache(cachePath, targetPath, fi.Length, fi.LastWriteTimeUtc.Ticks, actual);
                            upToDate = true;
                        }
                    }
                }
            }

            if (!upToDate)
            {
                toUpdate.Add(new ClientManifestFileEntry(
                    relPath.Replace('\\', '/'),
                    sha.ToLowerInvariant(),
                    size,
                    parsedUrl.AbsoluteUri,
                    executable));
                totalDownloadBytes += size;
            }
        }

        return new ClientUpdatePlan(version, generationId, toUpdate, totalDownloadBytes);
    }

    /// <summary>
    /// Downloads a single verified payload with HTTP Range + <c>If-Range</c> ETag resume support,
    /// enforcing exact byte length and SHA-256 verification before moving into <paramref name="destinationPath"/>.
    /// </summary>
    /// <param name="httpClient">HTTP client.</param>
    /// <param name="url">Download URL.</param>
    /// <param name="destinationPath">Verified target staging path.</param>
    /// <param name="expectedSha256">Expected lowercase hex SHA-256 digest.</param>
    /// <param name="expectedSize">Expected total byte length.</param>
    /// <param name="resumeCacheDirectory">Resume cache directory for partial downloads.</param>
    /// <param name="progress">Optional progress callback receiving bytes written so far.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Completed task.</returns>
    public static async Task DownloadWithResumeAsync(
        HttpClient httpClient,
        string url,
        string destinationPath,
        string expectedSha256,
        long expectedSize,
        string resumeCacheDirectory,
        Action<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        if (expectedSize < 0 || expectedSize > MaxSingleFileDownloadBytes)
        {
            throw new InvalidOperationException("Unexpected file size in update manifest.");
        }

        Directory.CreateDirectory(resumeCacheDirectory);
        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{url}|{expectedSha256}"))).ToLowerInvariant()[..24];
        var partialPath = Path.Combine(resumeCacheDirectory, $"{keyHash}.part");
        var metaPath = Path.Combine(resumeCacheDirectory, $"{keyHash}.etag");

        long existingOffset = 0;
        string? storedEtag = null;
        if (File.Exists(partialPath) && File.Exists(metaPath))
        {
            var partialInfo = new FileInfo(partialPath);
            storedEtag = (await File.ReadAllTextAsync(metaPath, cancellationToken).ConfigureAwait(false)).Trim();
            if (partialInfo.Length > 0 && partialInfo.Length < expectedSize && !string.IsNullOrWhiteSpace(storedEtag))
            {
                existingOffset = partialInfo.Length;
            }
            else if (partialInfo.Length == expectedSize)
            {
                var preHash = await ComputeSha256HexAsync(partialPath, cancellationToken).ConfigureAwait(false);
                if (string.Equals(preHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    PromoteStagedFile(partialPath, metaPath, destinationPath);
                    progress?.Invoke(expectedSize);
                    return;
                }

                TryDelete(partialPath);
                TryDelete(metaPath);
            }
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existingOffset > 0 && !string.IsNullOrWhiteSpace(storedEtag))
        {
            request.Headers.Range = new RangeHeaderValue(existingOffset, null);
            request.Headers.TryAddWithoutValidation("If-Range", storedEtag);
        }

        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            TryDelete(partialPath);
            TryDelete(metaPath);
            throw new InvalidOperationException("Remote server returned 416 Range Not Satisfiable.");
        }

        response.EnsureSuccessStatusCode();

        var responseEtag = response.Headers.ETag?.ToString();
        var appending = false;
        if (response.StatusCode == HttpStatusCode.PartialContent &&
            existingOffset > 0 &&
            response.Content.Headers.ContentRange?.From == existingOffset &&
            (string.IsNullOrWhiteSpace(responseEtag) || string.Equals(responseEtag, storedEtag, StringComparison.Ordinal)))
        {
            appending = true;
        }
        else
        {
            existingOffset = 0;
        }

        if (!string.IsNullOrWhiteSpace(responseEtag))
        {
            await File.WriteAllTextAsync(metaPath, responseEtag, cancellationToken).ConfigureAwait(false);
        }

        var mode = appending ? FileMode.Append : FileMode.Create;
        await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        await using (var target = new FileStream(partialPath, mode, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            var written = existingOffset;
            var buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (written + read > expectedSize)
                {
                    throw new InvalidOperationException("Downloaded payload exceeded expected manifest size.");
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                written += read;
                progress?.Invoke(written);
            }

            if (written != expectedSize)
            {
                throw new InvalidOperationException($"Downloaded size mismatch: expected {expectedSize} bytes, received {written}.");
            }
        }

        var downloadedSha = await ComputeSha256HexAsync(partialPath, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(downloadedSha, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(partialPath);
            TryDelete(metaPath);
            throw new InvalidOperationException("Downloaded payload failed SHA-256 integrity verification.");
        }

        PromoteStagedFile(partialPath, metaPath, destinationPath);
    }

    /// <summary>
    /// Executes a transactional client update plan (backup -> stage -> atomic replace -> version markers),
    /// automatically rolling back if any file fails verification or replacement.
    /// </summary>
    /// <param name="clientRoot">Target client directory.</param>
    /// <param name="plan">Computed <see cref="ClientUpdatePlan"/>.</param>
    /// <param name="httpClient">HTTP client used for downloading payloads.</param>
    /// <param name="progress">Optional fractional progress callback (<c>0.0..1.0</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if applied cleanly.</returns>
    public static async Task<bool> ExecuteUpdateAsync(
        string clientRoot,
        ClientUpdatePlan plan,
        HttpClient httpClient,
        Action<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(httpClient);

        var fullRoot = Path.GetFullPath(clientRoot);
        var txId = "tx-" + Guid.NewGuid().ToString("N")[..12];
        var jobDir = Path.Combine(ClientUpdateTransactionStore.GetStagingRoot(fullRoot), txId);
        var stagingFilesDir = Path.Combine(jobDir, "files");
        var backupDir = Path.Combine(jobDir, "backup");
        var versionBackupDir = Path.Combine(jobDir, "backup-versions");
        var resumeCacheDir = ClientUpdateTransactionStore.GetDownloadCacheDirectory(fullRoot);

        Directory.CreateDirectory(stagingFilesDir);
        Directory.CreateDirectory(backupDir);
        Directory.CreateDirectory(versionBackupDir);

        var previousVersion = ReadInstalledClientVersion(fullRoot);
        var journalFiles = new List<ClientUpdateJournalFile>(plan.FilesToUpdate.Count);

        for (var i = 0; i < plan.FilesToUpdate.Count; i++)
        {
            var entry = plan.FilesToUpdate[i];
            var targetPath = ResolveSafeRelativePath(fullRoot, entry.RelativePath);
            var stagedPath = ResolveSafeRelativePath(stagingFilesDir, entry.RelativePath);
            var backupPath = Path.Combine(backupDir, $"{i:D4}.bak");
            journalFiles.Add(new ClientUpdateJournalFile(
                entry.RelativePath,
                stagedPath,
                targetPath,
                entry.Sha256,
                entry.Size,
                backupPath,
                File.Exists(targetPath),
                AppliedToTarget: false,
                RolledBack: false));
        }

        var versionBackups = new List<ClientVersionBackupEntry>();
        foreach (var marker in VersionMarkerFiles)
        {
            var target = Path.Combine(fullRoot, marker);
            var backup = Path.Combine(versionBackupDir, marker + ".bak");
            var existed = File.Exists(target);
            if (existed)
            {
                File.Copy(target, backup, overwrite: true);
            }

            versionBackups.Add(new ClientVersionBackupEntry(target, backup, existed));
        }

        var journal = new ClientUpdateJournal(
            ClientUpdateTransactionStore.JournalSchemaVersion,
            txId,
            fullRoot,
            jobDir,
            backupDir,
            versionBackupDir,
            previousVersion,
            plan.TargetVersion,
            plan.GenerationId,
            ClientUpdateState.Downloading,
            journalFiles,
            versionBackups,
            RelaunchServerKey: null,
            RelaunchSeason: null,
            RunnerPid: Environment.ProcessId,
            LastError: null,
            UpdatedUtc: DateTimeOffset.UtcNow);
        ClientUpdateTransactionStore.WriteJournalAtomic(fullRoot, journal);

        try
        {
            long completedBytes = 0;
            var totalBytes = Math.Max(1L, plan.TotalDownloadBytes);
            for (var i = 0; i < plan.FilesToUpdate.Count; i++)
            {
                var entry = plan.FilesToUpdate[i];
                var jf = journalFiles[i];
                var baseBytes = completedBytes;
                await DownloadWithResumeAsync(
                    httpClient,
                    entry.Url,
                    jf.StagingFilePath,
                    entry.Sha256,
                    entry.Size,
                    resumeCacheDir,
                    bytes => progress?.Invoke(Math.Clamp((baseBytes + bytes) / (double)totalBytes, 0.0, 0.92)),
                    cancellationToken).ConfigureAwait(false);
                completedBytes += entry.Size;
            }

            journal = journal with { State = ClientUpdateState.BackingUp, UpdatedUtc = DateTimeOffset.UtcNow };
            ClientUpdateTransactionStore.WriteJournalAtomic(fullRoot, journal);

            foreach (var jf in journalFiles)
            {
                if (jf.TargetExistedBefore && File.Exists(jf.TargetFilePath))
                {
                    File.Copy(jf.TargetFilePath, jf.BackupPath, overwrite: true);
                }
            }

            journal = journal with { State = ClientUpdateState.Applying, UpdatedUtc = DateTimeOffset.UtcNow };
            ClientUpdateTransactionStore.WriteJournalAtomic(fullRoot, journal);

            for (var i = 0; i < journalFiles.Count; i++)
            {
                var jf = journalFiles[i];
                var targetDir = Path.GetDirectoryName(jf.TargetFilePath);
                if (!string.IsNullOrWhiteSpace(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                File.Copy(jf.StagingFilePath, jf.TargetFilePath, overwrite: true);
                if (plan.FilesToUpdate[i].Executable || IsMacOsExecutableArtifact(jf.RelativePath))
                {
                    GameLauncher.EnsureUnixExecutableBit(jf.TargetFilePath);
                }

                journalFiles[i] = jf with { AppliedToTarget = true };
            }

            foreach (var marker in VersionMarkerFiles)
            {
                var markerPath = Path.Combine(fullRoot, marker);
                var markerTmpPath = markerPath + ".tmp";
                await File.WriteAllTextAsync(markerTmpPath, plan.TargetVersion + "\n", cancellationToken).ConfigureAwait(false);
                File.Move(markerTmpPath, markerPath, overwrite: true);
            }

            journal = journal with { State = ClientUpdateState.Committed, UpdatedUtc = DateTimeOffset.UtcNow };
            ClientUpdateTransactionStore.WriteJournalAtomic(fullRoot, journal);
            ClientUpdateTransactionStore.DeleteJournal(fullRoot);
            ClientUpdateTransactionStore.CleanupJobDirectorySafe(jobDir);
            ClientUpdateTransactionStore.PruneDownloadResumeCache(resumeCacheDir);
            ClientUpdateTransactionStore.WriteLastStatus(fullRoot, ClientUpdateState.Committed, null);
            progress?.Invoke(1.0);
            return true;
        }
        catch (Exception exception)
        {
            journal = journal with { State = ClientUpdateState.RollingBack, LastError = exception.Message, UpdatedUtc = DateTimeOffset.UtcNow };
            ClientUpdateTransactionStore.WriteJournalAtomic(fullRoot, journal);
            ClientUpdateTransactionStore.RollbackJournal(fullRoot, journal);
            ClientUpdateTransactionStore.WriteLastStatus(fullRoot, ClientUpdateState.RolledBack, exception.Message);
            ClientUpdateTransactionStore.DeleteJournal(fullRoot);
            throw;
        }
    }

    private static bool IsMacOsExecutableArtifact(string relativePath) =>
        relativePath.Contains("/Contents/MacOS/", StringComparison.OrdinalIgnoreCase) ||
        relativePath.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase);

    private static void PromoteStagedFile(string partialPath, string metaPath, string destinationPath)
    {
        var destDir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(destDir))
        {
            Directory.CreateDirectory(destDir);
        }

        File.Move(partialPath, destinationPath, overwrite: true);
        TryDelete(metaPath);
    }

    private static void TryDelete(string path)
    {
        if (File.Exists(path))
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
        }
    }

    private static async Task<string> ComputeSha256HexAsync(string path, CancellationToken cancellationToken)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var hash = await SHA256.HashDataAsync(fs, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void WriteCanonicalElement(
        Utf8JsonWriter writer,
        JsonElement element,
        bool isRoot,
        string? excludeProperty)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                var props = element.EnumerateObject()
                    .Where(p => !(isRoot && excludeProperty is not null && string.Equals(p.Name, excludeProperty, StringComparison.Ordinal)))
                    .OrderBy(p => p.Name, StringComparer.Ordinal);
                foreach (var prop in props)
                {
                    writer.WritePropertyName(prop.Name);
                    WriteCanonicalElement(writer, prop.Value, isRoot: false, excludeProperty: null);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonicalElement(writer, item, isRoot: false, excludeProperty: null);
                }

                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static string? GetOptionalString(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var raw = el.GetString();
        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
    }

    private static PakHashCacheEntry? TryReadPakHashCache(string cachePath, string filePath)
    {
        if (!File.Exists(cachePath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(cachePath, Encoding.UTF8);
            var map = JsonSerializer.Deserialize<Dictionary<string, PakHashCacheEntry>>(json);
            if (map is not null && map.TryGetValue(Path.GetFullPath(filePath), out var entry))
            {
                return entry;
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
        }

        return null;
    }

    private static void WritePakHashCache(string cachePath, string filePath, long size, long lastWriteTicks, string sha256)
    {
        try
        {
            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            Dictionary<string, PakHashCacheEntry> map;
            if (File.Exists(cachePath))
            {
                try
                {
                    map = JsonSerializer.Deserialize<Dictionary<string, PakHashCacheEntry>>(File.ReadAllText(cachePath, Encoding.UTF8))
                        ?? new Dictionary<string, PakHashCacheEntry>();
                }
                catch (Exception exception) when (exception is IOException or JsonException)
                {
                    map = new Dictionary<string, PakHashCacheEntry>();
                }
            }
            else
            {
                map = new Dictionary<string, PakHashCacheEntry>();
            }

            map[Path.GetFullPath(filePath)] = new PakHashCacheEntry(size, lastWriteTicks, sha256);
            var tmp = cachePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(map, PrettyJson), Encoding.UTF8);
            File.Move(tmp, cachePath, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool TryExtractDetachedSignature(byte[] signatureBytesOrJson, byte[] publicKeyPem, out byte[] rawSignature)
    {
        rawSignature = Array.Empty<byte>();
        var text = Encoding.UTF8.GetString(signatureBytesOrJson).Trim();
        if (text.Length == 0)
        {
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
                    return false;
                }

                if (root.TryGetProperty("schemaVersion", out var schema) &&
                    (schema.ValueKind != JsonValueKind.Number || schema.GetInt32() != 1))
                {
                    return false;
                }

                if (root.TryGetProperty("algorithm", out var alg) &&
                    !string.Equals(alg.GetString(), "Ed25519", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (root.TryGetProperty("keyId", out var kidEl))
                {
                    if (kidEl.ValueKind != JsonValueKind.String ||
                        kidEl.GetString() is not { Length: 16 } declaredKeyId)
                    {
                        return false;
                    }

                    var actualKeyId = ComputePemKeyId(publicKeyPem);
                    if (actualKeyId is null || !string.Equals(declaredKeyId, actualKeyId, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }

                var b64 = GetOptionalString(root, "signature");
                if (string.IsNullOrWhiteSpace(b64))
                {
                    return false;
                }

                rawSignature = Convert.FromBase64String(b64);
                return rawSignature.Length == 64;
            }

            rawSignature = Convert.FromBase64String(text);
            return rawSignature.Length == 64;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            rawSignature = Array.Empty<byte>();
            return false;
        }
    }

    private static string? ComputePemKeyId(byte[] publicKeyPem)
    {
        try
        {
            var pemText = Encoding.UTF8.GetString(publicKeyPem);
            if (!PemEncoding.TryFind(pemText, out var fields))
            {
                return null;
            }

            var der = Convert.FromBase64String(pemText[fields.Base64Data]);
            return Convert.ToHexString(SHA256.HashData(der)).ToLowerInvariant()[..16];
        }
        catch (Exception exception) when (exception is DecoderFallbackException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static async Task<PakVerificationResult> VerifyHnmopak1Async(
        JsonElement root,
        string pakPath,
        FileInfo pakInfo,
        string cachePath,
        bool forceFullHash,
        CancellationToken cancellationToken)
    {
        if (!root.TryGetProperty("entryCount", out var countEl) ||
            !countEl.TryGetUInt32(out var expectedCount) ||
            expectedCount == 0 ||
            !root.TryGetProperty("indexOffset", out var offsetEl) ||
            !offsetEl.TryGetInt64(out var expectedIndexOffset) ||
            expectedIndexOffset < 24 ||
            GetOptionalString(root, "indexSha256") is not { } expectedIndexSha ||
            !root.TryGetProperty("pakSize", out var pakSizeEl) ||
            !pakSizeEl.TryGetInt64(out var expectedPakSize) ||
            expectedPakSize <= expectedIndexOffset)
        {
            return new PakVerificationResult(
                false,
                0,
                UsedCachedHash: false,
                new[] { "Data/hnmo.pak.manifest.json (invalid manifest)" },
                "Pak manifest is invalid.");
        }

        if (pakInfo.Length != expectedPakSize)
        {
            return new PakVerificationResult(
                false,
                1,
                UsedCachedHash: false,
                new[] { $"Data/hnmo.pak (size mismatch: got {pakInfo.Length}, expected {expectedPakSize})" },
                "hnmo.pak size mismatch.");
        }

        await using var fs = new FileStream(pakPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var hdr = new byte[24];
        var read = await fs.ReadAtLeastAsync(hdr, hdr.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (read != hdr.Length ||
            Encoding.ASCII.GetString(hdr, 0, 8) != "HNMOPAK1" ||
            BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(8, 4)) != 1 ||
            BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(12, 4)) != expectedCount ||
            BinaryPrimitives.ReadUInt64LittleEndian(hdr.AsSpan(16, 8)) != (ulong)expectedIndexOffset)
        {
            return new PakVerificationResult(
                false,
                1,
                UsedCachedHash: false,
                new[] { "Data/hnmo.pak (header mismatch)" },
                "hnmo.pak header mismatch.");
        }

        return await VerifyDigestWithCacheAsync(
            pakPath,
            pakInfo,
            cachePath,
            forceFullHash,
            expectedIndexSha,
            "hnmo.pak index checksum mismatch.",
            async () =>
            {
                fs.Position = expectedIndexOffset;
                var hash = await SHA256.HashDataAsync(fs, cancellationToken).ConfigureAwait(false);
                return Convert.ToHexString(hash).ToLowerInvariant();
            }).ConfigureAwait(false);
    }

    private static async Task<PakVerificationResult> VerifyLegacyPakShaAsync(
        JsonElement root,
        string pakPath,
        FileInfo pakInfo,
        string cachePath,
        bool forceFullHash,
        CancellationToken cancellationToken)
    {
        var expectedSha = GetOptionalString(root, "sha256") ?? GetOptionalString(root, "pakSha256");
        long? expectedSize = root.TryGetProperty("size", out var sizeEl) && sizeEl.TryGetInt64(out var parsedSize)
            ? parsedSize
            : null;

        if (string.IsNullOrWhiteSpace(expectedSha) &&
            root.TryGetProperty("files", out var filesEl) &&
            filesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in filesEl.EnumerateArray())
            {
                var p = GetOptionalString(entry, "path") ?? GetOptionalString(entry, "relativePath");
                if (p is not null &&
                    (string.Equals(p, "Data/hnmo.pak", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(p, "hnmo.pak", StringComparison.OrdinalIgnoreCase)))
                {
                    expectedSha = GetOptionalString(entry, "sha256");
                    if (entry.TryGetProperty("size", out var eSize) && eSize.TryGetInt64(out var es))
                    {
                        expectedSize = es;
                    }

                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(expectedSha))
        {
            return new PakVerificationResult(
                false,
                0,
                UsedCachedHash: false,
                new[] { "Data/hnmo.pak.manifest.json (invalid manifest)" },
                "Pak manifest is missing integrity fields.");
        }

        if (expectedSize.HasValue && pakInfo.Length != expectedSize.Value)
        {
            return new PakVerificationResult(
                false,
                1,
                UsedCachedHash: false,
                new[] { $"Data/hnmo.pak (size mismatch: got {pakInfo.Length}, expected {expectedSize.Value})" },
                "hnmo.pak size mismatch.");
        }

        return await VerifyDigestWithCacheAsync(
            pakPath,
            pakInfo,
            cachePath,
            forceFullHash,
            expectedSha,
            "hnmo.pak digest mismatch.",
            () => ComputeSha256HexAsync(pakPath, cancellationToken)).ConfigureAwait(false);
    }

    private static async Task<PakVerificationResult> VerifyDigestWithCacheAsync(
        string pakPath,
        FileInfo pakInfo,
        string cachePath,
        bool forceFullHash,
        string expectedSha,
        string mismatchMessage,
        Func<Task<string>> computeShaAsync)
    {
        if (!forceFullHash)
        {
            var cached = TryReadPakHashCache(cachePath, pakPath);
            if (cached is not null &&
                cached.Size == pakInfo.Length &&
                cached.LastWriteTimeUtcTicks == pakInfo.LastWriteTimeUtc.Ticks &&
                string.Equals(cached.Sha256, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                return new PakVerificationResult(true, 1, UsedCachedHash: true, Array.Empty<string>());
            }
        }

        var actualSha = await computeShaAsync().ConfigureAwait(false);
        if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
        {
            return new PakVerificationResult(
                false,
                1,
                UsedCachedHash: false,
                new[] { "Data/hnmo.pak (SHA-256 mismatch)" },
                mismatchMessage);
        }

        WritePakHashCache(cachePath, pakPath, pakInfo.Length, pakInfo.LastWriteTimeUtc.Ticks, actualSha);
        return new PakVerificationResult(true, 1, UsedCachedHash: false, Array.Empty<string>());
    }

    private static bool VerifyDetachedWithDomain(
        byte[] manifestBytes,
        byte[] detachedSignatureBytes,
        byte[]? publicKeyPem,
        string domainPrefix,
        bool allowUnprefixed)
    {
        var pem = publicKeyPem ?? IntegrityVerifier.LoadEmbeddedPublicKeyPem();
        if (pem is null ||
            manifestBytes is null ||
            manifestBytes.Length == 0 ||
            detachedSignatureBytes is null ||
            detachedSignatureBytes.Length == 0)
        {
            return false;
        }

        if (!TryExtractDetachedSignature(detachedSignatureBytes, pem, out var sigBytes))
        {
            return false;
        }

        if (allowUnprefixed && IntegrityVerifier.VerifySignature(manifestBytes, sigBytes, pem))
        {
            return true;
        }

        var prefixBytes = Encoding.UTF8.GetBytes(domainPrefix);
        var prefixed = new byte[prefixBytes.Length + manifestBytes.Length];
        prefixBytes.CopyTo(prefixed, 0);
        manifestBytes.CopyTo(prefixed, prefixBytes.Length);
        return IntegrityVerifier.VerifySignature(prefixed, sigBytes, pem);
    }

    private sealed record PakHashCacheEntry(long Size, long LastWriteTimeUtcTicks, string Sha256);
}
