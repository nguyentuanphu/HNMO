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
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Per-server credential storage backed by macOS Keychain via <c>/usr/bin/security -i</c>
/// (so secrets do not appear in process command-line arguments) on macOS, or an authenticated
/// AES-256-GCM store backed by an injected runner for testing. Creates a new Keychain master key
/// only when Keychain explicitly reports the item is not found, and never overwrites an existing entry
/// when Keychain is locked, denied, or timed out.
/// </summary>
public sealed class MacOsCredentialStore : ICredentialStore
{
    private const string KeychainServicePrefix = "org.hnmo.launcher.account";
    private const string MasterKeyAccount = "hnmo-credential-vault-v1";
    private const int ExitCodeItemNotFound = 44;
    private const int ExitCodeInteractionNotAllowed = 36;
    private const int ExitCodeUserCanceled = 128;
    private const int ExitCodeDuplicateItem = 45;
    private const int MaxIdentifierLength = 128;

    private static readonly TimeSpan DefaultOperationTimeout = TimeSpan.FromSeconds(5);

    private readonly string _vaultDirectory;
    private readonly IMacOsKeychainRunner? _keychainRunner;
    private readonly TimeSpan _operationTimeout;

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
        this._vaultDirectory = ResolveVaultDirectory(vaultDirectory);
        this._operationTimeout = DefaultOperationTimeout;
        this._keychainRunner = overrideSecretReader is not null
            ? new DelegateKeychainRunner(overrideSecretReader, overrideSecretWriter)
            : null;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MacOsCredentialStore"/> class with an injected Keychain runner.
    /// </summary>
    /// <param name="vaultDirectory">Optional storage directory override.</param>
    /// <param name="keychainRunner">Injected Keychain stand-in runner.</param>
    /// <param name="operationTimeout">Optional timeout applied to helper calls.</param>
    public MacOsCredentialStore(
        string? vaultDirectory,
        IMacOsKeychainRunner keychainRunner,
        TimeSpan? operationTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(keychainRunner);
        this._vaultDirectory = ResolveVaultDirectory(vaultDirectory);
        this._keychainRunner = keychainRunner;
        this._operationTimeout = operationTimeout is { } t && t > TimeSpan.Zero ? t : DefaultOperationTimeout;
    }

    /// <summary>
    /// Escapes a single argument for <c>/usr/bin/security -i</c> double-quoted interactive stdin input.
    /// Rejects NUL, CR, and LF characters so interactive input remains a single command line.
    /// </summary>
    /// <param name="value">Input argument text.</param>
    /// <returns>Quoted, escaped argument string.</returns>
    public static string EscapeInteractiveArgument(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Contains('\0', StringComparison.Ordinal) ||
            value.Contains('\r', StringComparison.Ordinal) ||
            value.Contains('\n', StringComparison.Ordinal))
        {
            throw new ArgumentException("Interactive Keychain argument must not contain control line breaks or NUL.", nameof(value));
        }

        var sb = new StringBuilder(value.Length + 4);
        sb.Append('"');
        foreach (var ch in value)
        {
            if (ch is '\\' or '"')
            {
                sb.Append('\\');
            }

            sb.Append(ch);
        }

        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>
    /// Builds the interactive <c>security -i</c> command line for creating a new generic-password entry
    /// without <c>-U</c> so an existing Keychain entry is never overwritten.
    /// </summary>
    /// <param name="service">Validated Keychain service name.</param>
    /// <param name="account">Validated Keychain account name.</param>
    /// <param name="secret">Secret value to store.</param>
    /// <returns>Single-line <c>add-generic-password</c> command string.</returns>
    public static string BuildAddGenericPasswordCommand(string service, string account, string secret)
    {
        if (!IsSafeIdentifier(service))
        {
            throw new ArgumentException("Keychain service identifier contains unsupported characters.", nameof(service));
        }

        if (!IsSafeIdentifier(account))
        {
            throw new ArgumentException("Keychain account identifier contains unsupported characters.", nameof(account));
        }

        if (string.IsNullOrEmpty(secret))
        {
            throw new ArgumentException("Keychain secret must not be empty.", nameof(secret));
        }

        return $"add-generic-password -a {EscapeInteractiveArgument(account)} -s {EscapeInteractiveArgument(service)} -w {EscapeInteractiveArgument(secret)}";
    }

