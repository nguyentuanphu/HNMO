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
///   <item><description>Linux/macOS: v3 HMAC-SHA256 mixing OS machine identifier, folder path, and a 32-byte non-machine-derivable secret (<c>HNMO_GRANDFATHER_SEAL_SECRET</c>, <c>$CREDENTIALS_DIRECTORY/hnmo-seal-secret</c>, or mode-<c>0600</c> <c>.seal.key</c> in the state directory).</description></item>
/// </list>
/// </summary>
public static class GrandfatherSealStore
{
    private const int CurrentVersion = 3;
    private const int MinSecretLength = 16;
    private const string Domain = "HNMO-GRANDFATHER-SEAL-V3";
    private const int PreviousVersion = 2;
    private const string PreviousDomain = "HNMO-GRANDFATHER-SEAL-V2";
    private const string SystemStoreDirectory = "/var/lib/hnmo/grandfather-seal";
    private const string LeafDirectoryName = "grandfather-seal";
    private const string SecretEnvironmentVariable = "HNMO_GRANDFATHER_SEAL_SECRET";
    private const string CredentialFileName = "hnmo-seal-secret";
    private const string SecretKeyFileName = ".seal.key";
    private const int SecretKeySize = 32;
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

    /// <summary>Gets or sets a Unix secret override delegate for tests (returns <see langword="null"/> to simulate missing/unreadable key).</summary>
    internal static Func<byte[]?>? UnixSecretOverrideForTests { get; set; }

    /// <summary>Gets or sets whether unit tests should force the Unix v3 HMAC path even when running on Windows.</summary>
    internal static bool ForceUnixFormatForTests { get; set; }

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
            if (TryReadExisting(normalizedSaveDir, ForceUnixFormatForTests || !OperatingSystem.IsWindows(), out var existing, out _)
                && existing is not { Checked: false })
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
        var useUnix = ForceUnixFormatForTests || !OperatingSystem.IsWindows();

