// <copyright file="GrandfatherSealStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>
/// Persists the once-only pre-1.0.8 multi-season grandfather check outside the save folder
/// using OS-protected, machine-bound storage:
/// <list type="bullet">
///   <item><description>Windows: DPAPI (<c>DataProtectionScope.LocalMachine</c>) with machine-GUID + folder-path entropy.</description></item>
///   <item><description>Linux/macOS: machine-bound HMAC-SHA256 tied to <c>/etc/machine-id</c> (or fallback) stored with mode <c>0600</c>. Note: root or container operators can still read or modify local files on Unix hosts.</description></item>
/// </list>
/// </summary>
public static class GrandfatherSealStore
{
    private const int CurrentVersion = 2;
    private const string Domain = "HNMO-GRANDFATHER-SEAL-V2";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly object Sync = new();
    private static readonly Dictionary<string, string[]> LastUnknownBySaveDir = new(StringComparer.OrdinalIgnoreCase);
    private static Func<string, IReadOnlyList<string>>? _registeredDatabaseProbe;
    private static Func<string, Pre108ProbeResult>? _registeredTriStateDatabaseProbe;

    /// <summary>Gets or sets a value indicating whether seal reads/writes are disabled (set in <c>-demo</c> mode).</summary>
    public static bool DisableForDemo { get; set; }

    /// <summary>Gets or sets an isolated store directory override for unit tests.</summary>
    internal static string? StoreDirectoryOverrideForTests { get; set; }

    /// <summary>Gets or sets a machine entropy override for deterministic unit tests.</summary>
    internal static string? MachineEntropyOverrideForTests { get; set; }

    /// <summary>Gets or sets a probe delegate detecting genuine pre-1.0.8 realm data (tests).</summary>
    internal static Func<string, IReadOnlyList<string>>? Pre108RealmsProbeOverrideForTests { get; set; }

    /// <summary>Gets or sets a tri-state probe delegate detecting genuine pre-1.0.8 realm data or errors (tests).</summary>
    internal static Func<string, Pre108ProbeResult>? Pre108TriStateProbeOverrideForTests { get; set; }

    /// <summary>
    /// Registers the process-wide read-only PostgreSQL pre-1.0.8 realm probe once database configuration is ready.
    /// </summary>
    /// <param name="probe">Probe returning canonical season keys backed by migrated pre-1.0.8 databases, or <see langword="null"/> to clear.</param>
    public static void RegisterPre108DatabaseProbe(Func<string, IReadOnlyList<string>>? probe)
    {
        lock (Sync)
        {
            _registeredDatabaseProbe = probe;
            if (probe is null)
            {
                _registeredTriStateDatabaseProbe = null;
                LastUnknownBySaveDir.Clear();
            }
        }
    }

    /// <summary>
    /// Registers the process-wide tri-state PostgreSQL pre-1.0.8 realm probe once database configuration is ready.
    /// </summary>
    /// <param name="probe">Tri-state probe returning found and unknown canonical season keys, or <see langword="null"/> to clear.</param>
    public static void RegisterPre108TriStateDatabaseProbe(Func<string, Pre108ProbeResult>? probe)
    {
        lock (Sync)
        {
            _registeredTriStateDatabaseProbe = probe;
            if (probe is null)
            {
                LastUnknownBySaveDir.Clear();
            }
        }
    }

    /// <summary>
    /// Returns canonical seasons whose pre-1.0.8 database probe failed on the most recent unsealed check
    /// for <paramref name="saveDirectory"/>.
    /// </summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <returns>Canonical season keys whose database check failed, or empty if sealed or none failed.</returns>
    public static string[] GetLastUnknownSeasons(string saveDirectory)
    {
        if (DisableForDemo || string.IsNullOrWhiteSpace(saveDirectory))
        {
            return [];
        }

        var normalizedSaveDir = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        lock (Sync)
        {
            if (TryFindExistingRecordPath(normalizedSaveDir) is { } existingPath
                && (!TryReadVerifiedRecord(existingPath, BuildEntropy(normalizedSaveDir), out var existing) || existing is null || existing.Checked))
            {
                LastUnknownBySaveDir.Remove(normalizedSaveDir);
                return [];
            }

            return LastUnknownBySaveDir.TryGetValue(normalizedSaveDir, out var unknown)
                ? [.. unknown]
                : [];
        }
    }

