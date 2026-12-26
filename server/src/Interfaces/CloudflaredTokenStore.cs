// <copyright file="CloudflaredTokenStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

/// <summary>
/// Persists the Cloudflare Tunnel token encrypted at rest outside <c>hnmo-settings.json</c>
/// using OS-protected, machine-bound storage:
/// <list type="bullet">
///   <item><description>Windows: DPAPI (<c>DataProtectionScope.LocalMachine</c>) with machine-GUID + folder-path entropy and owner-only ACL.</description></item>
///   <item><description>Linux/macOS: AES-256-GCM bound to OS machine identifier + folder path, written atomically with mode <c>0600</c>.</description></item>
/// </list>
/// Exposes only a write-only public API (<see cref="HasToken"/>, <see cref="SaveToken"/>, <see cref="ClearToken"/>);
/// reading the plaintext token for <c>TUNNEL_TOKEN</c> process launch is strictly <see langword="internal"/> to the bridge.
/// </summary>
public static class CloudflaredTokenStore
{
    /// <summary>Maximum permitted Cloudflare Tunnel token length.</summary>
    public const int MaxTokenLength = 2048;

    private const int CurrentVersion = 1;
    private const string DefaultStoreFolder = "cloudflared-tokens";
    private const string Domain = "HNMO-CLOUDFLARED-TOKEN-V1";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly object Sync = new();

    /// <summary>Gets or sets an isolated store directory override for unit tests.</summary>
    internal static string? StoreDirectoryOverrideForTests { get; set; }

    /// <summary>Gets or sets a machine entropy override for deterministic unit tests.</summary>
    internal static string? MachineEntropyOverrideForTests { get; set; }