        lock (Sync)
        {
            string[] pendingFound = [];
            if (TryReadExisting(normalizedSaveDir, useUnix, out var existing, out var isPreviousFormat))
            {
                if (existing is null)
                {
                    // A seal that doesn't verify: never regenerated, not grandfathered.
                    LastUnknownBySaveDir.Remove(normalizedSaveDir);
                    return new GrandfatherEvaluationResult([], [], SealWritten: true);
                }

                if (existing.Checked)
                {
                    if (isPreviousFormat)
                    {
                        // Recorded by 1.0.8: kept as it is (an update that goes back to 1.0.8 still finds its own file) and recorded
                        // again in this version's format. When that can't be written, the next start tries again.
                        _ = TryRecord(normalizedSaveDir, useUnix, new SealRecord { Version = CurrentVersion, Checked = true, Seasons = existing.Seasons, CheckedUtc = existing.CheckedUtc });
                    }

                    LastUnknownBySaveDir.Remove(normalizedSaveDir);
                    return new GrandfatherEvaluationResult(GrantedOf(existing.Seasons), [], SealWritten: true);
                }

                // A check that couldn't be finished: what it found counts, and the rest is checked again.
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
                    _ = TryRecord(normalizedSaveDir, useUnix, pendingRecord);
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

            if (!TryRecord(normalizedSaveDir, useUnix, record))
            {
                // Another process created the record first, or storage is unwritable: never re-grant silently.
                var isSealed = TryReadExisting(normalizedSaveDir, useUnix, out var raced, out _);
                return new GrandfatherEvaluationResult(raced is { Checked: true } ? GrantedOf(raced.Seasons) : [], [], SealWritten: isSealed);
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
        lock (Sync)
        {
            return TryReadExisting(normalizedSaveDir, ForceUnixFormatForTests || !OperatingSystem.IsWindows(), out var record, out _)
                && record is not null
                && NormalizeSeasons(record.Seasons) is [var only] && only != HnmoSeasonInstance.Arena
                    ? only
                    : null;
        }
    }

    /// <summary>
    /// Returns whether this folder's record shows that the server ran before: it had characters before 1.0.8, or the record is
    /// older than <paramref name="limitUtc"/>. A database on another computer leaves no other trace in the save folder.
    /// </summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <param name="limitUtc">A record written before this time counts.</param>
    /// <returns><see langword="true"/> when a verified record shows it.</returns>
    public static bool RanBefore(string saveDirectory, DateTime limitUtc)
    {
        if (DisableForDemo || string.IsNullOrWhiteSpace(saveDirectory))
        {
            return false;
        }

        var normalizedSaveDir = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        lock (Sync)
        {
            return TryReadExisting(normalizedSaveDir, ForceUnixFormatForTests || !OperatingSystem.IsWindows(), out var record, out _)
                && record is not null
                && (NormalizeSeasons(record.Seasons).Length > 0 || (record.Checked && record.CheckedUtc < limitUtc));
        }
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
        lock (Sync)
        {
            return TryReadExisting(normalizedSaveDir, ForceUnixFormatForTests || !OperatingSystem.IsWindows(), out var record, out _)
                && record is { Checked: true };
        }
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

    /// <summary>
    /// Looks for this folder's seal: this version's in every directory first, then the one 1.0.8 wrote. A finished one counts before
    /// the note of an unfinished check: a host who went back to 1.0.8 may have finished it there.
    /// </summary>
    /// <param name="normalizedSaveDir">The save folder.</param>
    /// <param name="useUnix">Whether the Unix format is used.</param>
    /// <param name="record">The verified record, if any.</param>
    /// <param name="isPreviousFormat">Whether <paramref name="record"/> is 1.0.8's.</param>
    /// <returns><see langword="true"/> when a seal exists, verified or not.</returns>
    private static bool TryReadExisting(string normalizedSaveDir, bool useUnix, out SealRecord? record, out bool isPreviousFormat)
    {
        record = null;
        isPreviousFormat = false;
        SealRecord? unfinished = null;
        var exists = false;
        foreach (var directory in ResolveStoreDirectories())
        {
            var path = ResolveRecordPath(directory, normalizedSaveDir, useUnix, CurrentVersion);
            if (UnixStatePathGuard.IsSymlink(path))
            {
                exists = true;
                continue;
            }

            if (!File.Exists(path))
            {
                continue;
            }

            exists = true;
            if (TryBuildEntropy(directory, normalizedSaveDir, useUnix, allowCreateSecret: false) is { } entropy
                && TryReadVerifiedRecord(path, entropy, useUnix, CurrentVersion, out record))
            {
                if (record is { Checked: true })
                {
                    return true;
                }

                unfinished ??= record;
            }
        }

        foreach (var directory in ResolvePreviousStoreDirectories())
        {
            var path = ResolveRecordPath(directory, normalizedSaveDir, useUnix, PreviousVersion);
            if (UnixStatePathGuard.IsSymlink(path) || !File.Exists(path))
            {
                continue;
            }

            exists = true;
            if (TryReadVerifiedRecord(path, BuildPreviousEntropy(normalizedSaveDir), useUnix, PreviousVersion, out record)
                && (unfinished is null || record is { Checked: true }))
            {
                isPreviousFormat = true;
                return true;
            }
        }

        record = unfinished;
        return exists;
    }

    /// <summary>Records the seal in the first directory that takes it; an existing seal is never replaced, only the note of an unfinished check.</summary>
    private static bool TryRecord(string normalizedSaveDir, bool useUnix, SealRecord record)
    {
        foreach (var directory in ResolveStoreDirectories())
        {
            var path = ResolveRecordPath(directory, normalizedSaveDir, useUnix, CurrentVersion);
            if (UnixStatePathGuard.IsSymlink(path))
            {
                return false;
            }

            // The realms of a folder start together: one after the other, so none replaces what another has just finished.
            try
            {
                UnixStatePathGuard.EnsureDirectory0700(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            using var turn = SharedStateFile.Lock(path + ".check"); // The file's own lock is taken while it is written.
            var exists = File.Exists(path);
            var entropy = TryBuildEntropy(directory, normalizedSaveDir, useUnix, allowCreateSecret: !exists);
            if (exists && (entropy is null || !TryReadVerifiedRecord(path, entropy, useUnix, CurrentVersion, out var current) || current is not { Checked: false }))
            {
                return false;
            }

            if (entropy is not null && TryWriteRecord(path, entropy, useUnix, record, overwrite: exists))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<string> ResolveStoreDirectories()
        => string.IsNullOrWhiteSpace(StoreDirectoryOverrideForTests)
            ? UnixStatePathGuard.CandidateDirectories(SystemStoreDirectory, LeafDirectoryName)
            : [StoreDirectoryOverrideForTests];

    /// <summary>The directories 1.0.8 may have written its seal to: its per-user one took <c>$XDG_STATE_HOME</c> as it was.</summary>
    private static IEnumerable<string> ResolvePreviousStoreDirectories()
    {
        var directories = ResolveStoreDirectories();
        if (!string.IsNullOrWhiteSpace(StoreDirectoryOverrideForTests) || OperatingSystem.IsWindows())
        {
            return directories;
        }

        var xdg = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        var stateHome = !string.IsNullOrWhiteSpace(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
        return directories.Append(Path.Combine(stateHome, "hnmo", LeafDirectoryName)).Distinct(StringComparer.Ordinal);
    }

    private static string ResolveRecordPath(string storeDir, string normalizedSaveDir, bool useUnix, int version)
    {
        var pathBytes = Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? normalizedSaveDir.ToLowerInvariant() : normalizedSaveDir);
        var hash = Convert.ToHexStringLower(SHA256.HashData(pathBytes))[..24];
        var ext = useUnix ? ".json" : ".bin";
        return Path.Combine(storeDir, version == PreviousVersion ? $"{hash}{ext}" : $"{hash}.v{version}{ext}");
    }

    private static byte[] BuildPreviousEntropy(string normalizedSaveDir)
        => SHA256.HashData(BuildEntropyPrefix(PreviousDomain, normalizedSaveDir));

    private static byte[] BuildEntropyPrefix(string domain, string normalizedSaveDir)
    {
        var machine = MachineEntropyOverrideForTests ?? HostMachineIdentity.MachineId;
        var folder = OperatingSystem.IsWindows() ? normalizedSaveDir.ToLowerInvariant() : normalizedSaveDir;
        return Encoding.UTF8.GetBytes($"{domain}|{machine}|{folder}");
    }

    private static byte[]? TryBuildEntropy(string storeDir, string normalizedSaveDir, bool useUnix, bool allowCreateSecret)
    {
        var prefix = BuildEntropyPrefix(Domain, normalizedSaveDir);
        if (!useUnix)
        {
            return SHA256.HashData(prefix);
        }

        var secret = UnixSecretOverrideForTests is not null
            ? UnixSecretOverrideForTests()
            : TryLoadOrCreateUnixSecret(storeDir, SecretEnvironmentVariable, CredentialFileName, SecretKeyFileName, allowCreateSecret);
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

    /// <summary>
    /// Loads a 32-byte non-machine-derivable secret for Unix HMAC protection from env var, systemd
    /// <c>$CREDENTIALS_DIRECTORY</c>, or a mode-<c>0600</c> key file inside <paramref name="storeDir"/>.
    /// Never logs the secret and only generates a new key file when <paramref name="allowCreate"/> is <see langword="true"/>.
    /// </summary>
    /// <param name="storeDir">Machine-wide state directory (never <c>/tmp</c>).</param>
    /// <param name="envVarName">Optional environment variable override.</param>
    /// <param name="credentialFileName">Optional filename under <c>$CREDENTIALS_DIRECTORY</c>.</param>
    /// <param name="keyFileName">Filename for the persisted CSPRNG key inside <paramref name="storeDir"/>.</param>
    /// <param name="allowCreate">Whether to create a new CSPRNG key file when absent.</param>
    /// <param name="replaceDamaged">Whether to replace a key file that was read but isn't a whole key (never one that can't be read right now).</param>
    /// <returns>A 32-byte copy of the secret (caller should zero), or <see langword="null"/> if missing/unreadable.</returns>
    internal static byte[]? TryLoadOrCreateUnixSecret(
        string storeDir,
        string envVarName,
        string credentialFileName,
        string keyFileName,
        bool allowCreate,
        bool replaceDamaged = false)
    {
        var envValue = Environment.GetEnvironmentVariable(envVarName);
        if (!string.IsNullOrWhiteSpace(envValue))
        {
            return NormalizeSecretText(envValue);
        }

        var credDir = Environment.GetEnvironmentVariable("CREDENTIALS_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(credDir))
        {
            var credPath = Path.Combine(credDir, credentialFileName);
            if (UnixStatePathGuard.IsSymlink(credPath))
            {
                return null;
            }

            if (File.Exists(credPath))
            {
                if (!UnixStatePathGuard.IsTrustedUnixSecretFile(credPath, allowGroupRead: true))
                {
                    return null;
                }

                try
                {
                    var raw = File.ReadAllBytes(credPath);
                    try
                    {
                        var span = raw.AsSpan();
                        while (span.Length > 0 && span[0] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                        {
                            span = span[1..];
                        }

                        while (span.Length > 0 && span[^1] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                        {
                            span = span[..^1];
                        }

                        if (span.Length < MinSecretLength)
                        {
                            return null;
                        }

                        return SHA256.HashData(raw);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(raw);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            }
        }

        var keyPath = Path.Combine(storeDir, keyFileName);
        if (UnixStatePathGuard.IsSymlink(keyPath))
        {
            return null;
        }

        var isDamaged = false;
        if (File.Exists(keyPath))
        {
            if (TryReadKeyFile(keyPath, out isDamaged) is { } existing)
            {
                return existing;
            }

            if (!isDamaged || !replaceDamaged)
            {
                return null;
            }
        }

        if (!allowCreate)
        {
            return null;
        }

        var generated = new byte[SecretKeySize];
        RandomNumberGenerator.Fill(generated);
        if (UnixStatePathGuard.TryWriteFile(keyPath, generated, overwrite: isDamaged))
        {
            return generated;
        }

        CryptographicOperations.ZeroMemory(generated);

        // Another program of the folder may have made it first.
        return File.Exists(keyPath) ? TryReadKeyFile(keyPath, out _) : null;
    }

    private static byte[]? TryReadKeyFile(string keyPath, out bool isDamaged)
    {
        isDamaged = false;
        if (!UnixStatePathGuard.TryRestrictSecretFile(keyPath))
        {
            return null;
        }

        try
        {
            var key = File.ReadAllBytes(keyPath);
            if (key.Length == SecretKeySize && key.AsSpan().ContainsAnyExcept((byte)0))
            {
                return key;
            }

            CryptographicOperations.ZeroMemory(key);
            isDamaged = true;
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static byte[]? NormalizeSecretText(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length < MinSecretLength || Encoding.UTF8.GetByteCount(trimmed) < MinSecretLength)
        {
            return null;
        }

        try
        {
            var decoded = Convert.FromBase64String(trimmed);
            if (decoded.Length >= SecretKeySize)
            {
                try
                {
                    return SHA256.HashData(decoded);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(decoded);
                }
            }

            CryptographicOperations.ZeroMemory(decoded);
        }
        catch (FormatException)
        {
            // Non-Base64 passphrase: hash UTF-8 bytes directly.
        }

        var utf8 = Encoding.UTF8.GetBytes(trimmed);
        try
        {
            return utf8.Length < MinSecretLength ? null : SHA256.HashData(utf8);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(utf8);
        }
    }

    private static bool TryReadVerifiedRecord(string filePath, byte[] entropy, bool useUnix, int version, out SealRecord? record)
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
                record = JsonSerializer.Deserialize<SealRecord>(plainBytes, JsonOptions);
                return record is not null && record.Version == version;
            }

            // Unix v3 format: HMAC-SHA256 bound to OS machine id + folder path + non-machine-derivable secret (mode 0600).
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
            return record is not null && record.Version == version;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or FormatException)
        {
            return false;
        }
    }

    private static bool TryWriteRecord(string filePath, byte[] entropy, bool useUnix, SealRecord record, bool overwrite)
    {
        try
        {
            var plainBytes = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);
            var content = !useUnix && OperatingSystem.IsWindows()
                ? ProtectedData.Protect(plainBytes, entropy, DataProtectionScope.LocalMachine)
                : JsonSerializer.SerializeToUtf8Bytes(
                    new UnixSealWrapper
                    {
                        PayloadBase64 = Convert.ToBase64String(plainBytes),
                        HmacHex = Convert.ToHexStringLower(HMACSHA256.HashData(entropy, plainBytes)),
                    },
                    JsonOptions);
            return UnixStatePathGuard.TryWriteFile(filePath, content, overwrite);
        }
        catch (CryptographicException)
        {
            return false;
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
