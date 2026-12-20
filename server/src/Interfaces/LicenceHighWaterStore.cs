// <copyright file="LicenceHighWaterStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

/// <summary>
/// Persists monotonic Hub-verified time (<c>lastHubUtc</c>) and durable withdrawal/legacy-retirement flags
/// strictly for <b>paid licences</b> outside <c>save/developer-hub.json</c> (1.0.9 Task L3).
/// Free hosts (no licence) never read or write this store.
/// <list type="bullet">
///   <item><description>Windows: DPAPI (<c>DataProtectionScope.LocalMachine</c>) under <c>%ProgramData%\HNMO\licence-hw</c>.</description></item>
///   <item><description>Linux/macOS: mode-<c>0600</c> HMAC-SHA256 tied to OS machine id + non-machine-derivable secret (<c>HNMO_LICENCE_HW_SECRET</c>, <c>$CREDENTIALS_DIRECTORY/hnmo-hw-secret</c>, or <c>.hw.key</c> in the state directory, never <c>/tmp</c> or <c>/var/tmp</c>).</description></item>
/// </list>
/// </summary>
public static class LicenceHighWaterStore
{
    private const int CurrentVersion = 1;
    private const int MinSecretLength = 16;
    private const string Domain = "HNMO-LICENCE-HW-V1";
    private const string SystemStoreDirectory = "/var/lib/hnmo/licence-hw";
    private const string LeafDirectoryName = "licence-hw";
    private const string SecretEnvironmentVariable = "HNMO_LICENCE_HW_SECRET";
    private const string CredentialFileName = "hnmo-hw-secret";
    private const string SecretKeyFileName = ".hw.key";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly Lock Sync = new();

    /// <summary>Gets or sets an isolated store directory override for unit tests.</summary>
    internal static string? StoreDirectoryOverrideForTests { get; set; }

    /// <summary>Gets or sets a Unix secret override delegate for deterministic tests.</summary>
    internal static Func<byte[]?>? UnixSecretOverrideForTests { get; set; }

    /// <summary>Gets or sets whether unit tests should force the Unix HMAC format even on Windows.</summary>
    internal static bool ForceUnixFormatForTests { get; set; }

    /// <summary>Persisted monotonic Hub clock and durable entitlement-state snapshot for a paid licence.</summary>
    /// <param name="Version">Record schema version (<c>1</c>).</param>
    /// <param name="LicenceId">Paid licence identifier.</param>
    /// <param name="MachineId">Canonical lowercase machine identifier.</param>
    /// <param name="LastHubUtc">Highest cryptographically verified Hub UTC timestamp.</param>
    /// <param name="WithdrawnExtras"><c>true</c> when the Hub withdrew paid extras (server falls back to Free 10 + all features).</param>
    /// <param name="LegacyRetired"><c>true</c> when the Hub permanently retired this licence's legacy computer-name binding.</param>
    /// <param name="LastRevision">Highest verified licence/lease revision.</param>
    public sealed record LicenceHighWaterRecord(
        int Version,
        string LicenceId,
        string MachineId,
        DateTimeOffset LastHubUtc,
        bool WithdrawnExtras,
        bool LegacyRetired,
        long LastRevision);

    /// <summary>Outcome of reading a paid licence's high-water record.</summary>
    /// <param name="Exists">Whether a record file exists on disk.</param>
    /// <param name="IsValid">Whether the record verified cryptographically and matched the requested key.</param>
    /// <param name="IsTampered">Whether a record exists but failed verification or integrity checks.</param>
    /// <param name="Record">Verified record when <paramref name="IsValid"/> is <see langword="true"/>.</param>
    public sealed record LicenceHighWaterReadResult(
        bool Exists,
        bool IsValid,
        bool IsTampered,
        LicenceHighWaterRecord? Record);

