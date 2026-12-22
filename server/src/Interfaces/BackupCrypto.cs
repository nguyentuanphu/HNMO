// <copyright file="BackupCrypto.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

/// <summary>
/// Authenticated AES-256-GCM encryption for backup archives and database snapshots using an external key
/// that is never stored inside the backup archive itself.
/// </summary>
/// <remarks>
/// Key resolution order:
/// <list type="number">
///   <item><description><c>HNMO_BACKUP_KEY</c> environment variable (base64-encoded 32 bytes; empty, whitespace, or invalid values fail closed).</description></item>
///   <item><description>Machine-wide external key file outside <c>save/</c> (Windows: <c>%ProgramData%\HNMO\backup-key</c> protected with DPAPI <c>LocalMachine</c> and restricted ACL; Unix: <c>/var/lib/hnmo/backup-key</c> mode <c>0600</c> in a <c>0700</c> dir, falling back to a validated absolute non-temp <c>$XDG_STATE_HOME/hnmo/backup-key</c> or <c>~/.local/state/hnmo/backup-key</c>).</description></item>
/// </list>
/// Key bytes are never logged. Chunked streaming AEAD for very large database archives is tracked as a follow-up.
/// </remarks>
public static class BackupCrypto
{
    /// <summary>Environment variable carrying a base64-encoded 32-byte AES-256 backup key.</summary>
    public const string KeyEnvironmentVariableName = "HNMO_BACKUP_KEY";

    /// <summary>Expected key length in bytes (AES-256).</summary>
    public const int KeySizeBytes = 32;

    /// <summary>Current binary envelope format version.</summary>
    public const byte CurrentVersion = 1;

    /// <summary>AAD context identifier for <c>ControlOperations</c> backup archives.</summary>
    public const string BackupZipContext = "backup-zip";

    /// <summary>AAD context identifier for <c>DatabaseSnapshotService</c> snapshot archives.</summary>
    public const string DatabaseSnapshotContext = "db-snapshot";

    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const int HeaderSizeBytes = 9; // 8-byte magic + 1-byte version

    private static readonly byte[] Magic = "HNMOBK01"u8.ToArray();
    private static readonly byte[] DpapiEntropy = SHA256.HashData("HNMO-BACKUP-KEY-V1"u8);
    private static readonly object KeyFileLock = new();

    /// <summary>Gets or sets an isolated key-file path override for unit tests.</summary>
    internal static string? KeyFilePathOverrideForTests { get; set; }

    /// <summary>Gets or sets an environment-variable value override for unit tests (when non-null, overrides <c>HNMO_BACKUP_KEY</c>; empty/whitespace fails closed).</summary>
    internal static string? EnvKeyOverrideForTests { get; set; }

    /// <summary>Gets or sets whether unit tests should ignore the process <c>HNMO_BACKUP_KEY</c> when <see cref="EnvKeyOverrideForTests"/> is <see langword="null"/>.</summary>
    internal static bool IgnoreEnvForTests { get; set; }

    /// <summary>Returns whether the given bytes start with the encrypted backup envelope header.</summary>
    /// <param name="data">Leading bytes of the archive.</param>
    /// <returns><see langword="true"/> when the header matches <c>HNMOBK01</c>.</returns>
    public static bool IsEncrypted(ReadOnlySpan<byte> data)
    {
        return data.Length >= Magic.Length && data[..Magic.Length].SequenceEqual(Magic);
    }

