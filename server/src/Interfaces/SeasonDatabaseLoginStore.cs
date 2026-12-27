// <copyright file="SeasonDatabaseLoginStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>
/// Persists the generated per-season PostgreSQL passwords in <c>save/keys/db-logins.dat</c>, encrypted and bound to
/// this computer and save folder so copying the file to another computer or folder cannot open it (same path as lost:
/// owner login regenerates passwords and updates PostgreSQL via <c>SCRAM-SHA-256</c>). Excluded from backups.
/// </summary>
public static class SeasonDatabaseLoginStore
{
    /// <summary>Relative path inside <c>save/</c> for the encrypted login store.</summary>
    public const string RelativePath = "keys/db-logins.dat";

    /// <summary>Relative path inside <c>save/</c> for the fallback status notice shown in AdminPanel.</summary>
    public const string FallbackNoticeRelativePath = "db-login-fallback.json";

    /// <summary>Relative path inside <c>save/</c> for the prepared-database version stamp.</summary>
    public const string PreparedStampRelativePath = "keys/db-prepared.json";

    private const string SystemKeyDirectory = "/var/lib/hnmo/db-logins";
    private const string LeafDirectoryName = "db-logins";
    private const string SecretEnvironmentVariable = "HNMO_DB_LOGINS_SECRET";
    private const string CredentialFileName = "hnmo-db-logins-secret";
    private const string SecretKeyFileName = ".logins.key";
    private const string Domain = "HNMO-DB-LOGINS-V1";
    private const int MagicLength = 8;
    private const int NonceLength = 12;
    private const int TagLength = 16;

    private static readonly byte[] Magic = "HNMODBL1"u8.ToArray();
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Gets or sets an isolated Unix key-store directory override for tests.</summary>
    internal static string? UnixKeyDirectoryOverrideForTests { get; set; }

    /// <summary>Gets or sets a machine identity override for deterministic cross-machine tests.</summary>
    internal static string? MachineEntropyOverrideForTests { get; set; }

    /// <summary>Gets or sets whether unit tests force the Unix AES-GCM format even on Windows.</summary>
    internal static bool ForceUnixFormatForTests { get; set; }