    /// <summary>Reads and verifies the high-water record for a paid licence without creating keys or files.</summary>
    /// <param name="licenceId">Paid licence identifier.</param>
    /// <param name="machineId">Canonical machine identifier.</param>
    /// <returns>Verification outcome (missing, valid, or tampered).</returns>
    public static LicenceHighWaterReadResult Read(string licenceId, string machineId)
    {
        if (string.IsNullOrWhiteSpace(licenceId) || string.IsNullOrWhiteSpace(machineId))
        {
            return new LicenceHighWaterReadResult(false, false, false, null);
        }

        var normalizedLicence = licenceId.Trim();
        var normalizedMachine = machineId.Trim().ToLowerInvariant();
        var storeDir = ResolveStoreDirectoryForRead(normalizedLicence, normalizedMachine);
        if (storeDir is null)
        {
            return new LicenceHighWaterReadResult(false, false, false, null);
        }

        var filePath = ResolveRecordPath(storeDir, normalizedLicence, normalizedMachine);
        var useUnix = ForceUnixFormatForTests || !OperatingSystem.IsWindows();

        lock (Sync)
        {
            var isSymlink = UnixStatePathGuard.IsSymlink(filePath);
            if (!isSymlink && !File.Exists(filePath))
            {
                return new LicenceHighWaterReadResult(false, false, false, null);
            }

            if (isSymlink)
            {
                return new LicenceHighWaterReadResult(true, false, true, null);
            }

            var entropy = TryBuildEntropy(storeDir, normalizedLicence, normalizedMachine, useUnix, allowCreateSecret: false);
            if (entropy is null || !TryReadVerifiedRecord(filePath, entropy, useUnix, out var record) || record is null)
            {
                return new LicenceHighWaterReadResult(true, false, true, null);
            }

            if (!string.Equals(record.LicenceId, normalizedLicence, StringComparison.Ordinal)
                || !string.Equals(record.MachineId, normalizedMachine, StringComparison.OrdinalIgnoreCase))
            {
                return new LicenceHighWaterReadResult(true, false, true, null);
            }

            return new LicenceHighWaterReadResult(true, true, false, record);
        }
    }

    /// <summary>
    /// Monotonically advances the stored Hub UTC high-water timestamp (and latches <paramref name="withdrawnExtras"/> /
    /// <paramref name="legacyRetired"/> flags) strictly from a cryptographically verified Hub heartbeat lease.
    /// </summary>
    /// <param name="licenceId">Paid licence identifier.</param>
    /// <param name="machineId">Canonical machine identifier.</param>
    /// <param name="hubUtc">Verified Hub UTC timestamp from the signed lease.</param>
    /// <param name="withdrawnExtras">Verified <c>withdrawnExtras</c> claim.</param>
    /// <param name="legacyRetired">Verified <c>legacyRetired</c> claim.</param>
    /// <param name="revision">Verified monotonic revision.</param>
    /// <returns><see langword="true"/> if persisted cleanly; otherwise <see langword="false"/>.</returns>
    public static bool TryAdvance(
        string licenceId,
        string machineId,
        DateTimeOffset hubUtc,
        bool withdrawnExtras = false,
        bool legacyRetired = false,
        long revision = 0)
    {
        if (string.IsNullOrWhiteSpace(licenceId) || string.IsNullOrWhiteSpace(machineId))
        {
            return false;
        }

        var normalizedLicence = licenceId.Trim();
        var normalizedMachine = machineId.Trim().ToLowerInvariant();
        var useUnix = ForceUnixFormatForTests || !OperatingSystem.IsWindows();
        var utc = hubUtc.ToUniversalTime();

        lock (Sync)
        {
            var readDir = ResolveStoreDirectoryForRead(normalizedLicence, normalizedMachine);
            string? storeDir = null;
            if (readDir is not null)
            {
                var candidatePath = ResolveRecordPath(readDir, normalizedLicence, normalizedMachine);
                if (UnixStatePathGuard.IsSymlink(candidatePath))
                {
                    return false;
                }

                if (File.Exists(candidatePath))
                {
                    storeDir = readDir;
                }
            }

            storeDir ??= ResolveStoreDirectoryForWrite();
            if (storeDir is null)
            {
                return false;
            }

            var filePath = ResolveRecordPath(storeDir, normalizedLicence, normalizedMachine);
            if (UnixStatePathGuard.IsSymlink(filePath))
            {
                return false;
            }

            var existingExists = File.Exists(filePath);
            var entropy = TryBuildEntropy(storeDir, normalizedLicence, normalizedMachine, useUnix, allowCreateSecret: !existingExists);
            if (entropy is null)
            {
                return false;
            }

            LicenceHighWaterRecord? current = null;
            if (existingExists && (!TryReadVerifiedRecord(filePath, entropy, useUnix, out current) || current is null))
            {
                // Do not let a corrupt/tampered record silently reset high-water time downwards.
                return false;
            }

            var nextHubUtc = current is not null && current.LastHubUtc > utc ? current.LastHubUtc : utc;
            var nextWithdrawn = current is null
                ? withdrawnExtras
                : withdrawnExtras
                    ? true
                    : current.WithdrawnExtras && !(revision > current.LastRevision && utc >= current.LastHubUtc.ToUniversalTime());
            var nextLegacyRetired = (current?.LegacyRetired ?? false) || legacyRetired;
            var nextRevision = current is not null && current.LastRevision > revision ? current.LastRevision : revision;

            var updated = new LicenceHighWaterRecord(
                CurrentVersion,
                normalizedLicence,
                normalizedMachine,
                nextHubUtc,
                nextWithdrawn,
                nextLegacyRetired,
                nextRevision);

            return TryWriteRecord(storeDir, filePath, entropy, useUnix, updated);
        }
    }