    /// <summary>
    /// Creates a <see cref="IMacOsKeychainRunner"/> backed by <c>/usr/bin/security</c> (or a custom executable path for testing).
    /// </summary>
    /// <param name="timeout">Maximum duration allowed per helper invocation before termination.</param>
    /// <param name="securityExecutablePath">Optional executable path override (defaults to <c>/usr/bin/security</c>).</param>
    /// <returns>Configured runner instance.</returns>
    public static IMacOsKeychainRunner CreateProcessKeychainRunner(
        TimeSpan? timeout = null,
        string securityExecutablePath = "/usr/bin/security") =>
        new SecurityCliKeychainRunner(
            timeout is { } t && t > TimeSpan.Zero ? t : DefaultOperationTimeout,
            string.IsNullOrWhiteSpace(securityExecutablePath) ? "/usr/bin/security" : securityExecutablePath);

    /// <summary>
    /// Classifies the result of reading a secret from <c>/usr/bin/security find-generic-password</c>.
    /// </summary>
    /// <param name="processResult">Captured helper process result.</param>
    /// <returns>Structured <see cref="KeychainReadResult"/>.</returns>
    public static KeychainReadResult ClassifyReadResult(HelperProcessResult processResult)
    {
        ArgumentNullException.ThrowIfNull(processResult);
        if (processResult.TimedOut)
        {
            return new KeychainReadResult(CredentialStoreStatus.TimedOut, null, null, "Keychain read timed out.");
        }

        var exitCode = processResult.ExitCode ?? -1;
        var stdout = processResult.StandardOutput.Trim();
        var stderr = processResult.StandardError.Trim();

        if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
        {
            return new KeychainReadResult(CredentialStoreStatus.Found, stdout, exitCode);
        }

        if (exitCode == ExitCodeItemNotFound ||
            ContainsAny(stderr, "could not be found", "errSecItemNotFound", "-25300"))
        {
            return new KeychainReadResult(CredentialStoreStatus.NotFound, null, exitCode, NullIfEmpty(stderr));
        }

        if (exitCode == ExitCodeInteractionNotAllowed ||
            ContainsAny(stderr, "interaction is not allowed", "keychain is locked", "errSecInteractionNotAllowed", "-25308", "not available", "-25291"))
        {
            return new KeychainReadResult(CredentialStoreStatus.Locked, null, exitCode, NullIfEmpty(stderr));
        }

        if (exitCode == ExitCodeUserCanceled ||
            ContainsAny(stderr, "user canceled", "user cancelled", "errSecUserCanceled", "-128", "denied", "not permitted", "auth failed", "errSecAuthFailed", "-25293"))
        {
            return new KeychainReadResult(CredentialStoreStatus.Denied, null, exitCode, NullIfEmpty(stderr));
        }

        return new KeychainReadResult(
            CredentialStoreStatus.Error,
            null,
            exitCode,
            NullIfEmpty(stderr) ?? $"Unexpected Keychain read exit code {exitCode}.");
    }