    /// <summary>Checks whether a file on disk starts with the encrypted backup envelope header without reading the whole file.</summary>
    /// <param name="filePath">Path to the file.</param>
    /// <returns><see langword="true"/> when the file exists and starts with the envelope magic.</returns>
    public static bool IsEncryptedFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        try
        {
            Span<byte> header = stackalloc byte[Magic.Length];
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var read = fs.Read(header);
            return read == Magic.Length && IsEncrypted(header);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Reads what is in front of the ciphertext (header, nonce and tag). No two encrypted files share it.</summary>
    /// <param name="filePath">Path to the encrypted file.</param>
    /// <returns>The bytes as hexadecimal text.</returns>
    /// <exception cref="EndOfStreamException">The file is shorter than that.</exception>
    internal static string ReadEnvelopeStart(string filePath)
    {
        Span<byte> start = stackalloc byte[HeaderSizeBytes + NonceSizeBytes + TagSizeBytes];
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        stream.ReadExactly(start);
        return Convert.ToHexString(start);
    }

    /// <summary>Checks whether a seekable stream starts with the encrypted backup envelope header and restores its position.</summary>
    /// <param name="stream">Seekable stream to inspect.</param>
    /// <returns><see langword="true"/> when the stream starts with the envelope magic.</returns>
    public static bool IsEncryptedStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek)
        {
            throw new ArgumentException("Stream must be seekable to detect backup encryption.", nameof(stream));
        }

