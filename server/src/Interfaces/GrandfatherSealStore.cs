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
    private const string SystemStoreDirectory = "/var/lib/hnmo/grandfather-seal";
    private const string LeafDirectoryName = "grandfather-seal";
    private const string SecretEnvironmentVariable = "HNMO_GRANDFATHER_SEAL_SECRET";
    private const string CredentialFileName = "hnmo-seal-secret";
    private const string SecretKeyFileName = ".seal.key";
    private const int SecretKeySize = 32;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly object Sync = new();
    private static Func<string, IReadOnlyList<string>>? _registeredDatabaseProbe;

    /// <summary>Gets or sets an isolated store directory override for unit tests.</summary>
    internal static string? StoreDirectoryOverrideForTests { get; set; }

    /// <summary>Gets or sets a machine entropy override for deterministic unit tests.</summary>
    internal static string? MachineEntropyOverrideForTests { get; set; }

    /// <summary>Gets or sets a probe delegate detecting genuine pre-1.0.8 realm data (tests).</summary>
    internal static Func<string, IReadOnlyList<string>>? Pre108RealmsProbeOverrideForTests { get; set; }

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
        }
    }

    /// <summary>
    /// Reads the permanent once-only grandfather record for <paramref name="saveDirectory"/>, or performs
    /// the single first-1.0.8-start check against genuine pre-1.0.8 realm data and permanently records
    /// <c>checked = true</c> so subsequent boots never re-grant.
    /// </summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <param name="pre108RealmsProbe">Optional probe returning canonical seasons with genuine pre-1.0.8 data.</param>
    /// <returns>Verified grandfathered canonical seasons (empty if none or already checked without grant).</returns>
    public static string[] EvaluateOrRecordFirstStart(
        string saveDirectory,
        Func<string, IReadOnlyList<string>>? pre108RealmsProbe = null)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return [];
        }

        var normalizedSaveDir = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var useUnix = ForceUnixFormatForTests || !OperatingSystem.IsWindows();

        lock (Sync)
        {
            var readDir = ResolveStoreDirectoryForRead(normalizedSaveDir);
            if (readDir is not null)
            {
                var existingPath = ResolveRecordPath(readDir, normalizedSaveDir);
                if (UnixStatePathGuard.IsSymlink(existingPath))
                {
                    return [];
                }

                if (File.Exists(existingPath))
                {
                    // Existing seal: NEVER regenerate a missing/unreadable secret; treat seal as invalid (not grandfathered).
                    var existingEntropy = TryBuildEntropy(readDir, normalizedSaveDir, useUnix, allowCreateSecret: false);
                    return existingEntropy is not null
                        && TryReadVerifiedRecord(existingPath, existingEntropy, useUnix, out var existing)
                        && existing is { Checked: true }
                        ? NormalizeSeasons(existing.Seasons)
                        : [];
                }
            }

            var probe = pre108RealmsProbe ?? Pre108RealmsProbeOverrideForTests ?? _registeredDatabaseProbe;
            if (probe is null)
            {
                // Do not permanently record checked=true before the PostgreSQL DB probe is registered.
                // State files alone never grant grandfathering.
                return [];
            }

            var storeDir = ResolveStoreDirectoryForWrite();
            if (storeDir is null)
            {
                return [];
            }

            var filePath = ResolveRecordPath(storeDir, normalizedSaveDir);
            if (UnixStatePathGuard.IsSymlink(filePath))
            {
                return [];
            }

            if (File.Exists(filePath))
            {
                var existingEntropy = TryBuildEntropy(storeDir, normalizedSaveDir, useUnix, allowCreateSecret: false);
                return existingEntropy is not null
                    && TryReadVerifiedRecord(filePath, existingEntropy, useUnix, out var existing)
                    && existing is { Checked: true }
                    ? NormalizeSeasons(existing.Seasons)
                    : [];
            }

            var entropy = TryBuildEntropy(storeDir, normalizedSaveDir, useUnix, allowCreateSecret: true);
            if (entropy is null)
            {
                // Secret unavailable when no seal exists yet: never block a free first server.
                return [];
            }

            var detected = NormalizeSeasons(probe(normalizedSaveDir));
            var playableCount = detected.Count(static s =>
                s is HnmoSeasonInstance.SeasonSix or HnmoSeasonInstance.SeasonNine or HnmoSeasonInstance.Classic);
            var granted = playableCount >= 2 ? detected : [];

            var record = new SealRecord
            {
                Version = CurrentVersion,
                Checked = true,
                Seasons = granted,
                CheckedUtc = DateTime.UtcNow,
            };

            if (!TryWriteRecordOnce(storeDir, filePath, entropy, useUnix, record))
            {
                // Another process created the record first, or storage is unwritable: never re-grant silently.
                var rereadEntropy = TryBuildEntropy(storeDir, normalizedSaveDir, useUnix, allowCreateSecret: false);
                return File.Exists(filePath)
                    && rereadEntropy is not null
                    && TryReadVerifiedRecord(filePath, rereadEntropy, useUnix, out var raced)
                    && raced is { Checked: true }
                    ? NormalizeSeasons(raced.Seasons)
                    : [];
            }

            return granted;
        }
    }

    /// <summary>Returns whether a permanent <c>checked = true</c> record exists for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <returns><see langword="true"/> when a verified record with <c>checked = true</c> exists.</returns>
    public static bool IsChecked(string saveDirectory)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return false;
        }

        var normalizedSaveDir = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var storeDir = ResolveStoreDirectoryForRead(normalizedSaveDir);
        if (storeDir is null)
        {
            return false;
        }

        var filePath = ResolveRecordPath(storeDir, normalizedSaveDir);
        var useUnix = ForceUnixFormatForTests || !OperatingSystem.IsWindows();
        if (UnixStatePathGuard.IsSymlink(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        var entropy = TryBuildEntropy(storeDir, normalizedSaveDir, useUnix, allowCreateSecret: false);
        return entropy is not null
            && TryReadVerifiedRecord(filePath, entropy, useUnix, out var record)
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

    private static string? ResolveStoreDirectoryForRead(string normalizedSaveDir)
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
            dir => ResolveRecordPath(dir, normalizedSaveDir));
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

    private static string ResolveRecordPath(string storeDir, string normalizedSaveDir)
    {
        var pathBytes = Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? normalizedSaveDir.ToLowerInvariant() : normalizedSaveDir);
        var hash = Convert.ToHexStringLower(SHA256.HashData(pathBytes))[..24];
        var ext = ForceUnixFormatForTests || !OperatingSystem.IsWindows() ? ".json" : ".bin";
        return Path.Combine(storeDir, $"{hash}{ext}");
    }

    private static byte[]? TryBuildEntropy(string storeDir, string normalizedSaveDir, bool useUnix, bool allowCreateSecret)
    {
        var machine = MachineEntropyOverrideForTests ?? HostMachineIdentity.MachineId;
        var folder = OperatingSystem.IsWindows() ? normalizedSaveDir.ToLowerInvariant() : normalizedSaveDir;
        var prefix = Encoding.UTF8.GetBytes($"{Domain}|{machine}|{folder}");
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
    /// <returns>A 32-byte copy of the secret (caller should zero), or <see langword="null"/> if missing/unreadable.</returns>
    internal static byte[]? TryLoadOrCreateUnixSecret(
        string storeDir,
        string envVarName,
        string credentialFileName,
        string keyFileName,
        bool allowCreate)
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
                if (!UnixStatePathGuard.IsTrustedUnixSecretFile(credPath))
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

        if (File.Exists(keyPath))
        {
            if (!UnixStatePathGuard.IsTrustedUnixSecretFile(keyPath))
            {
                return null;
            }

            try
            {
                var existing = File.ReadAllBytes(keyPath);
                if (existing.Length != SecretKeySize)
                {
                    CryptographicOperations.ZeroMemory(existing);
                    return null;
                }

                return existing;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
        var tmpPath = $"{keyPath}.{Guid.NewGuid():N}.tmp";
        var moved = false;
        try
        {
            UnixStatePathGuard.EnsureDirectory0700(storeDir);
            if (OperatingSystem.IsWindows())
            {
                using var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                fs.Write(generated);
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
                fs.Write(generated);
            }

            File.Move(tmpPath, keyPath, overwrite: false);
            moved = true;
            return generated;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CryptographicOperations.ZeroMemory(generated);
            if (File.Exists(keyPath) && UnixStatePathGuard.IsTrustedUnixSecretFile(keyPath))
            {
                try
                {
                    var raced = File.ReadAllBytes(keyPath);
                    if (raced.Length == SecretKeySize)
                    {
                        return raced;
                    }

                    CryptographicOperations.ZeroMemory(raced);
                }
                catch (Exception rereadEx) when (rereadEx is IOException or UnauthorizedAccessException)
                {
                }
            }

            return null;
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

    private static bool TryReadVerifiedRecord(string filePath, byte[] entropy, bool useUnix, out SealRecord? record)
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
                return record is { Version: CurrentVersion };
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
            return record is { Version: CurrentVersion };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or FormatException)
        {
            return false;
        }
    }

    private static bool TryWriteRecordOnce(string storeDir, string filePath, byte[] entropy, bool useUnix, SealRecord record)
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
                // Unix v3 format: mode 0600 from creation.
                var wrapper = new UnixSealWrapper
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
