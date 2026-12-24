// <copyright file="LicenceBeatKeyStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

/// <summary>
/// Persists the per-install Ed25519 keypair used solely to sign paid-licence
/// <c>POST /api/licence-heartbeat</c> proof envelopes (TOFU-pinned by the Hub per <c>(licenceId, machine)</c>).
/// <list type="bullet">
///   <item><description>Windows: DPAPI (<c>DataProtectionScope.LocalMachine</c>) under <c>%ProgramData%\HNMO\licence-beat</c>.</description></item>
///   <item><description>Linux/macOS: mode-<c>0600</c> raw seed file under <c>/var/lib/hnmo/licence-beat</c> (or safe XDG state fallback, never <c>/tmp</c> or <c>/var/tmp</c>).</description></item>
/// </list>
/// </summary>
public static class LicenceBeatKeyStore
{
    private const string Domain = "HNMO-LICENCE-BEAT-KEY-V1";
    private const string SystemStoreDirectory = "/var/lib/hnmo/licence-beat";
    private const string LeafDirectoryName = "licence-beat";
    private static readonly int SeedSize = Ed25519PrivateKeyParameters.KeySize;

    // SubjectPublicKeyInfo ASN.1 DER prefix for OID 1.3.101.112 (Ed25519), no parameters (RFC 8410).
    private static readonly byte[] Ed25519SpkiPrefix =
    [
        0x30, 0x2A, 0x30, 0x05, 0x06, 0x03, 0x2B, 0x65, 0x70, 0x03, 0x21, 0x00,
    ];

    private static readonly Lock Sync = new();

    /// <summary>Gets or sets an isolated store directory override for unit tests.</summary>
    internal static string? StoreDirectoryOverrideForTests { get; set; }