    /// <summary>
    /// Reads the permanent once-only grandfather record for <paramref name="saveDirectory"/>, or performs
    /// the single first-1.0.8-start check against genuine pre-1.0.8 realm data and permanently records
    /// <c>checked = true</c> so subsequent boots never re-grant (unless a database check failed).
    /// </summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <param name="pre108RealmsProbe">Optional probe returning canonical seasons with genuine pre-1.0.8 data.</param>
    /// <returns>Verified grandfathered canonical seasons (empty if none or already checked without grant).</returns>
    public static string[] EvaluateOrRecordFirstStart(
        string saveDirectory,
        Func<string, IReadOnlyList<string>>? pre108RealmsProbe = null)
        => EvaluateOrRecordFirstStartWithStatus(saveDirectory, pre108RealmsProbe, null).GrantedSeasons;

    /// <summary>
    /// Reads the permanent once-only grandfather record for <paramref name="saveDirectory"/>, or performs
    /// the first-1.0.8-start check against genuine pre-1.0.8 realm data. When any realm's database check
    /// returns <see cref="Pre108DatabaseProbeState.NotKnown"/>, no seal is written and the current start
    /// decides from what is known so the next start can check again.
    /// </summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <param name="pre108RealmsProbe">Optional legacy probe returning canonical seasons with genuine pre-1.0.8 data.</param>
    /// <param name="pre108TriStateProbe">Optional tri-state probe returning found and unknown canonical seasons.</param>
    /// <returns>Detailed evaluation result including granted seasons, unknown seasons, and whether a seal exists.</returns>
    public static GrandfatherEvaluationResult EvaluateOrRecordFirstStartWithStatus(
        string saveDirectory,
        Func<string, IReadOnlyList<string>>? pre108RealmsProbe = null,
        Func<string, Pre108ProbeResult>? pre108TriStateProbe = null)
    {
        if (DisableForDemo || string.IsNullOrWhiteSpace(saveDirectory))
        {
            return new GrandfatherEvaluationResult([], [], SealWritten: false);
        }

        var normalizedSaveDir = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var entropy = BuildEntropy(normalizedSaveDir);

        lock (Sync)
        {
            string[] pendingFound = [];
            if (TryFindExistingRecordPath(normalizedSaveDir) is { } existingPath)
            {
                if (!TryReadVerifiedRecord(existingPath, entropy, out var existing) || existing is null)
                {
                    LastUnknownBySaveDir.Remove(normalizedSaveDir);
                    return new GrandfatherEvaluationResult([], [], SealWritten: true);
                }

                if (existing.Checked)
                {
                    LastUnknownBySaveDir.Remove(normalizedSaveDir);
                    return new GrandfatherEvaluationResult(GrantedOf(existing.Seasons), [], SealWritten: true);
                }

                pendingFound = NormalizeSeasons(existing.Seasons);
            }

            Pre108ProbeResult probeResult;
            if (pre108RealmsProbe is not null)
            {
                probeResult = new Pre108ProbeResult(pre108RealmsProbe(normalizedSaveDir), []);
            }
            else if ((pre108TriStateProbe ?? Pre108TriStateProbeOverrideForTests ?? _registeredTriStateDatabaseProbe) is { } triStateProbe)
            {
                probeResult = triStateProbe(normalizedSaveDir);
            }
            else if ((Pre108RealmsProbeOverrideForTests ?? _registeredDatabaseProbe) is { } legacyProbe)
            {
                probeResult = new Pre108ProbeResult(legacyProbe(normalizedSaveDir), []);
            }
            else
            {
                // Do not permanently record checked=true before the PostgreSQL DB probe is registered.
                // State files alone never grant grandfathering.
                return new GrandfatherEvaluationResult([], [], SealWritten: false);
            }

            var detected = NormalizeSeasons(pendingFound.Concat(probeResult.FoundSeasons));
            var unknown = NormalizeSeasons(probeResult.UnknownSeasons);
            var granted = GrantedOf(detected);

            var storeDir = ResolveStoreDirectory(createIfMissing: true);
            var filePath = ResolveRecordPath(storeDir, normalizedSaveDir);
            var hasPendingFile = false;
            if (File.Exists(filePath))
            {
                if (!TryReadVerifiedRecord(filePath, entropy, out var existingAtPath) || existingAtPath is null)
                {
                    LastUnknownBySaveDir.Remove(normalizedSaveDir);
                    return new GrandfatherEvaluationResult([], [], SealWritten: true);
                }

                if (existingAtPath.Checked)
                {
                    LastUnknownBySaveDir.Remove(normalizedSaveDir);
                    return new GrandfatherEvaluationResult(GrantedOf(existingAtPath.Seasons), [], SealWritten: true);
                }

                hasPendingFile = true;
                detected = NormalizeSeasons(detected.Concat(existingAtPath.Seasons));
                granted = GrantedOf(detected);
            }

            if (unknown.Length > 0)
            {
                LastUnknownBySaveDir[normalizedSaveDir] = unknown;
                if (detected.Length > 0)
                {
                    var pendingRecord = new SealRecord
                    {
                        Version = CurrentVersion,
                        Checked = false,
                        Seasons = detected,
                        CheckedUtc = DateTime.UtcNow,
                    };
                    _ = TryWriteRecord(storeDir, filePath, entropy, pendingRecord, overwrite: hasPendingFile);
                }

                return new GrandfatherEvaluationResult(granted, unknown, SealWritten: false);
            }

            LastUnknownBySaveDir.Remove(normalizedSaveDir);
            var record = new SealRecord
            {
                Version = CurrentVersion,
                Checked = true,
                Seasons = detected,
                CheckedUtc = DateTime.UtcNow,
            };

            if (!TryWriteRecord(storeDir, filePath, entropy, record, overwrite: hasPendingFile))
            {
                // Another process created the record first, or storage is unwritable: never re-grant silently.
                var racedSeasons = File.Exists(filePath) && TryReadVerifiedRecord(filePath, entropy, out var raced) && raced is { Checked: true }
                    ? GrantedOf(raced.Seasons)
                    : [];
                return new GrandfatherEvaluationResult(racedSeasons, [], SealWritten: File.Exists(filePath));
            }

            return new GrandfatherEvaluationResult(granted, [], SealWritten: true);
        }
    }

