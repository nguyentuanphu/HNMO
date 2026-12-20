// <copyright file="LicenceBeatKeyStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.Security.Core;

/// <summary>
/// Persists the per-install Ed25519 keypair used solely to sign paid-licence
/// <c>POST /api/licence-heartbeat</c> proof envelopes (TOFU-pinned by the Hub per <c>(licenceId, machine)</c>).
/// <list type="bullet">
///   <item><description>Windows: DPAPI (<c>DataProtectionScope.LocalMachine</c>) under <c>%ProgramData%\HNMO\licence-beat</c>.</description></item>
///   <item><description>Linux/macOS: mode-<c>0600</c> raw seed file under <c>/var/lib/hnmo/licence-beat</c> (or XDG state fallback, never <c>/tmp</c>).</description></item>
/// </list>
/// </summary>
public static class LicenceBeatKeyStore
{
    private const string Domain = "HNMO-LICENCE-BEAT-KEY-V1";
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
            var pubSpki = ManagedEd25519Signer.ExportSpkiBase64(seed);
            var sig = ManagedEd25519Signer.SignBase64(message, seed);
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
            return ManagedEd25519Signer.ExportSpkiBase64(seed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    private static byte[]? TryGetOrCreateSeed(string normalizedMachineId)
    {
        var storeDir = ResolveStoreDirectory();
        var filePath = ResolveKeyPath(storeDir, normalizedMachineId);
        var entropy = BuildEntropy(normalizedMachineId);

        lock (Sync)
        {
            if (File.Exists(filePath))
            {
                return TryReadSeed(filePath, entropy);
            }

            var seed = ManagedEd25519Signer.GenerateSeed();
            if (TryWriteSeedOnce(storeDir, filePath, entropy, seed))
            {
                return seed;
            }

            CryptographicOperations.ZeroMemory(seed);
            return File.Exists(filePath) ? TryReadSeed(filePath, entropy) : null;
        }
    }

    private static string ResolveStoreDirectory()
    {
        if (!string.IsNullOrWhiteSpace(StoreDirectoryOverrideForTests))
        {
            return StoreDirectoryOverrideForTests;
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HNMO", "licence-beat");
        }

        const string systemDir = "/var/lib/hnmo/licence-beat";
        try
        {
            Directory.CreateDirectory(systemDir);
            return systemDir;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
            var baseDir = !string.IsNullOrWhiteSpace(xdg)
                ? xdg
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
            return Path.Combine(baseDir, "hnmo", "licence-beat");
        }
    }

    private static string ResolveKeyPath(string storeDir, string normalizedMachineId)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedMachineId)))[..24];
        var ext = OperatingSystem.IsWindows() ? ".bin" : ".key";
        return Path.Combine(storeDir, $"{hash}{ext}");
    }

    private static byte[] BuildEntropy(string normalizedMachineId)
        => SHA256.HashData(Encoding.UTF8.GetBytes($"{Domain}|{normalizedMachineId}"));

    private static byte[]? TryReadSeed(string filePath, byte[] entropy)
    {
        try
        {
            var raw = File.ReadAllBytes(filePath);
            if (OperatingSystem.IsWindows())
            {
                var seed = ProtectedData.Unprotect(raw, entropy, DataProtectionScope.LocalMachine);
                if (seed.Length == ManagedEd25519Signer.SeedSize)
                {
                    return seed;
                }

                CryptographicOperations.ZeroMemory(seed);
                return null;
            }

            if (raw.Length == ManagedEd25519Signer.SeedSize)
            {
                return raw;
            }

            CryptographicOperations.ZeroMemory(raw);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }

    private static bool TryWriteSeedOnce(string storeDir, string filePath, byte[] entropy, byte[] seed)
    {
        var tmpPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        var moved = false;
        try
        {
            Directory.CreateDirectory(storeDir);
            if (OperatingSystem.IsWindows())
            {
                var protectedBytes = ProtectedData.Protect(seed, entropy, DataProtectionScope.LocalMachine);
                using var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                fs.Write(protectedBytes);
            }
            else
            {
                var opts = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                };
                using var fs = new FileStream(tmpPath, opts);
                fs.Write(seed);
            }

            File.Move(tmpPath, filePath, overwrite: false);
            moved = true;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return false;
        }
        finally
        {
            if (!moved)
            {
                try
                {
                    if (File.Exists(tmpPath))
                    {
                        File.Delete(tmpPath);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