    /// <summary>Gets the full path to <c>save/keys/db-logins.dat</c>.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <returns>The full path.</returns>
    public static string StorePathIn(string saveDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDirectory);
        return Path.Combine(Path.GetFullPath(saveDirectory), "keys", "db-logins.dat");
    }

    /// <summary>
    /// Attempts to read and decrypt the per-season login passwords for <paramref name="saveDirectory"/>.
    /// Returns <see langword="false"/> if missing, corrupt, symlinked, or copied from another computer or folder.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="passwords">The decrypted role-to-password map on success.</param>
    /// <returns><see langword="true"/> when decrypted and valid; otherwise <see langword="false"/>.</returns>
    public static bool TryLoad(string saveDirectory, out Dictionary<string, string>? passwords)
    {
        passwords = null;
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return false;
        }

        var normalizedSave = NormalizeDirectory(saveDirectory);
        var storePath = Path.Combine(normalizedSave, "keys", "db-logins.dat");
        if (UnixStatePathGuard.IsSymlink(storePath) || !File.Exists(storePath))
        {
            return false;
        }

        try
        {
            var raw = File.ReadAllBytes(storePath);
            var useUnix = ForceUnixFormatForTests || !OperatingSystem.IsWindows();
            byte[]? plain = null;
            try
            {
                if (!useUnix && OperatingSystem.IsWindows())
                {
                    if (IsUnixEnvelope(raw))
                    {
                        return false;
                    }

                    var entropy = BuildMachinePrefix(normalizedSave);
                    plain = ProtectedData.Unprotect(raw, entropy, DataProtectionScope.LocalMachine);
                }
                else
                {
                    plain = TryDecryptUnix(raw, normalizedSave);
                }

                if (plain is null || plain.Length == 0)
                {
                    return false;
                }

                var payload = JsonSerializer.Deserialize<StoredLoginsPayload>(plain, JsonOptions);
                if (payload is null
                    || payload.Version != 1
                    || !string.Equals(payload.SavePathHash, HashDirectory(normalizedSave), StringComparison.Ordinal)
                    || payload.Passwords is null
                    || payload.Passwords.Count == 0)
                {
                    return false;
                }

                var copy = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (role, pw) in payload.Passwords)
                {
                    if (!string.IsNullOrWhiteSpace(role) && !string.IsNullOrWhiteSpace(pw))
                    {
                        copy[role] = pw;
                    }
                }

                if (copy.Count == 0)
                {
                    return false;
                }

                passwords = copy;
                return true;
            }
            finally
            {
                if (plain is not null)
                {
                    CryptographicOperations.ZeroMemory(plain);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or FormatException)
        {
            return false;
        }
    }

    /// <summary>Encrypts and atomically saves <paramref name="passwords"/> for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="passwords">Map from PostgreSQL role name to plaintext password.</param>
    /// <returns><see langword="true"/> when written cleanly; otherwise <see langword="false"/>.</returns>
    public static bool TrySave(string saveDirectory, IReadOnlyDictionary<string, string> passwords)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDirectory);
        ArgumentNullException.ThrowIfNull(passwords);

        var normalizedSave = NormalizeDirectory(saveDirectory);
        var keysDir = Path.Combine(normalizedSave, "keys");
        var storePath = Path.Combine(keysDir, "db-logins.dat");
        if (UnixStatePathGuard.IsSymlink(storePath))
        {
            return false;
        }

        try
        {
            UnixStatePathGuard.EnsureDirectory0700(keysDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        using var fileLock = SharedStateFile.Lock(storePath + ".lock");
        var payload = new StoredLoginsPayload(
            Version: 1,
            SavePathHash: HashDirectory(normalizedSave),
            Passwords: new Dictionary<string, string>(passwords, StringComparer.Ordinal));
        var plain = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        try
        {
            byte[] encrypted;
            var useUnix = ForceUnixFormatForTests || !OperatingSystem.IsWindows();
            if (!useUnix && OperatingSystem.IsWindows())
            {
                encrypted = ProtectedData.Protect(plain, BuildMachinePrefix(normalizedSave), DataProtectionScope.LocalMachine);
            }
            else
            {
                if (TryEncryptUnix(plain, normalizedSave) is not { } unixBytes)
                {
                    return false;
                }

                encrypted = unixBytes;
            }

            var tempPath = storePath + $".{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tempPath, encrypted);
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(tempPath, storePath, overwrite: true);
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                File.SetUnixFileMode(storePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>Reads all active fallback notices keyed by season/scope (or process environment fallback).</summary>
    /// <param name="saveDirectory">Optional <c>save/</c> directory.</param>
    /// <returns>Map of season scope key to fallback notice.</returns>
    public static IReadOnlyDictionary<string, DatabaseLoginFallbackNotice> TryReadFallbackNoticesBySeason(string? saveDirectory)
    {
        var result = new Dictionary<string, DatabaseLoginFallbackNotice>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(saveDirectory))
        {
            var path = Path.Combine(Path.GetFullPath(saveDirectory), "db-login-fallback.json");
            if (File.Exists(path) && !UnixStatePathGuard.IsSymlink(path))
            {
                try
                {
                    using var fileLock = SharedStateFile.Lock(path + ".lock");
                    ReadStoredFallbackMapUnsafe(path, result);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                }
            }
        }

        if (result.Count == 0
            && string.Equals(Environment.GetEnvironmentVariable(SeasonDatabaseLogins.FallbackNoticeVariableName), "1", StringComparison.Ordinal))
        {
            result["_global"] = new DatabaseLoginFallbackNotice(
                DateTimeOffset.UtcNow,
                "Per-season database logins fell back to the host login on this start; check the logs for details.",
                "Đăng nhập cơ sở dữ liệu riêng theo từng season đã quay về dùng tài khoản server ở lần khởi động này; hãy xem nhật ký để biết chi tiết.");
        }

        return result;
    }

    /// <summary>Reads any pending fallback notice recorded for <paramref name="saveDirectory"/> or process environment.</summary>
    /// <param name="saveDirectory">Optional <c>save/</c> directory.</param>
    /// <returns>The combined fallback notice, or <see langword="null"/> when none is active.</returns>
    public static DatabaseLoginFallbackNotice? TryReadFallbackNotice(string? saveDirectory)
    {
        var bySeason = TryReadFallbackNoticesBySeason(saveDirectory);
        if (bySeason.Count == 0)
        {
            return null;
        }

        if (bySeason.Count == 1)
        {
            var single = bySeason.First();
            return WithSeasonNameIfMissing(single.Key, single.Value);
        }

        var ordered = bySeason
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var distinctEn = ordered.Select(kv => kv.Value.MessageEn).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToArray();
        var distinctVi = ordered.Select(kv => kv.Value.MessageVi).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToArray();
        var occurredAt = ordered.Max(kv => kv.Value.OccurredAtUtc);
        var en = distinctEn.Length == 1
            ? distinctEn[0]
            : string.Join(" ", ordered.Select(kv => kv.Key == "_global"
                ? kv.Value.MessageEn
                : WithSeasonNameIfMissing(kv.Key, kv.Value).MessageEn));
        var vi = distinctVi.Length == 1
            ? distinctVi[0]
            : string.Join(" ", ordered.Select(kv => kv.Key == "_global"
                ? kv.Value.MessageVi
                : WithSeasonNameIfMissing(kv.Key, kv.Value).MessageVi));
        return new DatabaseLoginFallbackNotice(occurredAt, en, vi);
    }

    private static DatabaseLoginFallbackNotice WithSeasonNameIfMissing(string scopeKey, DatabaseLoginFallbackNotice notice)
    {
        if (string.IsNullOrWhiteSpace(scopeKey) || string.Equals(scopeKey, "_global", StringComparison.OrdinalIgnoreCase))
        {
            return notice;
        }

        var label = SeasonDatabaseLogins.DisplaySeasonName(scopeKey);
        var en = notice.MessageEn.Contains(label, StringComparison.OrdinalIgnoreCase)
            ? notice.MessageEn
            : $"{label}: {notice.MessageEn}";
        var vi = notice.MessageVi.Contains(label, StringComparison.OrdinalIgnoreCase)
            ? notice.MessageVi
            : $"{label}: {notice.MessageVi}";
        return notice with { MessageEn = en, MessageVi = vi };
    }

    /// <summary>Records a host-visible AdminPanel fallback notice inside <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="messageEn">One plain sentence in English.</param>
    /// <param name="messageVi">One plain sentence in Vietnamese.</param>
    public static void RecordFallbackNotice(string saveDirectory, string messageEn, string messageVi)
        => RecordFallbackNotice(saveDirectory, "_global", messageEn, messageVi);

    /// <summary>Records a host-visible AdminPanel fallback notice for a specific season/scope inside <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="seasonKey">Season/host scope key (e.g. <c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>, <c>shared</c>).</param>
    /// <param name="messageEn">One plain sentence in English.</param>
    /// <param name="messageVi">One plain sentence in Vietnamese.</param>
    public static void RecordFallbackNotice(string saveDirectory, string seasonKey, string messageEn, string messageVi)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return;
        }

        var scope = NormalizeFallbackScope(seasonKey);
        try
        {
            var fullSave = Path.GetFullPath(saveDirectory);
            Directory.CreateDirectory(fullSave);
            var path = Path.Combine(fullSave, "db-login-fallback.json");
            if (UnixStatePathGuard.IsSymlink(path))
            {
                return;
            }

            using var fileLock = SharedStateFile.Lock(path + ".lock");
            var notices = new Dictionary<string, DatabaseLoginFallbackNotice>(StringComparer.OrdinalIgnoreCase);
            ReadStoredFallbackMapUnsafe(path, notices);
            notices[scope] = new DatabaseLoginFallbackNotice(DateTimeOffset.UtcNow, messageEn, messageVi);
            WriteStoredFallbackMapUnsafe(path, notices);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
    }

    /// <summary>Clears all fallback notices inside <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    public static void ClearFallbackNotice(string saveDirectory)
        => ClearFallbackNotice(saveDirectory, null);

    /// <summary>
    /// Clears only the fallback notice for <paramref name="seasonKey"/> (preserving any active notice for other seasons),
    /// or clears all notices when <paramref name="seasonKey"/> is <see langword="null"/> or blank.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="seasonKey">Season/host scope key whose launch succeeded, or <see langword="null"/> to clear all.</param>
    public static void ClearFallbackNotice(string saveDirectory, string? seasonKey)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return;
        }

        try
        {
            var fullSave = Path.GetFullPath(saveDirectory);
            var path = Path.Combine(fullSave, "db-login-fallback.json");
            if (!File.Exists(path) || UnixStatePathGuard.IsSymlink(path))
            {
                return;
            }

            using var fileLock = SharedStateFile.Lock(path + ".lock");
            if (string.IsNullOrWhiteSpace(seasonKey))
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return;
            }

            var scope = NormalizeFallbackScope(seasonKey);
            var notices = new Dictionary<string, DatabaseLoginFallbackNotice>(StringComparer.OrdinalIgnoreCase);
            ReadStoredFallbackMapUnsafe(path, notices);
            notices.Remove(scope);
            if (notices.Count == 0)
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            else
            {
                WriteStoredFallbackMapUnsafe(path, notices);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
    }

    private static string NormalizeFallbackScope(string? seasonKey)
        => string.IsNullOrWhiteSpace(seasonKey) ? "_global" : seasonKey.Trim().ToLowerInvariant();

    private static void ReadStoredFallbackMapUnsafe(string path, Dictionary<string, DatabaseLoginFallbackNotice> target)
    {
        if (!File.Exists(path) || UnixStatePathGuard.IsSymlink(path))
        {
            return;
        }

        var raw = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var multi = JsonSerializer.Deserialize<StoredFallbackNoticesPayload>(raw, JsonOptions);
        if (multi?.Notices is { Count: > 0 })
        {
            foreach (var (key, notice) in multi.Notices)
            {
                if (notice is not null)
                {
                    target[NormalizeFallbackScope(key)] = notice;
                }
            }

            return;
        }

        var single = JsonSerializer.Deserialize<DatabaseLoginFallbackNotice>(raw, JsonOptions);
        if (single is not null && (!string.IsNullOrWhiteSpace(single.MessageEn) || !string.IsNullOrWhiteSpace(single.MessageVi)))
        {
            target["_global"] = single;
        }
    }

    private static void WriteStoredFallbackMapUnsafe(string path, Dictionary<string, DatabaseLoginFallbackNotice> notices)
    {
        var temp = path + $".{Guid.NewGuid():N}.tmp";
        var json = JsonSerializer.Serialize(new StoredFallbackNoticesPayload(notices), JsonOptions);
        File.WriteAllText(temp, json, Encoding.UTF8);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Checks whether <paramref name="databaseName"/> has already been prepared for <paramref name="binaryStamp"/>.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="databaseName">Target database name.</param>
    /// <param name="binaryStamp">Version/timestamp stamp of the server binary.</param>
    /// <returns><see langword="true"/> when already recorded as prepared for this binary.</returns>
    public static bool IsDatabasePrepared(string saveDirectory, string databaseName, string binaryStamp)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory) || string.IsNullOrWhiteSpace(databaseName) || string.IsNullOrWhiteSpace(binaryStamp))
        {
            return false;
        }

        var path = Path.Combine(Path.GetFullPath(saveDirectory), "keys", "db-prepared.json");
        if (!File.Exists(path) || UnixStatePathGuard.IsSymlink(path))
        {
            return false;
        }

        try
        {
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path), JsonOptions);
            return map is not null
                && map.TryGetValue(databaseName, out var recorded)
                && string.Equals(recorded, binaryStamp, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    /// <summary>Records that <paramref name="databaseName"/> was prepared by owner bootstrap for <paramref name="binaryStamp"/>.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="databaseName">Target database name.</param>
    /// <param name="binaryStamp">Version/timestamp stamp of the server binary.</param>
    public static void MarkDatabasePrepared(string saveDirectory, string databaseName, string binaryStamp)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory) || string.IsNullOrWhiteSpace(databaseName) || string.IsNullOrWhiteSpace(binaryStamp))
        {
            return;
        }

        try
        {
            var keysDir = Path.Combine(Path.GetFullPath(saveDirectory), "keys");
            Directory.CreateDirectory(keysDir);
            var path = Path.Combine(keysDir, "db-prepared.json");
            if (UnixStatePathGuard.IsSymlink(path))
            {
                return;
            }

            using var fileLock = SharedStateFile.Lock(path + ".lock");
            Dictionary<string, string> map;
            try
            {
                map = File.Exists(path)
                    ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path), JsonOptions) ?? new(StringComparer.Ordinal)
                    : new(StringComparer.Ordinal);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                map = new(StringComparer.Ordinal);
            }

            map[databaseName] = binaryStamp;
            var temp = path + $".{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(map, JsonOptions), Encoding.UTF8);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Clears recorded preparation stamps (for example after restoring a backup).</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    public static void ClearPreparedStamps(string saveDirectory)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return;
        }

        try
        {
            var path = Path.Combine(Path.GetFullPath(saveDirectory), "keys", "db-prepared.json");
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static IReadOnlyList<string> ResolveUnixKeyDirectories()
        => string.IsNullOrWhiteSpace(UnixKeyDirectoryOverrideForTests)
            ? UnixStatePathGuard.CandidateDirectories(SystemKeyDirectory, LeafDirectoryName)
            : [UnixKeyDirectoryOverrideForTests];

    private static byte[]? TryEncryptUnix(ReadOnlySpan<byte> plain, string normalizedSave)
    {
        foreach (var dir in ResolveUnixKeyDirectories())
        {
            try
            {
                UnixStatePathGuard.EnsureDirectory0700(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var secret = GrandfatherSealStore.TryLoadOrCreateUnixSecret(
                dir,
                SecretEnvironmentVariable,
                CredentialFileName,
                SecretKeyFileName,
                allowCreate: true,
                replaceDamaged: true);
            if (secret is null)
            {
                continue;
            }

            try
            {
                var aad = BuildMachinePrefix(normalizedSave);
                var key = DeriveUnixKey(aad, secret);
                try
                {
                    var result = new byte[MagicLength + NonceLength + TagLength + plain.Length];
                    Magic.CopyTo(result, 0);
                    var nonce = result.AsSpan(MagicLength, NonceLength);
                    RandomNumberGenerator.Fill(nonce);
                    var tag = result.AsSpan(MagicLength + NonceLength, TagLength);
                    var cipher = result.AsSpan(MagicLength + NonceLength + TagLength);
                    using var aes = new AesGcm(key, TagLength);
                    aes.Encrypt(nonce, plain, cipher, tag, aad);
                    return result;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(key);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(secret);
            }
        }

        return null;
    }

    private static byte[]? TryDecryptUnix(ReadOnlySpan<byte> raw, string normalizedSave)
    {
        if (!IsUnixEnvelope(raw))
        {
            return null;
        }

        var aad = BuildMachinePrefix(normalizedSave);
        var nonce = raw.Slice(MagicLength, NonceLength);
        var tag = raw.Slice(MagicLength + NonceLength, TagLength);
        var cipher = raw[(MagicLength + NonceLength + TagLength)..];

        foreach (var dir in ResolveUnixKeyDirectories())
        {
            var secret = GrandfatherSealStore.TryLoadOrCreateUnixSecret(
                dir,
                SecretEnvironmentVariable,
                CredentialFileName,
                SecretKeyFileName,
                allowCreate: false);
            if (secret is null)
            {
                continue;
            }

            try
            {
                var key = DeriveUnixKey(aad, secret);
                try
                {
                    var plain = new byte[cipher.Length];
                    using var aes = new AesGcm(key, TagLength);
                    aes.Decrypt(nonce, cipher, tag, plain, aad);
                    return plain;
                }
                catch (CryptographicException)
                {
                    // Try next candidate directory or report unreadable.
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(key);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(secret);
            }
        }

        return null;
    }

    private static bool IsUnixEnvelope(ReadOnlySpan<byte> raw)
        => raw.Length >= MagicLength + NonceLength + TagLength + 2 && raw[..MagicLength].SequenceEqual(Magic);

    private static byte[] DeriveUnixKey(byte[] aad, byte[] secret)
    {
        var combined = new byte[aad.Length + 1 + secret.Length];
        try
        {
            aad.CopyTo(combined, 0);
            combined[aad.Length] = (byte)'|';
            secret.CopyTo(combined, aad.Length + 1);
            return SHA256.HashData(combined);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(combined);
        }
    }

    private static byte[] BuildMachinePrefix(string normalizedSave)
    {
        var machine = MachineEntropyOverrideForTests ?? HostMachineIdentity.MachineId;
        var folder = OperatingSystem.IsWindows() ? normalizedSave.ToLowerInvariant() : normalizedSave;
        return SHA256.HashData(Encoding.UTF8.GetBytes($"{Domain}|{machine}|{folder}"));
    }

    private static string NormalizeDirectory(string saveDirectory)
        => Path.TrimEndingDirectorySeparator(Path.GetFullPath(saveDirectory));

    private static string HashDirectory(string normalizedSave)
    {
        var text = OperatingSystem.IsWindows() ? normalizedSave.ToLowerInvariant() : normalizedSave;
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private sealed record StoredLoginsPayload(int Version, string SavePathHash, Dictionary<string, string> Passwords);

    private sealed record StoredFallbackNoticesPayload(Dictionary<string, DatabaseLoginFallbackNotice> Notices);
}

/// <summary>Host-visible AdminPanel notice recorded when per-season database logins fell back to the host login.</summary>
/// <param name="OccurredAtUtc">When the fallback happened.</param>
/// <param name="MessageEn">One plain sentence in English.</param>
/// <param name="MessageVi">One plain sentence in Vietnamese.</param>
public sealed record DatabaseLoginFallbackNotice(DateTimeOffset OccurredAtUtc, string MessageEn, string MessageVi);