    /// <summary>
    /// Checks whether <paramref name="nowUtc"/> falls inside the allowed offline grace window anchored to
    /// <see cref="LicenceHighWaterRecord.LastHubUtc"/> without excessive backward clock movement.
    /// </summary>
    /// <param name="record">Verified high-water record.</param>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <param name="gracePeriod">Offline grace period (7 days).</param>
    /// <param name="maxBackwardSkew">Maximum tolerated backward clock skew (5 minutes).</param>
    /// <param name="reason">Short machine-readable reason when returning <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when within grace; <see langword="false"/> on rollback or expiry.</returns>
    public static bool CheckWithinGrace(
        LicenceHighWaterRecord record,
        DateTimeOffset nowUtc,
        TimeSpan gracePeriod,
        TimeSpan maxBackwardSkew,
        out string reason)
    {
        var now = nowUtc.ToUniversalTime();
        var last = record.LastHubUtc.ToUniversalTime();
        if (now + maxBackwardSkew < last)
        {
            reason = "clock-rollback";
            return false;
        }

        if (now >= last + gracePeriod)
        {
            reason = "grace-expired";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    private static string? ResolveStoreDirectoryForRead(string licenceId, string normalizedMachineId)
    {
        if (!string.IsNullOrWhiteSpace(StoreDirectoryOverrideForTests))
        {
            return StoreDirectoryOverrideForTests;
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HNMO", LeafDirectoryName);
        }

        return UnixStatePathGuard.ResolveStoreDirectoryForRead(
            SystemStoreDirectory,
            LeafDirectoryName,
            dir => ResolveRecordPath(dir, licenceId, normalizedMachineId));
    }

    private static string? ResolveStoreDirectoryForWrite()
    {
        if (!string.IsNullOrWhiteSpace(StoreDirectoryOverrideForTests))
        {
            return StoreDirectoryOverrideForTests;
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HNMO", LeafDirectoryName);
        }

        return UnixStatePathGuard.ResolveStoreDirectoryForWrite(SystemStoreDirectory, LeafDirectoryName);
    }

    private static string ResolveRecordPath(string storeDir, string licenceId, string normalizedMachineId)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{normalizedMachineId}|{licenceId}")))[..24];
        var ext = ForceUnixFormatForTests || !OperatingSystem.IsWindows() ? ".json" : ".bin";
        return Path.Combine(storeDir, $"{hash}{ext}");
    }

    private static byte[]? TryBuildEntropy(string storeDir, string licenceId, string normalizedMachineId, bool useUnix, bool allowCreateSecret)
    {
        var prefix = Encoding.UTF8.GetBytes($"{Domain}|{normalizedMachineId}|{licenceId}");
        if (!useUnix)
        {
            return SHA256.HashData(prefix);
        }

        var secret = UnixSecretOverrideForTests is not null
            ? UnixSecretOverrideForTests()
            : GrandfatherSealStore.TryLoadOrCreateUnixSecret(storeDir, SecretEnvironmentVariable, CredentialFileName, SecretKeyFileName, allowCreateSecret);
        if (secret is null || secret.Length < MinSecretLength)
        {
            if (secret is { Length: > 0 })
            {
                CryptographicOperations.ZeroMemory(secret);
            }

            return null;
        }

        try
        {
            var combined = new byte[prefix.Length + 1 + secret.Length];
            try
            {
                prefix.CopyTo(combined, 0);
                combined[prefix.Length] = (byte)'|';
                secret.CopyTo(combined, prefix.Length + 1);
                return SHA256.HashData(combined);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(combined);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private static bool TryReadVerifiedRecord(string filePath, byte[] entropy, bool useUnix, out LicenceHighWaterRecord? record)
    {
        record = null;
        try
        {
            if (UnixStatePathGuard.IsSymlink(filePath))
            {
                return false;
            }

            if (!useUnix && OperatingSystem.IsWindows())
            {
                var protectedBytes = File.ReadAllBytes(filePath);
                var plainBytes = ProtectedData.Unprotect(protectedBytes, entropy, DataProtectionScope.LocalMachine);
                record = JsonSerializer.Deserialize<LicenceHighWaterRecord>(plainBytes, JsonOptions);
                return record is { Version: CurrentVersion };
            }

            var wrapper = JsonSerializer.Deserialize<UnixHighWaterWrapper>(File.ReadAllText(filePath), JsonOptions);
            if (wrapper is null || string.IsNullOrWhiteSpace(wrapper.PayloadBase64) || string.IsNullOrWhiteSpace(wrapper.HmacHex))
            {
                return false;
            }

            var payloadBytes = Convert.FromBase64String(wrapper.PayloadBase64);
            var expectedMac = HMACSHA256.HashData(entropy, payloadBytes);
            var providedMac = Convert.FromHexString(wrapper.HmacHex);
            if (!CryptographicOperations.FixedTimeEquals(expectedMac, providedMac))
            {
                return false;
            }

            record = JsonSerializer.Deserialize<LicenceHighWaterRecord>(payloadBytes, JsonOptions);
            return record is { Version: CurrentVersion };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or FormatException)
        {
            return false;
        }
    }

    private static bool TryWriteRecord(string storeDir, string filePath, byte[] entropy, bool useUnix, LicenceHighWaterRecord record)
    {
        var tmpPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        var moved = false;
        try
        {
            UnixStatePathGuard.EnsureDirectory0700(storeDir);
            var plainBytes = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);

            if (!useUnix && OperatingSystem.IsWindows())
            {
                var protectedBytes = ProtectedData.Protect(plainBytes, entropy, DataProtectionScope.LocalMachine);
                using var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                fs.Write(protectedBytes);
            }
            else
            {
                var wrapper = new UnixHighWaterWrapper
                {
                    PayloadBase64 = Convert.ToBase64String(plainBytes),
                    HmacHex = Convert.ToHexStringLower(HMACSHA256.HashData(entropy, plainBytes)),
                };
                var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(wrapper, JsonOptions);
                if (OperatingSystem.IsWindows())
                {
                    using var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    fs.Write(jsonBytes);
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
                    fs.Write(jsonBytes);
                }
            }

            File.Move(tmpPath, filePath, overwrite: true);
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

    private sealed class UnixHighWaterWrapper
    {
        public string PayloadBase64 { get; set; } = string.Empty;

        public string HmacHex { get; set; } = string.Empty;
    }
}
