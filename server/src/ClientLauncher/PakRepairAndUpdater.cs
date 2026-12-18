// <copyright file="PakRepairAndUpdater.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Buffers.Binary;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Security.Core;

/// <summary>
/// Result of verifying local client files (<c>Data\hnmo.pak</c>, manifest, signature).
/// </summary>
public sealed record PakVerifyResult(bool IsValid, string Message, IReadOnlyList<string> MissingOrCorruptFiles);

/// <summary>
/// Hub release metadata fetched from <c>latest.json</c>.
/// </summary>
public sealed record HubReleaseInfo(string Version, string? DownloadUrl, string? ManifestUrl);

/// <summary>
/// Verifies <c>Data\hnmo.pak</c> integrity, detached client integrity manifests, checks hub updates, and applies delta updates.
/// </summary>
public static class PakRepairAndUpdater
{
    private const string EmbeddedPublicKeyResourceSuffix = "integrity-pub.pem";
    private const string ClientIntegrityManifestRelPath = "Data/hnmo.client.integrity.json";
    private const string ClientIntegritySignatureRelPath = "Data/hnmo.client.integrity.json.sig";

    private static readonly string[] RequiredClientIntegrityPaths =
    [
        "HNMO.exe",
        "game/HNMO-game.exe",
        "Data/hnmo.pak",
        "Data/hnmo.pak.manifest.json",
        "Data/hnmo.pak.manifest.json.sig",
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
    /// Verifies that required client files and <c>Data\hnmo.pak</c> manifest/signature are intact.
    /// </summary>
    /// <param name="clientDir">The desktop client root folder.</param>
    /// <returns>Verification result.</returns>
    public static PakVerifyResult VerifyLocalFiles(string clientDir)
        => VerifyLocalFiles(clientDir, publicKeyPemOverride: null, requireSignatures: IsPackagedBuild);

    /// <summary>
    /// Verifies local client files, performing full Ed25519 verification against the embedded (or test-override)
    /// public key whenever signatures are present or required.
    /// </summary>
    /// <param name="clientDir">The desktop client root folder.</param>
    /// <param name="publicKeyPemOverride">Optional SPKI PEM public key override (for unit tests).</param>
    /// <param name="requireSignatures">When <c>true</c>, missing pak/client integrity signatures fail verification.</param>
    /// <returns>Verification result.</returns>
    public static PakVerifyResult VerifyLocalFiles(string clientDir, byte[]? publicKeyPemOverride, bool requireSignatures)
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
        var clientIntegrityPath = Path.Combine(clientDir, "Data", "hnmo.client.integrity.json");
        var clientIntegritySigPath = Path.Combine(clientDir, "Data", "hnmo.client.integrity.json.sig");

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
            var manifestBytes = File.ReadAllBytes(manifestPath);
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

            var verifyPakSig = requireSignatures
                || File.Exists(sigPath)
                || File.Exists(clientIntegrityPath)
                || File.Exists(clientIntegritySigPath);
            if (verifyPakSig)
            {
                if (!TryParsePublicKey(publicKeyPemOverride ?? LoadEmbeddedPublicKeyPem(), out var rawPub, out var expectedKeyId))
                {
                    return new PakVerifyResult(false, "Embedded verification key is missing or invalid.", new[] { Path.Combine("Data", "hnmo.pak.manifest.json.sig") });
                }

                if (!File.Exists(sigPath))
                {
                    return new PakVerifyResult(false, "Missing Data\\hnmo.pak.manifest.json.sig. Please repair files.", new[] { Path.Combine("Data", "hnmo.pak.manifest.json.sig") });
                }

                if (!TryVerifySignedFile(
                        "HNMO-PAK-MANIFEST-V1\n"u8,
                        manifestBytes,
                        File.ReadAllBytes(sigPath),
                        rawPub,
                        expectedKeyId))
                {
                    return new PakVerifyResult(false, "Pak manifest signature verification failed. Please repair files.", new[] { Path.Combine("Data", "hnmo.pak.manifest.json.sig") });
                }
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
                    publicKeyPemOverride ?? LoadEmbeddedPublicKeyPem());
                if (!clientIntegrityResult.IsValid)
                {
                    return clientIntegrityResult;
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
            ? $"Máy chủ này đang chạy {serverVersion}. Cập nhật và chơi"
            : $"This server runs {serverVersion}. Update and play";
    }

    /// <summary>
    /// Fetches signed <c>latest.json</c> metadata from the hub or update server.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance.</param>
    /// <param name="latestJsonUrl">The endpoint URL.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Parsed release info, or <c>null</c> on HTTP failure.</returns>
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

    private static PakVerifyResult VerifyDetachedClientIntegrity(
        string clientDir,
        string clientIntegrityPath,
        string clientIntegritySigPath,
        byte[]? publicKeyPem)
    {
        if (!File.Exists(clientIntegrityPath))
        {
            return new PakVerifyResult(false, "Missing Data\\hnmo.client.integrity.json. Please repair files.", [ClientIntegrityManifestRelPath]);
        }

        if (!File.Exists(clientIntegritySigPath))
        {
            return new PakVerifyResult(false, "Missing Data\\hnmo.client.integrity.json.sig. Please repair files.", [ClientIntegritySignatureRelPath]);
        }

        if (!TryParsePublicKey(publicKeyPem, out var rawPub, out var expectedKeyId))
        {
            return new PakVerifyResult(false, "Embedded verification key is missing or invalid.", [ClientIntegritySignatureRelPath]);
        }

        var integrityBytes = File.ReadAllBytes(clientIntegrityPath);
        var sigBytes = File.ReadAllBytes(clientIntegritySigPath);
        if (!TryVerifySignedFile("HNMO-CLIENT-INTEGRITY-V1\n"u8, integrityBytes, sigBytes, rawPub, expectedKeyId))
        {
            return new PakVerifyResult(false, "Client integrity manifest signature verification failed.", [ClientIntegritySignatureRelPath]);
        }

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
            return new PakVerifyResult(false, "Client integrity manifest format is invalid.", [ClientIntegrityManifestRelPath]);
        }

        var fullRoot = Path.GetFullPath(clientDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mismatches = new List<string>();
        foreach (var entry in filesProp.EnumerateArray())
        {
            if (!entry.TryGetProperty("path", out var pProp)
                || !entry.TryGetProperty("sha256", out var hProp))
            {
                return new PakVerifyResult(false, "Malformed entry in client integrity manifest.", [ClientIntegrityManifestRelPath]);
            }

            var rel = pProp.GetString();
            var expectedSha = hProp.GetString();
            if (string.IsNullOrWhiteSpace(rel) || string.IsNullOrWhiteSpace(expectedSha) || !IsSafeRelativePath(rel))
            {
                return new PakVerifyResult(false, $"Unsafe path in client integrity manifest: {rel}", [ClientIntegrityManifestRelPath]);
            }

            if (!seenPaths.Add(rel))
            {
                return new PakVerifyResult(false, $"Duplicate path in client integrity manifest: {rel}", [ClientIntegrityManifestRelPath]);
            }

            var candidate = Path.GetFullPath(Path.Combine(fullRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!candidate.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || !File.Exists(candidate))
            {
                mismatches.Add(rel);
                continue;
            }

            var actualSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(candidate))).ToLowerInvariant();
            if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                mismatches.Add(rel);
            }
        }