    /// <summary>
    /// Classifies the result of writing a secret via <c>/usr/bin/security -i</c>, inspecting stderr
    /// even when the interactive process exits with code <c>0</c>.
    /// </summary>
    /// <param name="processResult">Captured helper process result.</param>
    /// <returns>Structured <see cref="KeychainWriteResult"/>.</returns>
    public static KeychainWriteResult ClassifyWriteResult(HelperProcessResult processResult)
    {
        ArgumentNullException.ThrowIfNull(processResult);
        if (processResult.TimedOut)
        {
            return new KeychainWriteResult(CredentialStoreStatus.TimedOut, null, "Keychain write timed out.");
        }

        var exitCode = processResult.ExitCode ?? -1;
        var stderr = processResult.StandardError.Trim();

        if (exitCode == ExitCodeDuplicateItem ||
            ContainsAny(stderr, "already exists", "errSecDuplicateItem", "-25299"))
        {
            return new KeychainWriteResult(CredentialStoreStatus.Error, exitCode, NullIfEmpty(stderr) ?? "Keychain item already exists.");
        }

        if (exitCode == ExitCodeInteractionNotAllowed ||
            ContainsAny(stderr, "interaction is not allowed", "keychain is locked", "errSecInteractionNotAllowed", "-25308", "not available", "-25291"))
        {
            return new KeychainWriteResult(CredentialStoreStatus.Locked, exitCode, NullIfEmpty(stderr));
        }

        if (exitCode == ExitCodeUserCanceled ||
            ContainsAny(stderr, "user canceled", "user cancelled", "errSecUserCanceled", "-128", "denied", "not permitted", "auth failed", "errSecAuthFailed", "-25293"))
        {
            return new KeychainWriteResult(CredentialStoreStatus.Denied, exitCode, NullIfEmpty(stderr));
        }

        if (ContainsAny(stderr, "error:", "seckeychain", "could not", "failed", "unknown command"))
        {
            return new KeychainWriteResult(CredentialStoreStatus.Error, exitCode, NullIfEmpty(stderr));
        }

        if (exitCode == 0)
        {
            return new KeychainWriteResult(CredentialStoreStatus.Saved, exitCode);
        }

        return new KeychainWriteResult(
            CredentialStoreStatus.Error,
            exitCode,
            NullIfEmpty(stderr) ?? $"Unexpected Keychain write exit code {exitCode}.");
    }

