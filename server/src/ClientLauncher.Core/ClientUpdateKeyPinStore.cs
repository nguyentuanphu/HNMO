// <copyright file="ClientUpdateKeyPinStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.Security.Core;

/// <summary>
/// Manages per-origin Ed25519 SPKI public key pins in <c>trusted-host-keys.json</c>
/// alongside optional distribution-bundled <c>Data/trusted-host-keys/*.pem</c> pins so silent key rotation
/// or MITM key substitution fails closed across both Windows and macOS launchers.
/// </summary>
public static class ClientUpdateKeyPinStore
{
    /// <summary>User pin store file name written next to <c>servers.json</c>.</summary>
    public const string PinFileName = "trusted-host-keys.json";

    /// <summary>Optional distribution pin subdirectory under <c>Data/</c>.</summary>
    public const string DistributionKeysDirectoryName = "trusted-host-keys";

    private const int StoreSchemaVersion = 1;
    private const int MaxPublicKeyFileBytes = 65536;

    private static readonly Lock SyncRoot = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// Resolves the JSON file path used to persist per-host Ed25519 pins
    /// (<c>Path.Combine(HostProfileLoader.GetUserDataDirectory(), "trusted-host-keys.json")</c>).
    /// </summary>
    /// <param name="pinDirectory">Optional override user-data directory (e.g. for isolated tests).</param>
    /// <returns>Absolute path to <c>trusted-host-keys.json</c>.</returns>
    public static string GetPinFilePath(string? pinDirectory = null) =>
        Path.Combine(HostProfileLoader.GetUserDataDirectory(pinDirectory), PinFileName);

    /// <summary>
    /// Resolves the optional distribution pin folder (<c>&lt;clientRoot&gt;/Data/trusted-host-keys</c>).
    /// </summary>
    /// <param name="clientRoot">Client root folder.</param>
    /// <returns>Absolute distribution pin folder path.</returns>
    public static string GetDistributionKeysDirectory(string clientRoot)
    {
        if (string.IsNullOrWhiteSpace(clientRoot))
        {
            throw new ArgumentException("Client root directory is required.", nameof(clientRoot));
        }

        return Path.Combine(Path.GetFullPath(clientRoot), "Data", DistributionKeysDirectoryName);
    }