    /// <summary>
    /// Returns the one season (never Arena) which had characters before 1.0.8, when the check found no other one. It
    /// grants no further season; it only tells which season the host's players use.
    /// </summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <returns>The canonical season key, or <see langword="null"/>.</returns>
    public static string? GetOnlyOldSeason(string saveDirectory)
    {
        if (DisableForDemo || string.IsNullOrWhiteSpace(saveDirectory))
        {
            return null;
        }

        var normalizedSaveDir = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return TryFindExistingRecordPath(normalizedSaveDir) is { } filePath
            && TryReadVerifiedRecord(filePath, BuildEntropy(normalizedSaveDir), out var record)
            && record is not null
            && NormalizeSeasons(record.Seasons) is [var only] && only != HnmoSeasonInstance.Arena
                ? only
                : null;
    }

    /// <summary>Returns whether a permanent <c>checked = true</c> record exists for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <returns><see langword="true"/> when a verified record with <c>checked = true</c> exists.</returns>
    public static bool IsChecked(string saveDirectory)
    {
        if (DisableForDemo || string.IsNullOrWhiteSpace(saveDirectory))
        {
            return false;
        }

        var normalizedSaveDir = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return TryFindExistingRecordPath(normalizedSaveDir) is { } filePath
            && TryReadVerifiedRecord(filePath, BuildEntropy(normalizedSaveDir), out var record)
            && record is { Checked: true };
    }

    /// <summary>
    /// Fallback when no PostgreSQL database probe is available or the database is missing: always grants nothing.
    /// State files under <c>save/</c> are never accepted as pre-1.0.8 multi-season grandfathering evidence.
    /// </summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <returns>Always an empty list.</returns>
    public static IReadOnlyList<string> DetectGenuinePre108Realms(string saveDirectory)
    {
        _ = saveDirectory;
        return [];
    }

    private static string? TryFindExistingRecordPath(string normalizedSaveDir)
    {
        if (!string.IsNullOrWhiteSpace(StoreDirectoryOverrideForTests))
        {
            var overridePath = ResolveRecordPath(StoreDirectoryOverrideForTests, normalizedSaveDir);
            return File.Exists(overridePath) ? overridePath : null;
        }

        if (OperatingSystem.IsWindows())
        {
            var winPath = ResolveRecordPath(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HNMO", "grandfather-seal"),
                normalizedSaveDir);
            return File.Exists(winPath) ? winPath : null;
        }

        const string systemDir = "/var/lib/hnmo/grandfather-seal";
        var systemPath = ResolveRecordPath(systemDir, normalizedSaveDir);
        if (File.Exists(systemPath))
        {
            return systemPath;
        }

        var fallbackPath = ResolveRecordPath(ResolveUnixFallbackDirectory(), normalizedSaveDir);
        return File.Exists(fallbackPath) ? fallbackPath : null;
    }

    private static string ResolveUnixFallbackDirectory()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        var baseDir = !string.IsNullOrWhiteSpace(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
        return Path.Combine(baseDir, "hnmo", "grandfather-seal");
    }