    /// <summary>
    /// Executes a helper process with concurrent stdout and stderr draining, optional stdin input,
    /// and a strict timeout that terminates the process tree before returning.
    /// </summary>
    /// <param name="startInfo">Prepared <see cref="ProcessStartInfo"/>.</param>
    /// <param name="standardInput">Optional line sent to standard input before closing it.</param>
    /// <param name="timeout">Maximum duration to wait before killing the process.</param>
    /// <param name="cancellationToken">Caller cancellation token.</param>
    /// <returns>Captured <see cref="HelperProcessResult"/>.</returns>
    public static async Task<HelperProcessResult> RunHelperProcessAsync(
        ProcessStartInfo startInfo,
        string? standardInput,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        var effectiveTimeout = timeout > TimeSpan.Zero ? timeout : DefaultOperationTimeout;

        using var proc = Process.Start(startInfo);
        if (proc is null)
        {
            return new HelperProcessResult(TimedOut: false, ExitCode: null, string.Empty, "Failed to start helper process.");
        }

        var stdoutTask = startInfo.RedirectStandardOutput
            ? proc.StandardOutput.ReadToEndAsync()
            : Task.FromResult(string.Empty);
        var stderrTask = startInfo.RedirectStandardError
            ? proc.StandardError.ReadToEndAsync()
            : Task.FromResult(string.Empty);

        if (standardInput is not null && startInfo.RedirectStandardInput)
        {
            try
            {
                await proc.StandardInput.WriteLineAsync(standardInput).ConfigureAwait(false);
                await proc.StandardInput.FlushAsync().ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
            }
            finally
            {
                try
                {
                    proc.StandardInput.Close();
                }
                catch (Exception exception) when (exception is IOException or ObjectDisposedException)
                {
                }
            }
        }

        using var timeoutCts = new CancellationTokenSource(effectiveTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        try
        {
            await proc.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKillProcess(proc);
            await DrainProcessExitAsync(proc).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested && !timeoutCts.IsCancellationRequested)
            {
                throw;
            }

            var partialErr = await BoundedReadAsync(stderrTask, TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
            var partialOut = await BoundedReadAsync(stdoutTask, TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
            return new HelperProcessResult(
                TimedOut: true,
                ExitCode: null,
                partialOut,
                string.IsNullOrWhiteSpace(partialErr) ? "Helper process timed out." : partialErr);
        }

        var stdout = await BoundedReadAsync(stdoutTask, TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        var stderr = await BoundedReadAsync(stderrTask, TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        return new HelperProcessResult(TimedOut: false, proc.ExitCode, stdout, stderr);
    }

    /// <summary>
    /// Asynchronously reads saved credentials for <paramref name="serverKey"/> and reports the detailed Keychain status.
    /// </summary>
    /// <param name="serverKey">Canonical server key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Structured <see cref="CredentialLoadResult"/>.</returns>
    public async Task<CredentialLoadResult> TryLoadAsync(string serverKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serverKey))
        {
            return new CredentialLoadResult(CredentialStoreStatus.NotFound);
        }

        var path = this.GetVaultFilePath(serverKey);
        if (!File.Exists(path))
        {
            return new CredentialLoadResult(CredentialStoreStatus.NotFound);
        }

        var keyResult = await this.GetOrCreateMasterKeyAsync(createIfMissing: false, cancellationToken).ConfigureAwait(false);
        if (keyResult.MasterKey is null)
        {
            return new CredentialLoadResult(keyResult.Status, null, keyResult.ErrorDetail);
        }

        try
        {
            var blob = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            if (blob.Length < 29)
            {
                return new CredentialLoadResult(CredentialStoreStatus.Error, null, "Saved credential vault file is truncated.");
            }

            var nonce = blob.AsSpan(0, 12);
            var tag = blob.AsSpan(12, 16);
            var cipher = blob.AsSpan(28);
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(keyResult.MasterKey, 16))
            {
                aes.Decrypt(nonce, cipher, tag, plain);
            }

            using var doc = JsonDocument.Parse(plain);
            var root = doc.RootElement;
            var user = root.TryGetProperty("username", out var u) ? u.GetString() : null;
            var pass = root.TryGetProperty("password", out var p) ? p.GetString() : null;
            if (string.IsNullOrWhiteSpace(user) || string.IsNullOrEmpty(pass))
            {
                return new CredentialLoadResult(CredentialStoreStatus.Error, null, "Saved credential vault payload is empty.");
            }

            return new CredentialLoadResult(CredentialStoreStatus.Found, (user, pass));
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or JsonException or UnauthorizedAccessException)
        {
            return new CredentialLoadResult(CredentialStoreStatus.Error, null, exception.Message);
        }
    }

    /// <summary>
    /// Asynchronously encrypts and saves credentials for <paramref name="serverKey"/>, creating a Keychain master key
    /// only when Keychain explicitly reports <see cref="CredentialStoreStatus.NotFound"/>.
    /// Existing vault files are left untouched if Keychain is locked, denied, timed out, or unavailable.
    /// </summary>
    /// <param name="serverKey">Canonical server key.</param>
    /// <param name="username">Account username.</param>
    /// <param name="password">Account password.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Structured <see cref="CredentialSaveResult"/>.</returns>
    public async Task<CredentialSaveResult> SaveAsync(
        string serverKey,
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serverKey) || string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            return new CredentialSaveResult(CredentialStoreStatus.Error, Saved: false, "Username and password are required.");
        }

        var keyResult = await this.GetOrCreateMasterKeyAsync(createIfMissing: true, cancellationToken).ConfigureAwait(false);
        if (keyResult.MasterKey is null)
        {
            return new CredentialSaveResult(keyResult.Status, Saved: false, keyResult.ErrorDetail);
        }

        string? tmpPath = null;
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
            using (var aes = new AesGcm(keyResult.MasterKey, 16))
            {
                aes.Encrypt(nonce, payloadBytes, cipher, tag);
            }

            var blob = new byte[12 + 16 + cipher.Length];
            nonce.CopyTo(blob, 0);
            tag.CopyTo(blob, 12);
            cipher.CopyTo(blob, 28);