    /// <summary>
    /// Normalizes an HTTP/HTTPS manifest URI to the canonical shared <c>originKey</c>
    /// (<c>scheme://host:port</c> with explicit port).
    /// </summary>
    /// <param name="manifestUri">Absolute HTTP/HTTPS manifest URI.</param>
    /// <returns>Canonical lowercase <c>scheme://host:port</c> string.</returns>
    public static string NormalizeOriginKey(Uri manifestUri)
    {
        ArgumentNullException.ThrowIfNull(manifestUri);
        if (!manifestUri.IsAbsoluteUri ||
            (!string.Equals(manifestUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(manifestUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Manifest URI must be an absolute http or https URI.", nameof(manifestUri));
        }

        return $"{manifestUri.Scheme.ToLowerInvariant()}://{manifestUri.IdnHost.ToLowerInvariant()}:{manifestUri.Port}";
    }

    /// <summary>
    /// Validates that <paramref name="publicKeyPem"/> contains a well-formed Ed25519 SPKI PEM public key.
    /// </summary>
    /// <param name="publicKeyPem">Candidate UTF-8/ASCII PEM bytes.</param>
    /// <param name="normalizedPem">Normalized LF-terminated PEM text.</param>
    /// <param name="keyId">Computed 16-hex-character SHA-256 key identifier.</param>
    /// <returns><see langword="true"/> when <paramref name="publicKeyPem"/> is a valid Ed25519 SPKI key.</returns>
    public static bool TryValidatePublicKeyPem(byte[]? publicKeyPem, out string normalizedPem, out string keyId)
    {
        normalizedPem = string.Empty;
        keyId = string.Empty;
        if (publicKeyPem is not { Length: > 0 } || publicKeyPem.Length > MaxPublicKeyFileBytes)
        {
            return false;
        }

        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        if (!Ed25519Verifier.TryParsePemPublicKey(publicKeyPem, rawKey, out var parsedKeyId) ||
            string.IsNullOrWhiteSpace(parsedKeyId))
        {
            return false;
        }

        string pemText;
        try
        {
            pemText = Encoding.UTF8.GetString(publicKeyPem);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        normalizedPem = pemText.Replace("\r\n", "\n", StringComparison.Ordinal).Trim() + "\n";
        keyId = parsedKeyId;
        return true;
    }

    /// <summary>
    /// Compares two Ed25519 SPKI PEM public keys in constant time over their decoded 32-byte raw key material.
    /// </summary>
    /// <param name="firstPem">First PEM public key.</param>
    /// <param name="secondPem">Second PEM public key.</param>
    /// <returns><see langword="true"/> when both inputs are valid Ed25519 SPKI keys with identical public bytes.</returns>
    public static bool PublicKeysEqual(byte[]? firstPem, byte[]? secondPem)
    {
        if (firstPem is not { Length: > 0 } || secondPem is not { Length: > 0 })
        {
            return false;
        }

        Span<byte> rawFirst = stackalloc byte[Ed25519Verifier.PublicKeySize];
        Span<byte> rawSecond = stackalloc byte[Ed25519Verifier.PublicKeySize];
        if (!Ed25519Verifier.TryParsePemPublicKey(firstPem, rawFirst, out _) ||
            !Ed25519Verifier.TryParsePemPublicKey(secondPem, rawSecond, out _))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(rawFirst, rawSecond);
    }

    /// <summary>
    /// Safely extracts the 16-hex-character <c>keyId</c> field from a detached Bridge JSON signature payload
    /// strictly for human-readable mismatch diagnostics.
    /// </summary>
    /// <param name="detachedSignatureBytes">Detached <c>manifest.json.sig</c> bytes.</param>
    /// <returns>Trimmed <c>keyId</c> value, or <see langword="null"/> if absent or unreadable.</returns>
    public static string? TryExtractDetachedKeyId(byte[]? detachedSignatureBytes)
    {
        if (detachedSignatureBytes is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(detachedSignatureBytes);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("keyId", out var idProp) &&
                idProp.ValueKind == JsonValueKind.String)
            {
                var value = idProp.GetString()?.Trim();
                return string.IsNullOrEmpty(value) ? null : value;
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    /// <summary>
    /// Loads distribution-bundled Ed25519 PEM pins from <c>&lt;clientRoot&gt;/Data/trusted-host-keys/*.pem</c>,
    /// refusing reparse points, oversized files, and malformed PEM payloads.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    /// <returns>Validated list of pinned distribution keys.</returns>
    public static IReadOnlyList<(string FilePath, string KeyId, byte[] PublicKeyPem)> LoadDistributionKeyPins(string clientRoot)
    {
        var fullRoot = Path.GetFullPath(clientRoot);
        var dataDir = Path.Combine(fullRoot, "Data");
        if (Directory.Exists(dataDir) && (File.GetAttributes(dataDir) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException($"Refusing symlinked Data directory for trusted host keys: '{dataDir}'.");
        }

        var keysDir = GetDistributionKeysDirectory(fullRoot);
        if (!Directory.Exists(keysDir))
        {
            return Array.Empty<(string FilePath, string KeyId, byte[] PublicKeyPem)>();
        }

        if ((File.GetAttributes(keysDir) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException($"Refusing symlinked distribution key pin directory: '{keysDir}'.");
        }

        var files = Directory.GetFiles(keysDir, "*.pem", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        var pins = new List<(string FilePath, string KeyId, byte[] PublicKeyPem)>(files.Length);
        foreach (var file in files)
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException($"Refusing symlinked distribution key pin file: '{file}'.");
            }

            var info = new FileInfo(file);
            if (info.Length > MaxPublicKeyFileBytes)
            {
                throw new InvalidOperationException($"Distribution key pin file '{file}' exceeds 64 KiB.");
            }

            var bytes = File.ReadAllBytes(file);
            if (!TryValidatePublicKeyPem(bytes, out var normalizedPem, out var keyId))
            {
                throw new InvalidOperationException($"Distribution key pin file '{file}' is not a valid Ed25519 SPKI PEM key.");
            }

            pins.Add((file, keyId, Encoding.UTF8.GetBytes(normalizedPem)));
        }

        return pins;
    }

    /// <summary>
    /// Loads the stored Ed25519 pin for <paramref name="manifestUri"/> from <c>trusted-host-keys.json</c>.
    /// Fails closed if the store is malformed, symlinked, or holds an invalid PEM entry.
    /// </summary>
    /// <param name="manifestUri">Absolute manifest URI.</param>
    /// <param name="pinDirectory">Optional override user-data directory.</param>
    /// <returns>Pinned PEM bytes, key identifier, and store file path; or <see langword="null"/> if not pinned yet.</returns>
    public static (byte[] PublicKeyPem, string KeyId, string FilePath)? LoadPinnedHostKey(
        Uri manifestUri,
        string? pinDirectory = null)
    {
        var originKey = NormalizeOriginKey(manifestUri);
        var path = GetPinFilePath(pinDirectory);

        lock (SyncRoot)
        {
            var doc = ReadStoreFailClosed(path);
            if (!doc.Hosts.TryGetValue(originKey, out var entry) || IsOfferedByTheServerOnly(entry))
            {
                return null;
            }

            var pemBytes = Encoding.UTF8.GetBytes(entry.PublicKeyPem ?? string.Empty);
            if (!TryValidatePublicKeyPem(pemBytes, out var normalizedPem, out var computedKeyId) ||
                (!string.IsNullOrWhiteSpace(entry.KeyId) &&
                 !string.Equals(entry.KeyId, computedKeyId, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"Pinned Ed25519 key entry for '{originKey}' in '{path}' is invalid or corrupted.");
            }

            return (Encoding.UTF8.GetBytes(normalizedPem), computedKeyId, path);
        }
    }

    /// <summary>
    /// Persists a verified Ed25519 public key pin in <c>trusted-host-keys.json</c> on first visit,
    /// or updates <c>lastVerifiedUtc</c> when matching an existing pin without ever auto-rotating.
    /// </summary>
    /// <param name="manifestUri">Absolute manifest URI.</param>
    /// <param name="publicKeyPem">Verified Ed25519 SPKI PEM key.</param>
    /// <param name="source">Origin metadata label (e.g. <c>server-profile</c>).</param>
    /// <param name="pinDirectory">Optional override user-data directory.</param>
    public static void SavePinIfAbsent(
        Uri manifestUri,
        byte[] publicKeyPem,
        string source = "server-profile",
        string? pinDirectory = null)
    {
        var originKey = NormalizeOriginKey(manifestUri);
        if (!TryValidatePublicKeyPem(publicKeyPem, out var normalizedPem, out var keyId))
        {
            throw new InvalidOperationException($"Cannot pin invalid Ed25519 SPKI PEM public key for '{originKey}'.");
        }

        var path = GetPinFilePath(pinDirectory);
        var normalizedBytes = Encoding.UTF8.GetBytes(normalizedPem);
        var now = DateTimeOffset.UtcNow;

        lock (SyncRoot)
        {
            var doc = ReadStoreFailClosed(path);
            if (doc.Hosts.TryGetValue(originKey, out var existing) && !IsOfferedByTheServerOnly(existing))
            {
                var existingBytes = Encoding.UTF8.GetBytes(existing.PublicKeyPem ?? string.Empty);
                if (!PublicKeysEqual(existingBytes, normalizedBytes))
                {
                    throw new InvalidOperationException(
                        $"Pinned Ed25519 key mismatch for '{originKey}' in '{path}'. Expected keyId '{existing.KeyId ?? "unknown"}', presented '{keyId}'. Refusing silent key rotation.");
                }

                existing.LastVerifiedUtc = now;
                WriteStoreAtomic(path, doc);
                return;
            }

            doc.Hosts[originKey] = new HostPinEntry
            {
                KeyId = keyId,
                PublicKeyPem = normalizedPem,
                FirstSeenUtc = now,
                LastVerifiedUtc = now,
                Source = string.IsNullOrWhiteSpace(source) ? "server-profile" : source.Trim(),
            };

            WriteStoreAtomic(path, doc);
        }
    }

    /// <summary>
    /// Updates <c>lastVerifiedUtc</c> on an existing pinned entry after successful signature verification.
    /// </summary>
    /// <param name="manifestUri">Absolute manifest URI.</param>
    /// <param name="pinDirectory">Optional override user-data directory.</param>
    public static void TouchLastVerifiedUtc(Uri manifestUri, string? pinDirectory = null)
    {
        var originKey = NormalizeOriginKey(manifestUri);
        var path = GetPinFilePath(pinDirectory);

        lock (SyncRoot)
        {
            var doc = ReadStoreFailClosed(path);
            if (!doc.Hosts.TryGetValue(originKey, out var existing))
            {
                return;
            }

            existing.LastVerifiedUtc = DateTimeOffset.UtcNow;
            WriteStoreAtomic(path, doc);
        }
    }

    // Earlier versions stored the key which a server offered at the first visit; it proves nothing.
    private static bool IsOfferedByTheServerOnly(HostPinEntry entry) => string.Equals(entry.Source, "tofu", StringComparison.OrdinalIgnoreCase);

    private static void WriteStoreAtomic(string path, PinStoreDocument doc)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException($"Refusing symlinked directory for trusted host key store: '{directory}'.");
            }
        }

        var tmpPath = path + ".tmp." + Guid.NewGuid().ToString("N")[..8];
        var json = JsonSerializer.Serialize(doc, JsonOptions);
        File.WriteAllText(tmpPath, json, Encoding.UTF8);
        File.Move(tmpPath, path, overwrite: true);
    }

    private static PinStoreDocument ReadStoreFailClosed(string path)
    {
        if (!File.Exists(path))
        {
            return new PinStoreDocument();
        }

        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException($"Refusing symlinked trusted host key store: '{path}'.");
        }

        PinStoreDocument? doc;
        try
        {
            var raw = File.ReadAllText(path, Encoding.UTF8);
            doc = JsonSerializer.Deserialize<PinStoreDocument>(raw, JsonOptions);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Trusted host key store '{path}' is corrupted or unreadable.", exception);
        }

        if (doc is null || doc.SchemaVersion != StoreSchemaVersion || doc.Hosts is null)
        {
            throw new InvalidOperationException($"Trusted host key store '{path}' has an invalid schema.");
        }

        doc.Hosts = new Dictionary<string, HostPinEntry>(doc.Hosts, StringComparer.OrdinalIgnoreCase);
        return doc;
    }

    private sealed class PinStoreDocument
    {
        public int SchemaVersion { get; set; } = StoreSchemaVersion;

        public Dictionary<string, HostPinEntry> Hosts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class HostPinEntry
    {
        public string? KeyId { get; set; }

        public string? PublicKeyPem { get; set; }

        public DateTimeOffset FirstSeenUtc { get; set; }

        public DateTimeOffset LastVerifiedUtc { get; set; }

        public string? Source { get; set; }
    }
}