    /// <summary>Signs <paramref name="message"/> with this machine's persisted Ed25519 proof key, creating it once if absent.</summary>
    /// <param name="machineId">Canonical machine identifier.</param>
    /// <param name="message">Canonical proof message bytes.</param>
    /// <returns>Base64 SPKI DER public key and Base64 64-byte Ed25519 signature, or <see langword="null"/> if key storage is unavailable.</returns>
    public static (string PubKeySpkiBase64, string SignatureBase64)? SignProof(string machineId, ReadOnlySpan<byte> message)
    {
        if (string.IsNullOrWhiteSpace(machineId))
        {
            return null;
        }

        var seed = TryGetOrCreateSeed(machineId.Trim().ToLowerInvariant());
        if (seed is null)
        {
            return null;
        }

        try
        {
            var pubSpki = ExportSpkiBase64(seed);
            var sig = SignBase64(message, seed);
            return (pubSpki, sig);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    /// <summary>Gets (creating if absent) the Base64-encoded RFC 8410 SPKI DER public key for <paramref name="machineId"/>.</summary>
    /// <param name="machineId">Canonical machine identifier.</param>
    /// <returns>Base64 SPKI DER public key, or <see langword="null"/> if key storage is unavailable.</returns>
    public static string? GetOrCreatePublicKeySpkiBase64(string machineId)
    {
        if (string.IsNullOrWhiteSpace(machineId))
        {
            return null;
        }

        var seed = TryGetOrCreateSeed(machineId.Trim().ToLowerInvariant());
        if (seed is null)
        {
            return null;
        }

        try
        {
            return ExportSpkiBase64(seed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    private static string ExportSpkiBase64(byte[] seed)
    {
        var privateKey = new Ed25519PrivateKeyParameters(seed, 0);
        var publicKey = privateKey.GeneratePublicKey();
        var spki = new byte[Ed25519SpkiPrefix.Length + Ed25519PublicKeyParameters.KeySize];
        Ed25519SpkiPrefix.CopyTo(spki, 0);
        publicKey.Encode(spki, Ed25519SpkiPrefix.Length);
        return Convert.ToBase64String(spki);
    }

    private static string SignBase64(ReadOnlySpan<byte> message, byte[] seed)
    {
        var privateKey = new Ed25519PrivateKeyParameters(seed, 0);
        var signer = new Ed25519Signer();
        signer.Init(true, privateKey);
        var messageBytes = message.ToArray();
        signer.BlockUpdate(messageBytes, 0, messageBytes.Length);
        return Convert.ToBase64String(signer.GenerateSignature());
    }

    private static byte[]? TryGetOrCreateSeed(string normalizedMachineId)
    {
        var entropy = BuildEntropy(normalizedMachineId);

        lock (Sync)
        {
            var directories = ResolveStoreDirectories();
            var damaged = new HashSet<string>();
            foreach (var directory in directories)
            {
                var path = ResolveKeyPath(directory, normalizedMachineId);
                if (UnixStatePathGuard.IsSymlink(path) || !File.Exists(path))
                {
                    continue;
                }

                if (TryReadSeed(path, entropy, out var isDamaged, out var isBusy) is { } existing)
                {
                    return existing;
                }

                if (isBusy)
                {
                    // Held for a moment by another program: the key is there, so no other one is made; the next heartbeat asks again.
                    return null;
                }

                if (isDamaged)
                {
                    damaged.Add(path);
                }
            }

            foreach (var directory in directories)
            {
                var path = ResolveKeyPath(directory, normalizedMachineId);
                if (UnixStatePathGuard.IsSymlink(path))
                {
                    continue;
                }

                var seed = new byte[SeedSize];
                RandomNumberGenerator.Fill(seed);
                if (TryWriteSeed(path, entropy, seed, overwrite: damaged.Contains(path)))
                {
                    return seed;
                }

                CryptographicOperations.ZeroMemory(seed);

                // Another program of the folder may have made it first.
                if (File.Exists(path) && TryReadSeed(path, entropy, out _, out _) is { } raced)
                {
                    return raced;
                }
            }

            return null;
        }
    }

    private static IReadOnlyList<string> ResolveStoreDirectories()
        => string.IsNullOrWhiteSpace(StoreDirectoryOverrideForTests)
            ? UnixStatePathGuard.CandidateDirectories(SystemStoreDirectory, LeafDirectoryName)
            : [StoreDirectoryOverrideForTests];

    private static string ResolveKeyPath(string storeDir, string normalizedMachineId)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedMachineId)))[..24];
        var ext = OperatingSystem.IsWindows() ? ".bin" : ".key";
        return Path.Combine(storeDir, $"{hash}{ext}");
    }

    private static byte[] BuildEntropy(string normalizedMachineId)
        => SHA256.HashData(Encoding.UTF8.GetBytes($"{Domain}|{normalizedMachineId}"));

    private static byte[]? TryReadSeed(string filePath, byte[] entropy, out bool isDamaged, out bool isBusy)
    {
        (isDamaged, isBusy) = (false, false);
        byte[] raw;
        try
        {
            if (!UnixStatePathGuard.TryRestrictSecretFile(filePath))
            {
                return null;
            }

            raw = File.ReadAllBytes(filePath);
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (IOException)
        {
            isBusy = true;
            return null;
        }

        var seed = raw;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                seed = ProtectedData.Unprotect(raw, entropy, DataProtectionScope.LocalMachine);
            }
            catch (CryptographicException)
            {
                isDamaged = true;
                return null;
            }
        }

        if (seed.Length == SeedSize && seed.AsSpan().ContainsAnyExcept((byte)0))
        {
            return seed;
        }

        CryptographicOperations.ZeroMemory(seed);
        isDamaged = true;
        return null;
    }

    private static bool TryWriteSeed(string filePath, byte[] entropy, byte[] seed, bool overwrite)
    {
        try
        {
            var content = OperatingSystem.IsWindows()
                ? ProtectedData.Protect(seed, entropy, DataProtectionScope.LocalMachine)
                : seed;
            return UnixStatePathGuard.TryWriteFile(filePath, content, overwrite);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