        var originalPosition = stream.Position;
        try
        {
            Span<byte> header = stackalloc byte[Magic.Length];
            var totalRead = 0;
            while (totalRead < header.Length)
            {
                var read = stream.Read(header[totalRead..]);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
            }

            return totalRead == Magic.Length && IsEncrypted(header);
        }
        finally
        {
            stream.Position = originalPosition;
        }
    }

    /// <summary>
    /// Attempts to resolve an already-configured external 32-byte key from <c>HNMO_BACKUP_KEY</c> or an existing
    /// machine-wide key file outside <c>save/</c>. Returns <see langword="null"/> when none is configured yet.
    /// </summary>
    /// <returns>The 32-byte key, or <see langword="null"/> if not configured.</returns>
    /// <exception cref="InvalidOperationException"><c>HNMO_BACKUP_KEY</c> is set to an empty, whitespace, invalid, or wrong-length value, or the key file path/permissions are unsafe.</exception>
    public static byte[]? TryResolveKey()
    {
        var envValue = EnvKeyOverrideForTests is not null
            ? EnvKeyOverrideForTests
            : (IgnoreEnvForTests ? null : Environment.GetEnvironmentVariable(KeyEnvironmentVariableName));
        if (envValue is not null)
        {
            if (string.IsNullOrWhiteSpace(envValue))
            {
                throw new InvalidOperationException($"The backup key in {KeyEnvironmentVariableName} is set but empty or whitespace.");
            }

            return ParseBase64Key(envValue, KeyEnvironmentVariableName);
        }

        var keyPath = ResolveKeyFilePath(createParentDirectory: false);
        if (keyPath is null || !File.Exists(keyPath))
        {
            return null;
        }

        return ReadKeyFile(keyPath);
    }

    /// <summary>
    /// Resolves the external 32-byte backup key, generating and persisting a new machine-wide key file outside
    /// <c>save/</c> when neither <c>HNMO_BACKUP_KEY</c> nor the key file exists yet.
    /// </summary>
    /// <returns>The 32-byte key.</returns>
    /// <exception cref="InvalidOperationException">No valid key could be resolved or persisted.</exception>
    public static byte[] ResolveOrCreateKey()
    {
        if (TryResolveKey() is { } existing)
        {
            return existing;
        }

        lock (KeyFileLock)
        {
            if (TryResolveKey() is { } raced)
            {
                return raced;
            }

            var newKey = RandomNumberGenerator.GetBytes(KeySizeBytes);
            try
            {
                var created = TryCreateKeyAtCandidatePaths(newKey, out var raceExistingPath);
                if (created)
                {
                    return (byte[])newKey.Clone();
                }

                if (raceExistingPath is not null)
                {
                    return ReadKeyFile(raceExistingPath);
                }

                throw new InvalidOperationException("Could not persist the external backup encryption key file.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(newKey);
            }
        }
    }

    /// <summary>Encrypts <paramref name="plaintext"/> using AES-256-GCM with a unique CSPRNG nonce and versioned AAD.</summary>
    /// <param name="plaintext">Plaintext archive bytes.</param>
    /// <param name="key">32-byte external encryption key.</param>
    /// <param name="context">Domain context bound into AAD (e.g. <see cref="BackupZipContext"/>).</param>
    /// <returns>Versioned encrypted envelope bytes.</returns>
    public static byte[] Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key, string context)
    {
        ValidateKey(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(context);

        var output = new byte[HeaderSizeBytes + NonceSizeBytes + TagSizeBytes + plaintext.Length];
        Magic.CopyTo(output);
        output[Magic.Length] = CurrentVersion;

        var nonce = output.AsSpan(HeaderSizeBytes, NonceSizeBytes);
        RandomNumberGenerator.Fill(nonce);

        var tag = output.AsSpan(HeaderSizeBytes + NonceSizeBytes, TagSizeBytes);
        var ciphertext = output.AsSpan(HeaderSizeBytes + NonceSizeBytes + TagSizeBytes);
        var aad = BuildAad(output.AsSpan(0, HeaderSizeBytes), context);

        using var aes = new AesGcm(key, TagSizeBytes);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);
        return output;
    }

    /// <summary>Decrypts and authenticates an encrypted backup envelope created by <see cref="Encrypt"/>.</summary>
    /// <param name="envelope">Encrypted envelope bytes.</param>
    /// <param name="key">32-byte external encryption key.</param>
    /// <param name="context">Expected domain context bound into AAD.</param>
    /// <returns>Verified plaintext bytes.</returns>
    /// <exception cref="InvalidDataException">The envelope header or version is invalid or truncated.</exception>
    /// <exception cref="CryptographicException">Authentication failed (wrong key, tampered ciphertext, or wrong context).</exception>
    public static byte[] Decrypt(ReadOnlySpan<byte> envelope, ReadOnlySpan<byte> key, string context)
    {
        ValidateKey(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(context);

        if (!IsEncrypted(envelope))
        {
            throw new InvalidDataException("The backup archive does not have a valid encrypted header.");
        }

        if (envelope.Length < HeaderSizeBytes + NonceSizeBytes + TagSizeBytes)
        {
            throw new InvalidDataException("The encrypted backup archive is truncated.");
        }

        var version = envelope[Magic.Length];
        if (version != CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported encrypted backup envelope version {version}.");
        }

        var nonce = envelope.Slice(HeaderSizeBytes, NonceSizeBytes);
        var tag = envelope.Slice(HeaderSizeBytes + NonceSizeBytes, TagSizeBytes);
        var ciphertext = envelope[(HeaderSizeBytes + NonceSizeBytes + TagSizeBytes)..];
        var plaintext = new byte[ciphertext.Length];
        var aad = BuildAad(envelope[..HeaderSizeBytes], context);

        try
        {
            using var aes = new AesGcm(key, TagSizeBytes);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, aad);
            return plaintext;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
    }

    /// <summary>Validates that a base64 string decodes to a 32-byte AES-256 key.</summary>
    /// <param name="base64Key">Base64-encoded key text.</param>
    /// <param name="sourceName">Diagnostic source name (never includes the key material).</param>
    /// <returns>Decoded 32-byte key.</returns>
    public static byte[] ParseBase64Key(string base64Key, string sourceName)
    {
        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(base64Key.Trim());
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException($"The backup key in {sourceName} is not valid base64.", ex);
        }

        if (decoded.Length != KeySizeBytes)
        {
            CryptographicOperations.ZeroMemory(decoded);
            throw new InvalidOperationException($"The backup key in {sourceName} must decode to exactly {KeySizeBytes} bytes.");
        }

        return decoded;
    }

    private static byte[] BuildAad(ReadOnlySpan<byte> header, string context)
    {
        var suffix = Encoding.UTF8.GetBytes($"|HNMO-BACKUP-AES256GCM-V1|{context}");
        var aad = new byte[header.Length + suffix.Length];
        header.CopyTo(aad);
        suffix.CopyTo(aad.AsSpan(header.Length));
        return aad;
    }

    private static void ValidateKey(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySizeBytes)
        {
            throw new ArgumentException($"Backup encryption key must be exactly {KeySizeBytes} bytes.", nameof(key));
        }
    }

    private static string? ResolveKeyFilePath(bool createParentDirectory)
    {
        if (!string.IsNullOrWhiteSpace(KeyFilePathOverrideForTests))
        {
            var overridePath = Path.GetFullPath(KeyFilePathOverrideForTests);
            var parent = Path.GetDirectoryName(overridePath);
            if (createParentDirectory && !string.IsNullOrEmpty(parent))
            {
                CreateRestrictedDirectory(parent);
            }

            return overridePath;
        }

        if (OperatingSystem.IsWindows())
        {
            var systemDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HNMO");
            var winSystemPath = Path.Combine(systemDir, "backup-key");
            if (!createParentDirectory)
            {
                if (File.Exists(winSystemPath))
                {
                    return winSystemPath;
                }

                var fallbackRead = ResolveWindowsUserFallbackPath();
                return fallbackRead is not null && File.Exists(fallbackRead) ? fallbackRead : winSystemPath;
            }

            try
            {
                CreateRestrictedDirectory(systemDir);
                return winSystemPath;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PrivilegeNotHeldException)
            {
                var fallbackPath = ResolveWindowsUserFallbackPath()
                    ?? throw new InvalidOperationException("Could not resolve a restricted path for the backup encryption key.", ex);
                var fallbackDir = Path.GetDirectoryName(fallbackPath);
                if (!string.IsNullOrEmpty(fallbackDir))
                {
                    CreateRestrictedDirectory(fallbackDir);
                }

                return fallbackPath;
            }
        }

        const string systemPath = "/var/lib/hnmo/backup-key";
        if (!createParentDirectory)
        {
            if (File.Exists(systemPath))
            {
                return systemPath;
            }

            var fallbackRead = ResolveUnixUserFallbackPath();
            return File.Exists(fallbackRead) ? fallbackRead : systemPath;
        }

        try
        {
            CreateRestrictedDirectory("/var/lib/hnmo");
            return systemPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var fallbackPath = ResolveUnixUserFallbackPath();
            var fallbackDir = Path.GetDirectoryName(fallbackPath);
            if (!string.IsNullOrEmpty(fallbackDir))
            {
                CreateRestrictedDirectory(fallbackDir);
            }

            return fallbackPath;
        }
    }

    private static string ResolveUnixUserFallbackPath()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        string baseDir;
        if (!string.IsNullOrWhiteSpace(xdg))
        {
            var trimmed = xdg.Trim();
            if (!Path.IsPathRooted(trimmed))
            {
                throw new InvalidOperationException("XDG_STATE_HOME must be an absolute path when resolving the backup key directory.");
            }

            RejectSymlinkIfExists(trimmed, "XDG_STATE_HOME");
            baseDir = Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar);
            if (baseDir.Length == 0)
            {
                baseDir = "/";
            }

            if (IsDisallowedTempRoot(baseDir))
            {
                throw new InvalidOperationException("Refusing to store backup encryption key under a temporary directory via XDG_STATE_HOME.");
            }

            if (!OperatingSystem.IsWindows() && Directory.Exists(baseDir))
            {
                var mode = File.GetUnixFileMode(baseDir);
                if ((mode & UnixFileMode.OtherWrite) != 0)
                {
                    throw new InvalidOperationException("Refusing to store backup encryption key inside a world-writable XDG_STATE_HOME directory.");
                }
            }
        }
        else
        {
            baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
        }

        var hnmoDir = Path.Combine(baseDir, "hnmo");
        RejectSymlinkIfExists(hnmoDir, "backup key directory");
        return Path.Combine(hnmoDir, "backup-key");
    }

    private static bool TryCreateKeyAtCandidatePaths(ReadOnlySpan<byte> newKey, out string? raceExistingPath)
    {
        raceExistingPath = null;
        if (!string.IsNullOrWhiteSpace(KeyFilePathOverrideForTests))
        {
            var overridePath = Path.GetFullPath(KeyFilePathOverrideForTests);
            var parent = Path.GetDirectoryName(overridePath);
            if (!string.IsNullOrEmpty(parent))
            {
                CreateRestrictedDirectory(parent);
            }

            if (TryWriteKeyFileOnce(overridePath, newKey))
            {
                return true;
            }

            if (File.Exists(overridePath))
            {
                raceExistingPath = overridePath;
            }

            return false;
        }

        var systemPath = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HNMO", "backup-key")
            : "/var/lib/hnmo/backup-key";
        var systemDir = Path.GetDirectoryName(systemPath)!;
        try
        {
            CreateRestrictedDirectory(systemDir);
            if (TryWriteKeyFileOnce(systemPath, newKey))
            {
                return true;
            }

            if (File.Exists(systemPath))
            {
                raceExistingPath = systemPath;
                return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PrivilegeNotHeldException)
        {
            // System directory cannot be created, restricted, or written without elevation; try user-private fallback.
        }

        var fallbackPath = OperatingSystem.IsWindows()
            ? ResolveWindowsUserFallbackPath()
            : ResolveUnixUserFallbackPath();
        if (fallbackPath is null)
        {
            return false;
        }

        var fallbackDir = Path.GetDirectoryName(fallbackPath);
        if (!string.IsNullOrEmpty(fallbackDir))
        {
            CreateRestrictedDirectory(fallbackDir);
        }

        if (TryWriteKeyFileOnce(fallbackPath, newKey))
        {
            return true;
        }

        if (File.Exists(fallbackPath))
        {
            raceExistingPath = fallbackPath;
        }

        return false;
    }

    private static string? ResolveWindowsUserFallbackPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            return null;
        }

        var hnmoDir = Path.Combine(localAppData, "HNMO");
        RejectSymlinkIfExists(hnmoDir, "backup key directory");
        return Path.Combine(hnmoDir, "backup-key");
    }

    internal static bool IsDisallowedTempRoot(string normalizedPath) =>
        string.Equals(normalizedPath, "/tmp", StringComparison.Ordinal)
        || normalizedPath.StartsWith("/tmp/", StringComparison.Ordinal)
        || string.Equals(normalizedPath, "/var/tmp", StringComparison.Ordinal)
        || normalizedPath.StartsWith("/var/tmp/", StringComparison.Ordinal)
        || string.Equals(normalizedPath, "/private/tmp", StringComparison.Ordinal)
        || normalizedPath.StartsWith("/private/tmp/", StringComparison.Ordinal)
        || string.Equals(normalizedPath, "/private/var/tmp", StringComparison.Ordinal)
        || normalizedPath.StartsWith("/private/var/tmp/", StringComparison.Ordinal)
        || string.Equals(normalizedPath, "/var/folders", StringComparison.Ordinal)
        || normalizedPath.StartsWith("/var/folders/", StringComparison.Ordinal)
        || string.Equals(normalizedPath, "/private/var/folders", StringComparison.Ordinal)
        || normalizedPath.StartsWith("/private/var/folders/", StringComparison.Ordinal);

    private static void RejectSymlinkIfExists(string path, string description)
    {
        var fullPath = Path.GetFullPath(path);
        var current = fullPath;
        while (!string.IsNullOrEmpty(current))
        {
            // On macOS, /var is a system-owned symlink to /private/var; temp roots under /var/tmp and /var/folders are already rejected.
            if (!(OperatingSystem.IsMacOS() && string.Equals(current, "/var", StringComparison.Ordinal)))
            {
                RejectSinglePathIfSymlink(current, description);
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = parent;
        }
    }

    private static void RejectSinglePathIfSymlink(string path, string description)
    {
        var fileInfo = new FileInfo(path);
        var dirInfo = new DirectoryInfo(path);
        var attrs = fileInfo.Attributes;
        if (attrs == (FileAttributes)(-1))
        {
            if (fileInfo.LinkTarget is not null || dirInfo.LinkTarget is not null)
            {
                throw new InvalidOperationException($"Refusing to use symlink for {description}.");
            }

            return;
        }

        if (fileInfo.LinkTarget is not null
            || dirInfo.LinkTarget is not null
            || (attrs & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException($"Refusing to use symlink or reparse point for {description}.");
        }
    }

    private static void CreateRestrictedDirectory(string directoryPath)
    {
        var existed = Directory.Exists(directoryPath);
        if (existed)
        {
            RejectSymlinkIfExists(directoryPath, "backup key directory");
            if (OperatingSystem.IsWindows())
            {
                ApplyRestrictedWindowsDirectoryAcl(new DirectoryInfo(directoryPath));
            }
            else
            {
                const UnixFileMode forbidden = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
                    | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
                var mode = File.GetUnixFileMode(directoryPath);
                if ((mode & forbidden) != 0)
                {
                    File.SetUnixFileMode(
                        directoryPath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }

            return;
        }

        if (OperatingSystem.IsWindows())
        {
            var parent = Path.GetDirectoryName(directoryPath);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
            {
                Directory.CreateDirectory(parent);
            }

            FileSystemAclExtensions.CreateDirectory(BuildRestrictedWindowsDirectorySecurity(), directoryPath);
        }
        else
        {
            Directory.CreateDirectory(directoryPath);
            File.SetUnixFileMode(
                directoryPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [SupportedOSPlatform("windows")]
    private static DirectorySecurity BuildRestrictedWindowsDirectorySecurity()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        if (WindowsIdentity.GetCurrent().User is { } currentUser)
        {
            security.AddAccessRule(new FileSystemAccessRule(currentUser, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        }

        return security;
    }

    [SupportedOSPlatform("windows")]
    private static FileSecurity BuildRestrictedWindowsFileSecurity()
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        if (WindowsIdentity.GetCurrent().User is { } currentUser)
        {
            security.AddAccessRule(new FileSystemAccessRule(currentUser, FileSystemRights.FullControl, AccessControlType.Allow));
        }

        return security;
    }

    [SupportedOSPlatform("windows")]
    private static void ApplyRestrictedWindowsDirectoryAcl(DirectoryInfo directory)
    {
        directory.SetAccessControl(BuildRestrictedWindowsDirectorySecurity());
    }

    [SupportedOSPlatform("windows")]
    private static void EnsureSafeWindowsKeyFileAcl(string keyPath)
    {
        var security = new FileInfo(keyPath).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        EnsureSafeWindowsSecurity(security, "backup encryption key file");
    }

    [SupportedOSPlatform("windows")]
    private static void EnsureSafeWindowsDirectoryAcl(string directoryPath)
    {
        var security = new DirectoryInfo(directoryPath).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        EnsureSafeWindowsSecurity(security, "backup encryption key directory");
    }

    [SupportedOSPlatform("windows")]
    private static void EnsureSafeWindowsSecurity(FileSystemSecurity security, string description)
    {
        var localSystem = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var currentUser = WindowsIdentity.GetCurrent().User;
        var owner = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        if (owner is null || !IsAllowedWindowsPrincipal(owner, localSystem, administrators, currentUser))
        {
            throw new InvalidOperationException($"Refusing to load {description} because its owner '{owner?.Value ?? "<unknown>"}' is not trusted.");
        }

        const FileSystemRights unsafeRights =
            FileSystemRights.ReadData
            | FileSystemRights.ReadExtendedAttributes
            | FileSystemRights.ReadAttributes
            | FileSystemRights.ReadPermissions
            | FileSystemRights.WriteData
            | FileSystemRights.AppendData
            | FileSystemRights.WriteExtendedAttributes
            | FileSystemRights.WriteAttributes
            | FileSystemRights.Delete
            | FileSystemRights.ChangePermissions
            | FileSystemRights.TakeOwnership;
        const uint genericReadWriteAll = 0x80000000u | 0x40000000u | 0x10000000u;

        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier));
        foreach (AuthorizationRule rule in rules)
        {
            if (rule is not FileSystemAccessRule fsRule || fsRule.AccessControlType != AccessControlType.Allow)
            {
                continue;
            }

            if (fsRule.IdentityReference is not SecurityIdentifier sid)
            {
                throw new InvalidOperationException($"Refusing to load {description} because its ACL contains an unrecognized identity.");
            }

            if (IsAllowedWindowsPrincipal(sid, localSystem, administrators, currentUser))
            {
                continue;
            }

            if ((fsRule.FileSystemRights & unsafeRights) != 0
                || ((uint)fsRule.FileSystemRights & genericReadWriteAll) != 0)
            {
                throw new InvalidOperationException($"Refusing to load {description} because its ACL grants unsafe access to SID '{sid.Value}'.");
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool IsAllowedWindowsPrincipal(
        SecurityIdentifier sid,
        SecurityIdentifier localSystem,
        SecurityIdentifier administrators,
        SecurityIdentifier? currentUser) =>
        sid == localSystem
        || sid == administrators
        || (currentUser is not null && sid == currentUser);

    private static byte[] ReadKeyFile(string keyPath)
    {
        var parent = Path.GetDirectoryName(keyPath);
        if (!string.IsNullOrEmpty(parent))
        {
            RejectSymlinkIfExists(parent, "backup key directory");
        }

        RejectSymlinkIfExists(keyPath, "backup key file");
        if (OperatingSystem.IsWindows())
        {
            if (!string.IsNullOrEmpty(parent))
            {
                EnsureSafeWindowsDirectoryAcl(parent);
            }

            EnsureSafeWindowsKeyFileAcl(keyPath);
        }
        else
        {
            const UnixFileMode forbidden = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if (!string.IsNullOrEmpty(parent) && (File.GetUnixFileMode(parent) & forbidden) != 0)
            {
                throw new InvalidOperationException("Refusing to load backup encryption key file because its parent directory is accessible to group or other users.");
            }

            var mode = File.GetUnixFileMode(keyPath);
            if ((mode & forbidden) != 0)
            {
                throw new InvalidOperationException("Refusing to load backup encryption key file because it is accessible to group or other users.");
            }
        }

        var raw = File.ReadAllBytes(keyPath);
        var clearRaw = true;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var unprotected = ProtectedData.Unprotect(raw, DpapiEntropy, DataProtectionScope.LocalMachine);
                if (unprotected.Length != KeySizeBytes)
                {
                    CryptographicOperations.ZeroMemory(unprotected);
                    throw new InvalidOperationException("The stored backup encryption key file has an invalid length.");
                }

                return unprotected;
            }

            if (raw.Length == KeySizeBytes)
            {
                clearRaw = false;
                return raw;
            }

            var text = Encoding.UTF8.GetString(raw).Trim();
            return ParseBase64Key(text, keyPath);
        }
        finally
        {
            if (clearRaw)
            {
                CryptographicOperations.ZeroMemory(raw);
            }
        }
    }

    private static bool TryWriteKeyFileOnce(string keyPath, ReadOnlySpan<byte> key)
    {
        var tmpPath = $"{keyPath}.{Guid.NewGuid():N}.tmp";
        var moved = false;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var keyCopy = key.ToArray();
                byte[]? protectedBytes = null;
                try
                {
                    protectedBytes = ProtectedData.Protect(keyCopy, DpapiEntropy, DataProtectionScope.LocalMachine);
                    var fileSecurity = BuildRestrictedWindowsFileSecurity();
                    using var fs = FileSystemAclExtensions.Create(
                        new FileInfo(tmpPath),
                        FileMode.CreateNew,
                        FileSystemRights.Write,
                        FileShare.None,
                        bufferSize: 4096,
                        FileOptions.None,
                        fileSecurity);
                    fs.Write(protectedBytes);
                    fs.Flush(flushToDisk: true);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(keyCopy);
                    if (protectedBytes is not null)
                    {
                        CryptographicOperations.ZeroMemory(protectedBytes);
                    }
                }
            }
            else
            {
                var keyCopy = key.ToArray();
                try
                {
                    var opts = new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew,
                        Access = FileAccess.Write,
                        Share = FileShare.None,
                        UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    };
                    using var fs = new FileStream(tmpPath, opts);
                    fs.Write(keyCopy);
                    fs.Flush(flushToDisk: true);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(keyCopy);
                }
            }

            File.Move(tmpPath, keyPath, overwrite: false);
            moved = true;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or PrivilegeNotHeldException)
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