    private static string ResolveStoreDirectory(bool createIfMissing)
    {
        if (!string.IsNullOrWhiteSpace(StoreDirectoryOverrideForTests))
        {
            return StoreDirectoryOverrideForTests;
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HNMO", "grandfather-seal");
        }

        const string systemDir = "/var/lib/hnmo/grandfather-seal";
        if (!createIfMissing)
        {
            return Directory.Exists(systemDir) ? systemDir : ResolveUnixFallbackDirectory();
        }

        try
        {
            Directory.CreateDirectory(systemDir);
            return systemDir;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ResolveUnixFallbackDirectory();
        }
    }

    private static string ResolveRecordPath(string storeDir, string normalizedSaveDir)
    {
        var pathBytes = Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? normalizedSaveDir.ToLowerInvariant() : normalizedSaveDir);
        var hash = Convert.ToHexStringLower(SHA256.HashData(pathBytes))[..24];
        var ext = OperatingSystem.IsWindows() ? ".bin" : ".json";
        return Path.Combine(storeDir, $"{hash}{ext}");
    }

    private static byte[] BuildEntropy(string normalizedSaveDir)
    {
        var machine = MachineEntropyOverrideForTests ?? HostMachineIdentity.MachineId;
        var folder = OperatingSystem.IsWindows() ? normalizedSaveDir.ToLowerInvariant() : normalizedSaveDir;
        return SHA256.HashData(Encoding.UTF8.GetBytes($"{Domain}|{machine}|{folder}"));
    }

    private static bool TryReadVerifiedRecord(string filePath, byte[] entropy, out SealRecord? record)
    {
        record = null;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var protectedBytes = File.ReadAllBytes(filePath);
                var plainBytes = ProtectedData.Unprotect(protectedBytes, entropy, DataProtectionScope.LocalMachine);
                record = JsonSerializer.Deserialize<SealRecord>(plainBytes, JsonOptions);
                return record is { Version: CurrentVersion };
            }

            // Unix fallback: HMAC-SHA256 bound to OS machine identifier + folder path (mode 0600).
            var wrapper = JsonSerializer.Deserialize<UnixSealWrapper>(File.ReadAllText(filePath), JsonOptions);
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

            record = JsonSerializer.Deserialize<SealRecord>(payloadBytes, JsonOptions);
            return record is { Version: CurrentVersion };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or FormatException)
        {
            return false;
        }
    }

    private static bool TryWriteRecord(string storeDir, string filePath, byte[] entropy, SealRecord record, bool overwrite)
    {
        var tmpPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        var moved = false;
        try
        {
            Directory.CreateDirectory(storeDir);
            var plainBytes = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);

            if (OperatingSystem.IsWindows())
            {
                var protectedBytes = ProtectedData.Protect(plainBytes, entropy, DataProtectionScope.LocalMachine);
                using var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                fs.Write(protectedBytes);
            }
            else
            {
                // Unix fallback: mode 0600 from creation; note root / container operators can still read or replace local files.
                var wrapper = new UnixSealWrapper
                {
                    PayloadBase64 = Convert.ToBase64String(plainBytes),
                    HmacHex = Convert.ToHexStringLower(HMACSHA256.HashData(entropy, plainBytes)),
                };
                var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(wrapper, JsonOptions);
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

            File.Move(tmpPath, filePath, overwrite);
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

    // One old season alone, or Arena without another one, grants nothing.
    private static string[] GrantedOf(IEnumerable<string>? seasons)
    {
        var found = NormalizeSeasons(seasons);
        return found.Length >= 2 && found.Any(static s => s != HnmoSeasonInstance.Arena) ? found : [];
    }

    private static string[] NormalizeSeasons(IEnumerable<string>? seasons)
    {
        if (seasons is null)
        {
            return [];
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in seasons)
        {
            if (HnmoSeasonInstance.TryParse(raw, out var canonical))
            {
                set.Add(canonical);
            }
        }

        return HnmoSeasonInstance.AllSeasons
            .Select(s => s.Key)
            .Where(set.Contains)
            .ToArray();
    }

    private sealed class SealRecord
    {
        public int Version { get; set; }

        public bool Checked { get; set; }

        public string[] Seasons { get; set; } = [];

        public DateTime CheckedUtc { get; set; }
    }

    private sealed class UnixSealWrapper
    {
        public string PayloadBase64 { get; set; } = string.Empty;

        public string HmacHex { get; set; } = string.Empty;
    }
}