    /// <summary>Validates that a candidate Cloudflare Tunnel token has a safe single-line format.</summary>
    /// <param name="token">Candidate token text.</param>
    /// <returns><see langword="true"/> when non-empty and free of whitespace, control chars, or quotes.</returns>
    public static bool IsValidTokenFormat(string? token)
    {
        var trimmed = token?.Trim();
        return !string.IsNullOrWhiteSpace(trimmed)
            && trimmed.Length <= MaxTokenLength
            && !trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '\'' || HostBrandSettings.IsDisallowedHiddenUnicode(c));
    }

    /// <summary>Returns whether a valid encrypted Cloudflare Tunnel token is saved for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <returns><see langword="true"/> when a saved token decrypts and validates cleanly.</returns>
    public static bool HasToken(string? saveDirectory)
        => TryReadToken(saveDirectory, out var token) && !string.IsNullOrWhiteSpace(token);

    /// <summary>Encrypts and atomically saves <paramref name="token"/> for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <param name="token">Cloudflare Tunnel token to persist encrypted at rest.</param>
    /// <returns><see langword="true"/> if saved cleanly; <see langword="false"/> on invalid input, symlink refusal, or I/O error.</returns>
    public static bool SaveToken(string? saveDirectory, string? token)
        => SaveScopedSecret(DefaultStoreFolder, Domain, saveDirectory, token);

    internal static bool SaveScopedSecret(string storeFolderName, string domain, string? saveDirectory, string? token)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory) || !IsValidTokenFormat(token))
        {
            return false;
        }

        var trimmedToken = token!.Trim();
        var normalizedSaveDir = NormalizeSaveDir(saveDirectory);
        var storeDir = ResolveStoreDirectory(storeFolderName);
        var filePath = ResolveRecordPath(storeDir, normalizedSaveDir);
        var entropy = BuildEntropy(domain, normalizedSaveDir);

        lock (Sync)
        {
            if (IsSymlinkOrReparsePoint(storeDir) || IsSymlinkOrReparsePoint(filePath))
            {
                return false;
            }

            var record = new TokenRecord
            {
                Version = CurrentVersion,
                Token = trimmedToken,
                UpdatedUtc = DateTime.UtcNow,
            };

            return TryWriteRecordAtomic(domain, storeDir, filePath, entropy, record);
        }
    }

    /// <summary>Deletes any saved encrypted Cloudflare Tunnel token for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <returns><see langword="true"/> if cleared or absent; <see langword="false"/> on symlink refusal or I/O failure.</returns>
    public static bool ClearToken(string? saveDirectory)
        => ClearScopedSecret(DefaultStoreFolder, saveDirectory);

    internal static bool ClearScopedSecret(string storeFolderName, string? saveDirectory)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return false;
        }

        var normalizedSaveDir = NormalizeSaveDir(saveDirectory);
        var storeDir = ResolveStoreDirectory(storeFolderName);
        var filePath = ResolveRecordPath(storeDir, normalizedSaveDir);

        lock (Sync)
        {
            if (IsSymlinkOrReparsePoint(storeDir) || IsSymlinkOrReparsePoint(filePath))
            {
                return false;
            }

            try
            {
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }

                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Reads and decrypts the saved Cloudflare Tunnel token strictly for passing via <c>TUNNEL_TOKEN</c>
    /// environment variable to the verified <c>cloudflared</c> child process.
    /// </summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <param name="token">Decrypted token when present and valid; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if a valid token was read; otherwise <see langword="false"/>.</returns>
    internal static bool TryReadToken(string? saveDirectory, out string? token)
        => TryReadScopedSecret(DefaultStoreFolder, Domain, saveDirectory, out token);

    internal static bool TryReadScopedSecret(string storeFolderName, string domain, string? saveDirectory, out string? token)
    {
        token = null;
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return false;
        }

        var normalizedSaveDir = NormalizeSaveDir(saveDirectory);
        var storeDir = ResolveStoreDirectory(storeFolderName);
        var filePath = ResolveRecordPath(storeDir, normalizedSaveDir);
        var entropy = BuildEntropy(domain, normalizedSaveDir);

        lock (Sync)
        {
            if (IsSymlinkOrReparsePoint(storeDir) || IsSymlinkOrReparsePoint(filePath) || !File.Exists(filePath))
            {
                return false;
            }

            if (!TryReadVerifiedRecord(domain, filePath, entropy, out var record)
                || record is not { Version: CurrentVersion }
                || !IsValidTokenFormat(record.Token))
            {
                return false;
            }

            token = record.Token.Trim();
            return true;
        }
    }

    private static string NormalizeSaveDir(string saveDirectory)
        => Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static string ResolveStoreDirectory(string storeFolderName)
    {
        if (!string.IsNullOrWhiteSpace(StoreDirectoryOverrideForTests))
        {
            var baseOverride = Path.GetFullPath(StoreDirectoryOverrideForTests);
            return string.Equals(storeFolderName, DefaultStoreFolder, StringComparison.Ordinal)
                ? baseOverride
                : Path.Combine(baseOverride, storeFolderName);
        }

        if (OperatingSystem.IsWindows())
        {
            var common = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HNMO", storeFolderName);
            try
            {
                Directory.CreateDirectory(common);
                return common;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HNMO", storeFolderName);
            }
        }

        var systemDir = $"/var/lib/hnmo/{storeFolderName}";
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
            return Path.Combine(baseDir, "hnmo", storeFolderName);
        }
    }

    private static string ResolveRecordPath(string storeDir, string normalizedSaveDir)
    {
        var pathBytes = Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? normalizedSaveDir.ToLowerInvariant() : normalizedSaveDir);
        var hash = Convert.ToHexStringLower(SHA256.HashData(pathBytes))[..24];
        var ext = OperatingSystem.IsWindows() ? ".bin" : ".json";
        return Path.Combine(storeDir, $"{hash}{ext}");
    }

    private static byte[] BuildEntropy(string domain, string normalizedSaveDir)
    {
        var machine = MachineEntropyOverrideForTests ?? HostMachineIdentity.MachineId;
        var folder = OperatingSystem.IsWindows() ? normalizedSaveDir.ToLowerInvariant() : normalizedSaveDir;
        return SHA256.HashData(Encoding.UTF8.GetBytes($"{domain}|{machine}|{folder}"));
    }

    private static bool IsSymlinkOrReparsePoint(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                return info.LinkTarget is not null
                    || (info.Attributes & FileAttributes.ReparsePoint) != 0
                    || File.ResolveLinkTarget(path, returnFinalTarget: false) is not null;
            }

            if (Directory.Exists(path))
            {
                var info = new DirectoryInfo(path);
                return info.LinkTarget is not null
                    || (info.Attributes & FileAttributes.ReparsePoint) != 0
                    || Directory.ResolveLinkTarget(path, returnFinalTarget: false) is not null;
            }

            return false;
        }
        catch
        {
            return true;
        }
    }

    private static bool TryReadVerifiedRecord(string domain, string filePath, byte[] entropy, out TokenRecord? record)
    {
        record = null;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var protectedBytes = File.ReadAllBytes(filePath);
                var plainBytes = ProtectedData.Unprotect(protectedBytes, entropy, DataProtectionScope.LocalMachine);
                record = JsonSerializer.Deserialize<TokenRecord>(plainBytes, JsonOptions);
                return record is { Version: CurrentVersion };
            }

            var wrapper = JsonSerializer.Deserialize<UnixEncryptedWrapper>(File.ReadAllText(filePath), JsonOptions);
            if (wrapper is null
                || string.IsNullOrWhiteSpace(wrapper.NonceBase64)
                || string.IsNullOrWhiteSpace(wrapper.TagBase64)
                || string.IsNullOrWhiteSpace(wrapper.CipherBase64))
            {
                return false;
            }

            var nonce = Convert.FromBase64String(wrapper.NonceBase64);
            var tag = Convert.FromBase64String(wrapper.TagBase64);
            var cipher = Convert.FromBase64String(wrapper.CipherBase64);
            if (nonce.Length != 12 || tag.Length != 16)
            {
                return false;
            }

            var plainBytesUnix = new byte[cipher.Length];
            using var aes = new AesGcm(entropy, tagSizeInBytes: 16);
            aes.Decrypt(nonce, cipher, tag, plainBytesUnix, Encoding.ASCII.GetBytes(domain));
            record = JsonSerializer.Deserialize<TokenRecord>(plainBytesUnix, JsonOptions);
            return record is { Version: CurrentVersion };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or FormatException or ArgumentException)
        {
            return false;
        }
    }

    private static bool TryWriteRecordAtomic(string domain, string storeDir, string filePath, byte[] entropy, TokenRecord record)
    {
        var tmpPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        var moved = false;
        try
        {
            Directory.CreateDirectory(storeDir);
            if (IsSymlinkOrReparsePoint(storeDir) || IsSymlinkOrReparsePoint(filePath) || IsSymlinkOrReparsePoint(tmpPath))
            {
                return false;
            }

            RestrictStoreDirectory(storeDir);
            var plainBytes = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);

            if (OperatingSystem.IsWindows())
            {
                var protectedBytes = ProtectedData.Protect(plainBytes, entropy, DataProtectionScope.LocalMachine);
                using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(protectedBytes);
                }

                RestrictWindowsFileOwnerOnly(tmpPath);
            }
            else
            {
                var nonce = RandomNumberGenerator.GetBytes(12);
                var cipher = new byte[plainBytes.Length];
                var tag = new byte[16];
                using (var aes = new AesGcm(entropy, tagSizeInBytes: 16))
                {
                    aes.Encrypt(nonce, plainBytes, cipher, tag, Encoding.ASCII.GetBytes(domain));
                }

                var wrapper = new UnixEncryptedWrapper
                {
                    NonceBase64 = Convert.ToBase64String(nonce),
                    TagBase64 = Convert.ToBase64String(tag),
                    CipherBase64 = Convert.ToBase64String(cipher),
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

            for (var attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    if (IsSymlinkOrReparsePoint(filePath))
                    {
                        return false;
                    }

                    File.Move(tmpPath, filePath, overwrite: true);
                    moved = true;
                    break;
                }
                catch (Exception ex) when (attempt < 7 && ex is IOException or UnauthorizedAccessException)
                {
                    System.Threading.Thread.Sleep((attempt + 1) * 10);
                }
            }

            return moved;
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

    private static void RestrictStoreDirectory(string storeDir)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                RestrictWindowsDirectoryOwnerOnly(storeDir);
            }
            else
            {
                File.SetUnixFileMode(storeDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or IdentityNotMappedException)
        {
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RestrictWindowsFileOwnerOnly(string filePath)
    {
        var ownerSid = WindowsIdentity.GetCurrent().User;
        if (ownerSid is null)
        {
            return;
        }

        var info = new FileInfo(filePath);
        var security = info.GetAccessControl();
        ClearAndGrantOwner(security, ownerSid, InheritanceFlags.None);
        info.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void RestrictWindowsDirectoryOwnerOnly(string directoryPath)
    {
        var ownerSid = WindowsIdentity.GetCurrent().User;
        if (ownerSid is null)
        {
            return;
        }

        var info = new DirectoryInfo(directoryPath);
        var security = info.GetAccessControl();
        ClearAndGrantOwner(security, ownerSid, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
        info.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void ClearAndGrantOwner(FileSystemSecurity security, SecurityIdentifier ownerSid, InheritanceFlags inheritance)
    {
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (FileSystemAccessRule rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
        {
            security.RemoveAccessRuleSpecific(rule);
        }

        security.AddAccessRule(new FileSystemAccessRule(ownerSid, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
    }

    private sealed class TokenRecord
    {
        public int Version { get; set; }

        public string Token { get; set; } = string.Empty;

        public DateTime UpdatedUtc { get; set; }
    }

    private sealed class UnixEncryptedWrapper
    {
        public string NonceBase64 { get; set; } = string.Empty;

        public string TagBase64 { get; set; } = string.Empty;

        public string CipherBase64 { get; set; } = string.Empty;
    }
}