        foreach (var req in RequiredClientIntegrityPaths)
        {
            if (!seenPaths.Contains(req))
            {
                mismatches.Add(req);
            }
        }

        if (mismatches.Count > 0)
        {
            return new PakVerifyResult(
                false,
                $"Client integrity verification failed for {string.Join(", ", mismatches)}. Please repair files.",
                mismatches);
        }

        return new PakVerifyResult(true, "All client files verified.", Array.Empty<string>());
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

    private static bool TryParsePublicKey(byte[]? pemBytes, out byte[] rawPublicKey, out string expectedKeyId)
    {
        rawPublicKey = Array.Empty<byte>();
        expectedKeyId = string.Empty;
        if (pemBytes is null || pemBytes.Length == 0)
        {
            return false;
        }

        Span<byte> rawKeySpan = stackalloc byte[Ed25519Verifier.PublicKeySize];
        if (!Ed25519Verifier.TryParsePemPublicKey(pemBytes, rawKeySpan, out var parsedKeyId) || string.IsNullOrEmpty(parsedKeyId))
        {
            return false;
        }

        rawPublicKey = rawKeySpan.ToArray();
        expectedKeyId = parsedKeyId;
        return true;
    }

    private static bool TryVerifySignedFile(
        ReadOnlySpan<byte> domainPrefix,
        ReadOnlySpan<byte> payload,
        ReadOnlySpan<byte> sigFileBytes,
        ReadOnlySpan<byte> rawPublicKey,
        string expectedKeyId)
    {
        if (sigFileBytes.IsEmpty)
        {
            return false;
        }

        string b64Sig;
        var text = Encoding.UTF8.GetString(sigFileBytes).Trim();
        if (text.StartsWith('{'))
        {
            using var sigDoc = JsonDocument.Parse(text);
            var root = sigDoc.RootElement;
            if (root.TryGetProperty("algorithm", out var algProp)
                && !string.Equals(algProp.GetString(), "Ed25519", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (root.TryGetProperty("keyId", out var kidProp))
            {
                var kid = kidProp.GetString();
                if (!string.IsNullOrWhiteSpace(kid) && !string.Equals(kid, expectedKeyId, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            if (!root.TryGetProperty("signature", out var sigProp))
            {
                return false;
            }

            b64Sig = sigProp.GetString() ?? string.Empty;
        }
        else
        {
            b64Sig = text;
        }

        byte[] rawSig;
        try
        {
            rawSig = Convert.FromBase64String(b64Sig);
        }
        catch (FormatException)
        {
            return false;
        }

        if (rawSig.Length != Ed25519Verifier.SignatureSize)
        {
            return false;
        }

        return Ed25519Verifier.VerifyDomainSeparatedRaw(domainPrefix, payload, rawSig, rawPublicKey);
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