            var filePath = this.GetVaultFilePath(serverKey);
            tmpPath = filePath + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
            await WriteOwnerOnlyFileAsync(tmpPath, blob, cancellationToken).ConfigureAwait(false);
            File.Move(tmpPath, filePath, overwrite: true);
            RestrictFilePermissions(filePath);
            return new CredentialSaveResult(CredentialStoreStatus.Saved, Saved: true);
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException)
        {
            if (tmpPath is not null)
            {
                TryDeleteQuietly(tmpPath);
            }

            return new CredentialSaveResult(CredentialStoreStatus.Error, Saved: false, exception.Message);
        }
    }

    /// <inheritdoc />
    public (string Username, string Password)? TryLoad(string serverKey)
    {
        // Offload to thread pool so legacy synchronous callers never deadlock a UI synchronization context.
#pragma warning disable VSTHRD002
        var result = Task.Run(() => this.TryLoadAsync(serverKey)).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        return result.Status == CredentialStoreStatus.Found ? result.Credentials : null;
    }

    /// <inheritdoc />
    public bool Save(string serverKey, string username, string password)
    {
#pragma warning disable VSTHRD002
        var result = Task.Run(() => this.SaveAsync(serverKey, username, password)).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        return result.Saved;
    }

    /// <inheritdoc />
    public void Delete(string serverKey)
    {
        if (string.IsNullOrWhiteSpace(serverKey))
        {
            return;
        }

        var filePath = this.GetVaultFilePath(serverKey);
        TryDeleteQuietly(filePath);
    }

    private static string ResolveVaultDirectory(string? vaultDirectory) =>
        string.IsNullOrWhiteSpace(vaultDirectory)
            ? Path.Combine(HostProfileLoader.GetUserDataDirectory(), "credentials")
            : Path.GetFullPath(vaultDirectory);

    private static bool IsSafeIdentifier(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxIdentifierLength)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not '.' and not '_' and not '-')
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        if (string.IsNullOrEmpty(haystack))
        {
            return false;
        }

        foreach (var needle in needles)
        {
            if (haystack.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void TryKillProcess(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
        }
    }

    private static async Task DrainProcessExitAsync(Process proc)
    {
        try
        {
            using var drainCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await proc.WaitForExitAsync(drainCts.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or InvalidOperationException)
        {
        }
    }

    private static async Task<string> BoundedReadAsync(Task<string> readTask, TimeSpan waitLimit)
    {
        try
        {
            var finished = await Task.WhenAny(readTask, Task.Delay(waitLimit)).ConfigureAwait(false);
            if (ReferenceEquals(finished, readTask))
            {
                return await readTask.ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException)
        {
        }

        return string.Empty;
    }

    private static async Task WriteOwnerOnlyFileAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using var fs = new FileStream(path, options);
        await fs.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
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

    private static void TryDeleteQuietly(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static byte[] DecodeMasterKey(string rawHex)
    {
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

    private async Task<MasterKeyResult> GetOrCreateMasterKeyAsync(bool createIfMissing, CancellationToken cancellationToken)
    {
        var runner = this._keychainRunner;
        if (runner is null)
        {
            if (!OperatingSystem.IsMacOS())
            {
                return new MasterKeyResult(CredentialStoreStatus.Unavailable, null, "No OS Keychain available on this platform.");
            }

            runner = new SecurityCliKeychainRunner(this._operationTimeout, "/usr/bin/security");
        }

        var read = await runner.ReadSecretAsync(KeychainServicePrefix, MasterKeyAccount, cancellationToken).ConfigureAwait(false);
        if (read.Status == CredentialStoreStatus.Found && !string.IsNullOrWhiteSpace(read.Secret))
        {
            return new MasterKeyResult(CredentialStoreStatus.Found, DecodeMasterKey(read.Secret));
        }

        // Only create a new key when Keychain explicitly reports the entry is missing.
        if (read.Status != CredentialStoreStatus.NotFound)
        {
            return new MasterKeyResult(read.Status, null, read.ErrorDetail);
        }

        if (!createIfMissing)
        {
            return new MasterKeyResult(CredentialStoreStatus.NotFound, null, read.ErrorDetail);
        }

        var createdHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var write = await runner.WriteSecretAsync(KeychainServicePrefix, MasterKeyAccount, createdHex, cancellationToken).ConfigureAwait(false);
        if (write.Status != CredentialStoreStatus.Saved)
        {
            return new MasterKeyResult(write.Status, null, write.ErrorDetail);
        }

        return new MasterKeyResult(CredentialStoreStatus.Saved, DecodeMasterKey(createdHex));
    }

    private string GetVaultFilePath(string serverKey)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(serverKey.Trim().ToLowerInvariant())))
            .ToLowerInvariant()[..24];
        return Path.Combine(this._vaultDirectory, $"acct-{hash}.vault");
    }

    private sealed record MasterKeyResult(CredentialStoreStatus Status, byte[]? MasterKey, string? ErrorDetail = null);

    private sealed class DelegateKeychainRunner : IMacOsKeychainRunner
    {
        private readonly Func<string, string?> _reader;
        private readonly Func<string, string, bool>? _writer;

        public DelegateKeychainRunner(Func<string, string?> reader, Func<string, string, bool>? writer)
        {
            this._reader = reader;
            this._writer = writer;
        }

        public Task<KeychainReadResult> ReadSecretAsync(string service, string account, CancellationToken cancellationToken = default)
        {
            var value = this._reader(account);
            return Task.FromResult(string.IsNullOrWhiteSpace(value)
                ? new KeychainReadResult(CredentialStoreStatus.NotFound)
                : new KeychainReadResult(CredentialStoreStatus.Found, value, 0));
        }

        public Task<KeychainWriteResult> WriteSecretAsync(string service, string account, string secret, CancellationToken cancellationToken = default)
        {
            if (this._writer is null)
            {
                return Task.FromResult(new KeychainWriteResult(CredentialStoreStatus.Unavailable, null, "No secret writer configured."));
            }

            return Task.FromResult(this._writer(account, secret)
                ? new KeychainWriteResult(CredentialStoreStatus.Saved, 0)
                : new KeychainWriteResult(CredentialStoreStatus.Error, 1, "Injected writer refused save."));
        }
    }

    private sealed class SecurityCliKeychainRunner : IMacOsKeychainRunner
    {
        private readonly TimeSpan _timeout;
        private readonly string _executablePath;

        public SecurityCliKeychainRunner(TimeSpan timeout, string executablePath)
        {
            this._timeout = timeout;
            this._executablePath = executablePath;
        }

        public async Task<KeychainReadResult> ReadSecretAsync(string service, string account, CancellationToken cancellationToken = default)
        {
            if (!IsSafeIdentifier(service) || !IsSafeIdentifier(account))
            {
                return new KeychainReadResult(CredentialStoreStatus.Error, null, null, "Invalid Keychain identifier.");
            }

            var psi = new ProcessStartInfo
            {
                FileName = this._executablePath,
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

            try
            {
                var result = await RunHelperProcessAsync(psi, standardInput: null, this._timeout, cancellationToken).ConfigureAwait(false);
                return ClassifyReadResult(result);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return new KeychainReadResult(CredentialStoreStatus.Error, null, null, exception.Message);
            }
        }

        public async Task<KeychainWriteResult> WriteSecretAsync(string service, string account, string secret, CancellationToken cancellationToken = default)
        {
            string commandLine;
            try
            {
                commandLine = BuildAddGenericPasswordCommand(service, account, secret);
            }
            catch (ArgumentException exception)
            {
                return new KeychainWriteResult(CredentialStoreStatus.Error, null, exception.Message);
            }

            var psi = new ProcessStartInfo
            {
                FileName = this._executablePath,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-i");

            try
            {
                var result = await RunHelperProcessAsync(psi, commandLine, this._timeout, cancellationToken).ConfigureAwait(false);
                return ClassifyWriteResult(result);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return new KeychainWriteResult(CredentialStoreStatus.Error, null, exception.Message);
            }
        }
    }
}
