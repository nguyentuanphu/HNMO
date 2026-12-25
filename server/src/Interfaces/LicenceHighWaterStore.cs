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
/// A free host has one record here, without a licence: when the notice time of the functions for linked hosts began.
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
    /// <summary>Without a try for this long the days before it don't count: the computer was off, or the record is from a backup.</summary>
    public static readonly TimeSpan TryGap = TimeSpan.FromDays(7);

    private static readonly TimeSpan TryNoteInterval = TimeSpan.FromHours(12);
    private static readonly TimeSpan ReadCacheLifetime = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RecordLockWait = TimeSpan.FromSeconds(1);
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
    /// <param name="UnconfirmedSinceUtc">This computer's own time of the first failed try since the hub last confirmed the licence; none: nothing failed since.</param>
    /// <param name="LastTriedUtc">This computer's own time of a recent failed try (renewed twice a day).</param>
    /// <param name="LegacyMovedHere"><c>true</c> when the licence moved from the old computer-name id to the real id of this very computer.</param>
    /// <param name="NewComputerSinceUtc">This computer's own time when the licence, bound to another computer id, was first used here.</param>
    /// <param name="NewComputerFolder">The folder (a hash) in which it was first used here.</param>
    /// <param name="ConfirmedHubUtc">The hub's time of the last answer that confirmed the licence for this computer.</param>
    public sealed record LicenceHighWaterRecord(
        int Version,
        string LicenceId,
        string MachineId,
        DateTimeOffset LastHubUtc,
        bool WithdrawnExtras,
        bool LegacyRetired,
        long LastRevision,
        DateTimeOffset? LastLocalUtc = null,
        DateTimeOffset? UnconfirmedSinceUtc = null,
        DateTimeOffset? LastTriedUtc = null,
        bool LegacyMovedHere = false,
        DateTimeOffset? NewComputerSinceUtc = null,
        string? NewComputerFolder = null,
        DateTimeOffset? ConfirmedHubUtc = null)
    {
        /// <summary>Gets a value indicating whether the hub ever confirmed the licence on this computer.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasConfirmation => this.LastHubUtc > DateTimeOffset.UnixEpoch;
    }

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
    /// <param name="legacyMovedHere">Whether the replacement for this computer's real id was installed here.</param>
    /// <param name="replacesWithdrawal">Whether a stored withdrawal is older than what the hub said since (a restored computer).</param>
    /// <param name="confirmsPlan">Whether the lease confirms the licence for this computer.</param>
    /// <returns><see langword="true"/> if persisted cleanly; otherwise <see langword="false"/>.</returns>
    public static bool TryAdvance(
        string licenceId,
        string machineId,
        DateTimeOffset hubUtc,
        bool withdrawnExtras = false,
        bool legacyRetired = false,
        long revision = 0,
        DateTimeOffset? localUtc = null,
        bool legacyMovedHere = false,
        bool replacesWithdrawal = false,
        bool confirmsPlan = false)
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
            using var recordLock = LockRecord(normalizedLicence, normalizedMachine);
            ReadCache.Clear();
            var current = ReadCore(normalizedLicence, normalizedMachine).Record;
            var isNewer = current is null || utc >= current.LastHubUtc.ToUniversalTime();
            var updated = new LicenceHighWaterRecord(
                CurrentVersion,
                normalizedLicence,
                normalizedMachine,
                isNewer ? utc : current!.LastHubUtc,
                withdrawnExtras || (current is { WithdrawnExtras: true } && !replacesWithdrawal && !(revision > current.LastRevision && isNewer)),
                (current?.LegacyRetired ?? false) || legacyRetired,
                Math.Max(revision, current?.LastRevision ?? revision),
                isNewer ? localUtc?.ToUniversalTime() : current!.LastLocalUtc,
                null,
                null,
                legacyMovedHere || current is { LegacyMovedHere: true },
                current?.NewComputerSinceUtc,
                current?.NewComputerFolder,
                confirmsPlan ? utc : current?.ConfirmedHubUtc);

            return TryWrite(updated, useUnix);
        }
    }

    /// <summary>Notes the first failed try to have the licence confirmed. Without a verified record there is nothing to note.</summary>
    /// <param name="licenceId">Paid licence identifier.</param>
    /// <param name="machineId">Canonical machine identifier.</param>
    /// <param name="localUtc">This computer's time.</param>
    public static void MarkUnconfirmed(string licenceId, string machineId, DateTimeOffset localUtc)
    {
        if (string.IsNullOrWhiteSpace(licenceId) || string.IsNullOrWhiteSpace(machineId))
        {
            return;
        }

        var (id, machine, now) = (licenceId.Trim(), machineId.Trim().ToLowerInvariant(), localUtc.ToUniversalTime());
        lock (Sync)
        {
            if (ReadCore(id, machine).Record is not { } seen || !IsNoteDue(seen, now))
            {
                return;
            }

            using var recordLock = LockRecord(id, machine);
            if (ReadCore(id, machine).Record is { } current && IsNoteDue(current, now))
            {
                ReadCache.Clear();
                var isNew = current.UnconfirmedSinceUtc is not { } since || since > now || current.LastTriedUtc is not { } tried || now - tried >= TryGap;
                TryWrite(current with { UnconfirmedSinceUtc = isNew ? now : current.UnconfirmedSinceUtc, LastTriedUtc = now }, ForceUnixFormatForTests || !OperatingSystem.IsWindows());
            }
        }
    }

    /// <summary>
    /// Notes since when a licence bound to another computer id is used on this computer (a reinstalled system or a new disk). The
    /// first time counts, also after the folder was copied again; only one noted while the clock was wrong is replaced.
    /// </summary>
    /// <param name="licenceId">Paid licence identifier.</param>
    /// <param name="machineId">This computer's identifier.</param>
    /// <param name="localUtc">This computer's time of the first use.</param>
    /// <param name="notBeforeUtc">When the hub last confirmed the licence elsewhere: a first use here can't be earlier.</param>
    /// <param name="folder">The folder (a hash) in which it is used.</param>
    /// <param name="misnotedUtc">What this program noted before the clock was changed; that is replaced, too.</param>
    /// <returns>The first use noted, or <c>null</c> when it can't be saved here.</returns>
    public static DateTimeOffset? NoteNewComputer(string licenceId, string machineId, DateTimeOffset localUtc, DateTimeOffset? notBeforeUtc = null, string? folder = null, DateTimeOffset? misnotedUtc = null)
    {
        if (string.IsNullOrWhiteSpace(licenceId) || string.IsNullOrWhiteSpace(machineId))
        {
            return null;
        }

        var (id, machine, now) = (licenceId.Trim(), machineId.Trim().ToLowerInvariant(), localUtc.ToUniversalTime());
        lock (Sync)
        {
            // Two realms of the folder can note it at the same moment, or one while another saves the hub's answer.
            using var recordLock = LockRecord(id, machine);
            ReadCache.Clear();
            var current = ReadCore(id, machine).Record;
            if (current?.NewComputerSinceUtc is { } since && since != misnotedUtc && since <= now && !(since < notBeforeUtc && now >= notBeforeUtc))
            {
                return since;
            }

            var updated = (current ?? new LicenceHighWaterRecord(CurrentVersion, id, machine, DateTimeOffset.UnixEpoch, false, false, 0)) with { NewComputerSinceUtc = now, NewComputerFolder = folder };
            return TryWrite(updated, ForceUnixFormatForTests || !OperatingSystem.IsWindows()) ? now : null;
        }
    }

    /// <summary>Whether <see cref="MarkUnconfirmed"/> would write something: a first failed try, or half a day since the last one noted.</summary>
    /// <param name="record">The verified record.</param>
    /// <param name="nowUtc">This computer's time.</param>
    /// <returns><c>true</c>, if so. A time in the future was noted while the clock was wrong.</returns>
    public static bool IsNoteDue(LicenceHighWaterRecord record, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(record);
        return record.UnconfirmedSinceUtc is not { } since || since > nowUtc
            || record.LastTriedUtc is not { } tried || tried > nowUtc || nowUtc - tried >= TryNoteInterval;
    }

    /// <summary>
    /// Takes the record's lock for a change (read, change, write), so the programs of a folder don't lose each other's. Always the
    /// innermost lock: whoever holds it never takes the save folder's state lock. Without one the change is made all the same.
    /// </summary>
    private static IDisposable? LockRecord(string licenceId, string machineId)
    {
        foreach (var storeDir in ResolveStoreDirectories())
        {
            try
            {
                UnixStatePathGuard.EnsureDirectory0700(storeDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var path = ResolveRecordPath(storeDir, licenceId, machineId);
            if (!UnixStatePathGuard.IsSymlink(SharedStateFile.LockFileOf(path)) && SharedStateFile.Lock(path, RecordLockWait) is { } taken)
            {
                return taken;
            }
        }

        return null;
    }

    private static bool TryWrite(LicenceHighWaterRecord record, bool useUnix)
    {
        foreach (var storeDir in ResolveStoreDirectories())
        {
            var filePath = ResolveRecordPath(storeDir, record.LicenceId, record.MachineId);
            if (UnixStatePathGuard.IsSymlink(filePath))
            {
                continue;
            }

            var entropy = TryBuildEntropy(storeDir, record.LicenceId, record.MachineId, useUnix, createSecret: true);
            if (entropy is not null && TryWriteRecord(filePath, entropy, useUnix, record))
            {
                return true;
            }
        }

        return false;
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
