// <copyright file="LicenceHighWaterStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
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
    private static readonly TimeSpan ReadCacheLifetime = TimeSpan.FromSeconds(15);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly Lock Sync = new();
    private static readonly Dictionary<(string LicenceId, string MachineId), (long ReadAt, LicenceHighWaterReadResult Result)> ReadCache = [];

    private enum RecordState
    {
        /// <summary>No record in this directory.</summary>
        Missing,

        /// <summary>A record that verified.</summary>
        Valid,

        /// <summary>A file that can't be read or isn't a whole record (disk error, permissions, power cut, lost secret).</summary>
        Unreadable,

        /// <summary>A whole record that isn't this program's or isn't this licence's.</summary>
        Tampered,
    }

    /// <summary>Gets or sets an isolated store directory override for unit tests.</summary>
    internal static string? StoreDirectoryOverrideForTests { get; set; }

    /// <summary>Gets or sets the candidate directories for unit tests (first machine-wide, then per user).</summary>
    internal static IReadOnlyList<string>? CandidateDirectoriesOverrideForTests { get; set; }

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
    /// <param name="LastLocalUtc">This computer's own time when <paramref name="LastHubUtc"/> was received; how wrong its clock is doesn't matter then.</param>
    public sealed record LicenceHighWaterRecord(
        int Version,
        string LicenceId,
        string MachineId,
        DateTimeOffset LastHubUtc,
        bool WithdrawnExtras,
        bool LegacyRetired,
        long LastRevision,
        DateTimeOffset? LastLocalUtc = null);

    /// <summary>Outcome of reading a paid licence's high-water record.</summary>
    /// <param name="Exists">Whether a record file exists on disk.</param>
    /// <param name="IsValid">Whether the record verified cryptographically and matched the requested key.</param>
    /// <param name="IsTampered">Whether a whole record exists but failed verification. A file that can't be read at all is neither valid nor tampered.</param>
    /// <param name="Record">Verified record when <paramref name="IsValid"/> is <see langword="true"/>.</param>
    public sealed record LicenceHighWaterReadResult(
        bool Exists,
        bool IsValid,
        bool IsTampered,
        LicenceHighWaterRecord? Record);

    /// <summary>Reads and verifies the high-water record for a paid licence without creating keys or files.</summary>
    /// <param name="licenceId">Paid licence identifier.</param>
    /// <param name="machineId">Canonical machine identifier.</param>
    /// <returns>Verification outcome (missing, valid, unreadable or tampered).</returns>
    public static LicenceHighWaterReadResult Read(string licenceId, string machineId)
    {
        if (string.IsNullOrWhiteSpace(licenceId) || string.IsNullOrWhiteSpace(machineId))
        {
            return new LicenceHighWaterReadResult(false, false, false, null);
        }

        lock (Sync)
        {
            return ReadCore(licenceId.Trim(), machineId.Trim().ToLowerInvariant());
        }
    }

    /// <summary>
    /// Like <see cref="Read"/>, but answers from memory for up to 15 seconds: the player limit is asked for at every login and by
    /// every status page. A heartbeat of this program is seen at once, one of another program of the folder within that time.
    /// </summary>
    /// <param name="licenceId">Paid licence identifier.</param>
    /// <param name="machineId">Canonical machine identifier.</param>
    /// <returns>Verification outcome (missing, valid, unreadable or tampered).</returns>
    public static LicenceHighWaterReadResult ReadCached(string licenceId, string machineId)
    {
        if (string.IsNullOrWhiteSpace(licenceId) || string.IsNullOrWhiteSpace(machineId))
        {
            return new LicenceHighWaterReadResult(false, false, false, null);
        }

        var key = (licenceId.Trim(), machineId.Trim().ToLowerInvariant());
        lock (Sync)
        {
            var tick = Environment.TickCount64;
            if (ReadCache.TryGetValue(key, out var cached) && tick - cached.ReadAt < ReadCacheLifetime.TotalMilliseconds)
            {
                return cached.Result;
            }

            var result = ReadCore(key.Item1, key.Item2);
            ReadCache[key] = (tick, result);
            return result;
        }
    }

    /// <summary>Makes the next <see cref="ReadCached"/> read the disk again.</summary>
    public static void ClearReadCache()
    {
        lock (Sync)
        {
            ReadCache.Clear();
        }
    }

    /// <summary>
    /// Monotonically advances the stored Hub UTC high-water timestamp (and latches <paramref name="withdrawnExtras"/> /
    /// <paramref name="legacyRetired"/> flags). Only for the values of a lease whose signature was verified: that is why a record
    /// which can't be read any more is replaced instead of staying in the way for good.
    /// </summary>
    /// <param name="licenceId">Paid licence identifier.</param>
    /// <param name="machineId">Canonical machine identifier.</param>
    /// <param name="hubUtc">Verified Hub UTC timestamp from the signed lease.</param>
    /// <param name="withdrawnExtras">Verified <c>withdrawnExtras</c> claim.</param>
    /// <param name="legacyRetired">Verified <c>legacyRetired</c> claim.</param>
    /// <param name="revision">Verified monotonic revision.</param>
    /// <param name="localUtc">This computer's time when the lease arrived.</param>
    /// <returns><see langword="true"/> if persisted cleanly; otherwise <see langword="false"/>.</returns>
    public static bool TryAdvance(
        string licenceId,
        string machineId,
        DateTimeOffset hubUtc,
        bool withdrawnExtras = false,
        bool legacyRetired = false,
        long revision = 0,
        DateTimeOffset? localUtc = null)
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
            ReadCache.Clear();
            var current = ReadCore(normalizedLicence, normalizedMachine).Record;
            var isNewer = current is null || utc >= current.LastHubUtc.ToUniversalTime();
            var updated = new LicenceHighWaterRecord(
                CurrentVersion,
                normalizedLicence,
                normalizedMachine,
                isNewer ? utc : current!.LastHubUtc,
                withdrawnExtras || (current is { WithdrawnExtras: true } && !(revision > current.LastRevision && isNewer)),
                (current?.LegacyRetired ?? false) || legacyRetired,
                Math.Max(revision, current?.LastRevision ?? revision),
                isNewer ? localUtc?.ToUniversalTime() : current!.LastLocalUtc);

            foreach (var storeDir in ResolveStoreDirectories())
            {
                var filePath = ResolveRecordPath(storeDir, normalizedLicence, normalizedMachine);
                if (UnixStatePathGuard.IsSymlink(filePath))
                {
                    continue;
                }

                var entropy = TryBuildEntropy(storeDir, normalizedLicence, normalizedMachine, useUnix, createSecret: true);
                if (entropy is not null && TryWriteRecord(filePath, entropy, useUnix, updated))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Checks whether <paramref name="nowUtc"/> falls inside the offline grace window since the last verified hub answer.
    /// The time passed is measured on this computer's own clock (<see cref="LicenceHighWaterRecord.LastLocalUtc"/>), so a clock
    /// that is simply wrong neither ends the grace early nor makes it longer. A clock that is behind the stored time counts as
    /// no time passed.
    /// </summary>
    /// <param name="record">Verified high-water record.</param>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <param name="gracePeriod">Offline grace period.</param>
    /// <returns><see langword="true"/> when within grace; <see langword="false"/> once it is over.</returns>
    public static bool CheckWithinGrace(LicenceHighWaterRecord record, DateTimeOffset nowUtc, TimeSpan gracePeriod)
    {
        var now = nowUtc.ToUniversalTime();
        var since = record.LastLocalUtc is { } local && now >= local.ToUniversalTime() ? local.ToUniversalTime() : record.LastHubUtc.ToUniversalTime();
        return now - since < gracePeriod;
    }

    private static LicenceHighWaterReadResult ReadCore(string licenceId, string machineId)
    {
        var useUnix = ForceUnixFormatForTests || !OperatingSystem.IsWindows();
        var (exists, tampered) = (false, false);
        LicenceHighWaterRecord? best = null;
        foreach (var storeDir in ResolveStoreDirectories())
        {
            var (state, record) = Inspect(storeDir, licenceId, machineId, useUnix);
            exists |= state != RecordState.Missing;
            tampered |= state == RecordState.Tampered;
            if (record is not null
                && (best is null
                    || record.LastHubUtc > best.LastHubUtc
                    || (record.LastHubUtc == best.LastHubUtc && record.LastRevision > best.LastRevision)))
            {
                best = record with { LegacyRetired = record.LegacyRetired || best?.LegacyRetired == true };
            }
            else if (record is { LegacyRetired: true } && best is not null)
            {
                best = best with { LegacyRetired = true };
            }
        }

        return best is not null
            ? new LicenceHighWaterReadResult(true, true, false, best)
            : new LicenceHighWaterReadResult(exists, false, tampered, null);
    }

    private static (RecordState State, LicenceHighWaterRecord? Record) Inspect(string storeDir, string licenceId, string machineId, bool useUnix)
    {
        var filePath = ResolveRecordPath(storeDir, licenceId, machineId);
        if (UnixStatePathGuard.IsSymlink(filePath))
        {
            return (RecordState.Tampered, null);
        }

        if (!File.Exists(filePath))
        {
            return (RecordState.Missing, null);
        }

        byte[] raw;
        try
        {
            raw = File.ReadAllBytes(filePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (RecordState.Unreadable, null);
        }

        if (TryBuildEntropy(storeDir, licenceId, machineId, useUnix, createSecret: false) is not { } entropy)
        {
            return (RecordState.Unreadable, null);
        }

        byte[] payload;
        if (!useUnix && OperatingSystem.IsWindows())
        {
            // A protected blob starts with its version (1); a file emptied or zeroed by a power cut doesn't.
            if (raw.Length < 20 || !raw.AsSpan(0, 4).SequenceEqual((ReadOnlySpan<byte>)[1, 0, 0, 0]))
            {
                return (RecordState.Unreadable, null);
            }

            try
            {
                payload = ProtectedData.Unprotect(raw, entropy, DataProtectionScope.LocalMachine);
            }
            catch (CryptographicException)
            {
                return (RecordState.Tampered, null);
            }
        }
        else
        {
            byte[] providedMac;
            try
            {
                var wrapper = JsonSerializer.Deserialize<UnixHighWaterWrapper>(raw, JsonOptions);
                if (wrapper is null || string.IsNullOrWhiteSpace(wrapper.PayloadBase64) || string.IsNullOrWhiteSpace(wrapper.HmacHex))
                {
                    return (RecordState.Unreadable, null);
                }

                payload = Convert.FromBase64String(wrapper.PayloadBase64);
                providedMac = Convert.FromHexString(wrapper.HmacHex);
            }
            catch (Exception ex) when (ex is JsonException or FormatException)
            {
                return (RecordState.Unreadable, null);
            }

            if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(entropy, payload), providedMac))
            {
                return (RecordState.Tampered, null);
            }
        }

        try
        {
            var record = JsonSerializer.Deserialize<LicenceHighWaterRecord>(payload, JsonOptions);
            if (record is not { Version: CurrentVersion })
            {
                // Written by another HNMO version.
                return (RecordState.Unreadable, null);
            }

            return string.Equals(record.LicenceId, licenceId, StringComparison.Ordinal)
                && string.Equals(record.MachineId, machineId, StringComparison.OrdinalIgnoreCase)
                    ? (RecordState.Valid, record)
                    : (RecordState.Tampered, null);
        }
        catch (JsonException)
        {
            return (RecordState.Unreadable, null);
        }
    }

    private static IReadOnlyList<string> ResolveStoreDirectories()
    {
        if (CandidateDirectoriesOverrideForTests is { } candidates)
        {
            return candidates;
        }

        return string.IsNullOrWhiteSpace(StoreDirectoryOverrideForTests)
            ? UnixStatePathGuard.CandidateDirectories(SystemStoreDirectory, LeafDirectoryName)
            : [StoreDirectoryOverrideForTests];
    }

    private static string ResolveRecordPath(string storeDir, string licenceId, string normalizedMachineId)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{normalizedMachineId}|{licenceId}")))[..24];
        var ext = ForceUnixFormatForTests || !OperatingSystem.IsWindows() ? ".json" : ".bin";
        return Path.Combine(storeDir, $"{hash}{ext}");
    }

    private static byte[]? TryBuildEntropy(string storeDir, string licenceId, string normalizedMachineId, bool useUnix, bool createSecret)
    {
        var prefix = Encoding.UTF8.GetBytes($"{Domain}|{normalizedMachineId}|{licenceId}");
        if (!useUnix)
        {
            return SHA256.HashData(prefix);
        }

        var secret = UnixSecretOverrideForTests is not null
            ? UnixSecretOverrideForTests()
            : GrandfatherSealStore.TryLoadOrCreateUnixSecret(storeDir, SecretEnvironmentVariable, CredentialFileName, SecretKeyFileName, allowCreate: createSecret, replaceDamaged: createSecret);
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

    private static bool TryWriteRecord(string filePath, byte[] entropy, bool useUnix, LicenceHighWaterRecord record)
    {
        try
        {
            var plainBytes = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);
            var content = !useUnix && OperatingSystem.IsWindows()
                ? ProtectedData.Protect(plainBytes, entropy, DataProtectionScope.LocalMachine)
                : JsonSerializer.SerializeToUtf8Bytes(
                    new UnixHighWaterWrapper
                    {
                        PayloadBase64 = Convert.ToBase64String(plainBytes),
                        HmacHex = Convert.ToHexStringLower(HMACSHA256.HashData(entropy, plainBytes)),
                    },
                    JsonOptions);
            return UnixStatePathGuard.TryWriteFile(filePath, content, overwrite: true);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private sealed class UnixHighWaterWrapper
    {
        public string PayloadBase64 { get; set; } = string.Empty;

        public string HmacHex { get; set; } = string.Empty;
    }
}
