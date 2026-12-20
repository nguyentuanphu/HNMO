// <copyright file="MacOsCredentialStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>
/// Per-server credential storage backed by macOS Keychain via <c>/usr/bin/security -i</c>
/// (so secrets never appear in process command-line arguments) on macOS, or an authenticated
/// AES-256-GCM store with caller-scoped secret derivation for non-macOS CI/testing.
/// </summary>
public sealed class MacOsCredentialStore : ICredentialStore
{
    private const string KeychainServicePrefix = "org.hnmo.launcher.account";
    private const string MasterKeyAccount = "hnmo-credential-vault-v1";
    private readonly string _vaultDirectory;
    private readonly Func<string, string?>? _overrideSecretReader;
    private readonly Func<string, string, bool>? _overrideSecretWriter;

    /// <summary>
    /// Initializes a new instance of the <see cref="MacOsCredentialStore"/> class.
    /// </summary>
    /// <param name="vaultDirectory">Optional storage directory override.</param>
    /// <param name="overrideSecretReader">Optional secret reader hook for unit testing.</param>
    /// <param name="overrideSecretWriter">Optional secret writer hook for unit testing.</param>
    public MacOsCredentialStore(
        string? vaultDirectory = null,
        Func<string, string?>? overrideSecretReader = null,
        Func<string, string, bool>? overrideSecretWriter = null)
    {
        this._vaultDirectory = string.IsNullOrWhiteSpace(vaultDirectory)
            ? Path.Combine(HostProfileLoader.GetUserDataDirectory(), "credentials")
            : Path.GetFullPath(vaultDirectory);
        this._overrideSecretReader = overrideSecretReader;
        this._overrideSecretWriter = overrideSecretWriter;
    }

    /// <inheritdoc />
    public (string Username, string Password)? TryLoad(string serverKey)
    {
        if (string.IsNullOrWhiteSpace(serverKey))
        {
            return null;
        }

        var path = this.GetVaultFilePath(serverKey);
        if (!File.Exists(path))
        {
            return null;
        }

        var masterKey = this.GetOrCreateMasterKey(createIfMissing: false);
        if (masterKey is null)
        {
            return null;
        }

        try
        {
            var blob = File.ReadAllBytes(path);
            if (blob.Length < 29)
            {
                return null;
            }

            var nonce = blob.AsSpan(0, 12);
            var tag = blob.AsSpan(12, 16);
            var cipher = blob.AsSpan(28);
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(masterKey, 16))
            {
                aes.Decrypt(nonce, cipher, tag, plain);
            }

            using var doc = JsonDocument.Parse(plain);
            var root = doc.RootElement;
            var user = root.TryGetProperty("username", out var u) ? u.GetString() : null;
            var pass = root.TryGetProperty("password", out var p) ? p.GetString() : null;
            if (string.IsNullOrWhiteSpace(user) || string.IsNullOrEmpty(pass))
            {
                return null;
            }

            return (user, pass);
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public bool Save(string serverKey, string username, string password)
    {
        if (string.IsNullOrWhiteSpace(serverKey) || string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            return false;
        }

        var masterKey = this.GetOrCreateMasterKey(createIfMissing: true);
        if (masterKey is null)
        {
            return false;
        }

        try
        {
            Directory.CreateDirectory(this._vaultDirectory);
            RestrictDirectoryPermissions(this._vaultDirectory);

            var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                username = username.Trim(),
                password,
            }));

            var nonce = RandomNumberGenerator.GetBytes(12);
            var cipher = new byte[payloadBytes.Length];
            var tag = new byte[16];
            using (var aes = new AesGcm(masterKey, 16))
            {
                aes.Encrypt(nonce, payloadBytes, cipher, tag);
            }

            var blob = new byte[12 + 16 + cipher.Length];
            nonce.CopyTo(blob, 0);
            tag.CopyTo(blob, 12);
            cipher.CopyTo(blob, 28);

            var filePath = this.GetVaultFilePath(serverKey);
            var tmpPath = filePath + ".tmp";
            File.WriteAllBytes(tmpPath, blob);
            RestrictFilePermissions(tmpPath);
            File.Move(tmpPath, filePath, overwrite: true);
            RestrictFilePermissions(filePath);
            return true;
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public void Delete(string serverKey)
    {
        if (string.IsNullOrWhiteSpace(serverKey))
        {
            return;
        }

        var filePath = this.GetVaultFilePath(serverKey);
        if (File.Exists(filePath))
        {
            try
            {
                File.Delete(filePath);
            }
            catch (IOException)
            {
            }
        }
    }

    private static void RestrictDirectoryPermissions(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
        }
    }

    private static void RestrictFilePermissions(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
        }
    }

    private static string? ReadMacOsKeychainSecret(string service, string account)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/security",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("find-generic-password");
            psi.ArgumentList.Add("-s");
            psi.ArgumentList.Add(service);
            psi.ArgumentList.Add("-a");
            psi.ArgumentList.Add(account);
            psi.ArgumentList.Add("-w");

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            var output = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(3000);
            return proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(output) ? output : null;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool WriteMacOsKeychainSecret(string service, string account, string secret)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        // Feed the command via `security -i` stdin so the secret never appears in `ps` process arguments.
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/security",
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-i");

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return false;
            }

            var sanitizedSecret = secret.Replace("\"", string.Empty, StringComparison.Ordinal);
            proc.StandardInput.WriteLine($"add-generic-password -U -a \"{account}\" -s \"{service}\" -w \"{sanitizedSecret}\"");
            proc.StandardInput.Close();
            proc.WaitForExit(3000);
            return proc.ExitCode == 0;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            return false;
        }
    }

    private byte[]? GetOrCreateMasterKey(bool createIfMissing)
    {
        string? rawHex;
        if (this._overrideSecretReader is not null)
        {
            rawHex = this._overrideSecretReader(MasterKeyAccount);
            if (rawHex is null && createIfMissing && this._overrideSecretWriter is not null)
            {
                var created = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                if (this._overrideSecretWriter(MasterKeyAccount, created))
                {
                    rawHex = created;
                }
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            rawHex = ReadMacOsKeychainSecret(KeychainServicePrefix, MasterKeyAccount);
            if (rawHex is null && createIfMissing)
            {
                var created = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                if (WriteMacOsKeychainSecret(KeychainServicePrefix, MasterKeyAccount, created))
                {
                    rawHex = created;
                }
            }
        }
        else
        {
            // Headless / non-macOS test fallback: local vault master file with owner-only permissions.
            var keyFile = Path.Combine(this._vaultDirectory, ".vault-key");
            if (File.Exists(keyFile))
            {
                rawHex = File.ReadAllText(keyFile, Encoding.UTF8).Trim();
            }
            else if (createIfMissing)
            {
                Directory.CreateDirectory(this._vaultDirectory);
                rawHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                File.WriteAllText(keyFile, rawHex, Encoding.UTF8);
                RestrictFilePermissions(keyFile);
            }
            else
            {
                rawHex = null;
            }
        }

        if (string.IsNullOrWhiteSpace(rawHex))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromHexString(rawHex.Trim());
            return bytes.Length == 32 ? bytes : SHA256.HashData(bytes);
        }
        catch (FormatException)
        {
            return SHA256.HashData(Encoding.UTF8.GetBytes(rawHex));
        }
    }

    private string GetVaultFilePath(string serverKey)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(serverKey.Trim().ToLowerInvariant())))
            .ToLowerInvariant()[..24];
        return Path.Combine(this._vaultDirectory, $"acct-{hash}.vault");
    }
}
