// <copyright file="SingleInstanceJoinIpc.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Cross-platform single-instance lock and <c>hnmo://join</c> forwarding channel.
/// Uses a Unix domain socket inside a private per-user directory (<c>0700</c>) with socket mode <c>0600</c>
/// on macOS/Linux (keeping the path well under macOS 104-byte <c>sun_path</c>) and a named pipe on Windows.
/// </summary>
public sealed class SingleInstanceJoinIpc : IDisposable
{
    private const string DefaultPipeName = "HNMO.ClientLauncher.MacOs.JoinPipe";
    private const int MaxPayloadBytes = 4096;
    private const int MaxUnixSocketPathBytes = 103;

    private readonly string _endpointName;
    private readonly Mutex? _instanceMutex;
    private Socket? _unixListener;
    private bool _disposed;

    private SingleInstanceJoinIpc(string endpointName, Mutex? instanceMutex, Socket? unixListener)
    {
        this._endpointName = endpointName;
        this._instanceMutex = instanceMutex;
        this._unixListener = unixListener;
    }

    /// <summary>
    /// Computes the default cross-platform IPC endpoint (private per-user directory on Unix,
    /// named pipe on Windows).
    /// </summary>
    /// <returns>The platform endpoint identifier.</returns>
    public static string GetDefaultEndpoint()
    {
        if (OperatingSystem.IsWindows())
        {
            return DefaultPipeName;
        }

        var user = SanitizeToken(Environment.UserName);
        var baseTemp = ResolveUnixTempRoot();
        var candidate = Path.Combine(baseTemp, $"hnmo-ipc-{user}", "join.sock");
        if (Encoding.UTF8.GetByteCount(candidate) <= MaxUnixSocketPathBytes)
        {
            return candidate;
        }

        var shortHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user))).ToLowerInvariant()[..8];
        return Path.Combine("/tmp", $"hnmo-{shortHash}", "join.sock");
    }

    /// <summary>
    /// Creates or validates a private Unix directory with owner-only (<c>0700</c>) permissions,
    /// refusing symbolic links or directories owned by another user.
    /// </summary>
    /// <param name="directoryPath">Private subdirectory path to create or verify.</param>
    /// <returns><c>true</c> if the directory is ready and owner-only; otherwise <c>false</c>.</returns>
    public static bool EnsurePrivateDirectory(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directoryPath);
            return true;
        }

        try
        {
            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directoryPath));
            var existing = new DirectoryInfo(normalized);
            if ((existing.Exists || File.Exists(normalized)) && existing.LinkTarget is not null)
            {
                return false;
            }

            if (!existing.Exists)
            {
                var parent = Path.GetDirectoryName(normalized);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                Directory.CreateDirectory(normalized, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            if (new DirectoryInfo(normalized).LinkTarget is not null)
            {
                return false;
            }

            File.SetUnixFileMode(normalized, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Attempts to claim primary-instance ownership on <paramref name="endpoint"/>.
    /// </summary>
    /// <param name="endpoint">Socket path (Unix) or pipe name (Windows), or <c>null</c> for default.</param>
    /// <returns>The acquired <see cref="SingleInstanceJoinIpc"/> if primary; otherwise <c>null</c>.</returns>
    public static SingleInstanceJoinIpc? TryAcquirePrimary(string? endpoint = null)
    {
        var usingDefault = string.IsNullOrWhiteSpace(endpoint);
        var resolvedEndpoint = usingDefault ? GetDefaultEndpoint() : endpoint!.Trim();
        if (OperatingSystem.IsWindows())
        {
            var mutexName = @"Local\" + SanitizeToken(resolvedEndpoint);
            var mutex = new Mutex(initiallyOwned: true, mutexName, out var createdNew);
            if (!createdNew)
            {
                mutex.Dispose();
                return null;
            }

            return new SingleInstanceJoinIpc(resolvedEndpoint, mutex, null);
        }

        var dir = Path.GetDirectoryName(resolvedEndpoint);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            if (usingDefault)
            {
                if (!EnsurePrivateDirectory(dir))
                {
                    return null;
                }
            }
            else if (!Directory.Exists(dir))
            {
                if (!EnsurePrivateDirectory(dir))
                {
                    return null;
                }
            }
        }

        if (IsSymlinkPath(resolvedEndpoint))
        {
            return null;
        }

        // Unix domain sockets treat connect()-ability as the liveness proof; remove stale unlistening sockets.
        if (File.Exists(resolvedEndpoint))
        {
            if (CanConnectUnixSocket(resolvedEndpoint))
            {
                return null;
            }

            try
            {
                File.Delete(resolvedEndpoint);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Bind(new UnixDomainSocketEndPoint(resolvedEndpoint));
            File.SetUnixFileMode(resolvedEndpoint, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            socket.Listen(8);
            return new SingleInstanceJoinIpc(resolvedEndpoint, null, socket);
        }
        catch (Exception exception) when (exception is SocketException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            socket.Dispose();
            return null;
        }
    }

    /// <summary>
    /// Synchronously forwards a raw URI (or activation ping) to an already-running primary instance
    /// before starting UI synchronization contexts.
    /// </summary>
    /// <param name="rawUri">The <c>hnmo://</c> URI to forward.</param>
    /// <param name="endpoint">Optional override endpoint matching <see cref="TryAcquirePrimary"/>.</param>
    /// <returns><c>true</c> if delivered to the primary instance.</returns>
    public static bool TrySendToPrimary(string rawUri, string? endpoint = null)
    {
        if (string.IsNullOrWhiteSpace(rawUri) || Encoding.UTF8.GetByteCount(rawUri) > MaxPayloadBytes)
        {
            return false;
        }

        var resolvedEndpoint = string.IsNullOrWhiteSpace(endpoint) ? GetDefaultEndpoint() : endpoint.Trim();
        var payload = Encoding.UTF8.GetBytes(rawUri.Trim() + "\n");

        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var client = new NamedPipeClientStream(".", resolvedEndpoint, PipeDirection.Out);
                client.Connect(1500);
                client.Write(payload, 0, payload.Length);
                client.Flush();
                return true;
            }
            catch (Exception exception) when (exception is TimeoutException or IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        if (IsSymlinkPath(resolvedEndpoint))
        {
            return false;
        }

        try
        {
            using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            client.Connect(new UnixDomainSocketEndPoint(resolvedEndpoint));
            var sent = 0;
            while (sent < payload.Length)
            {
                sent += client.Send(payload, sent, payload.Length - sent, SocketFlags.None);
            }

            return true;
        }
        catch (Exception exception) when (exception is SocketException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Forwards a raw URI (or activation ping) to an already-running primary instance.
    /// </summary>
    /// <param name="rawUri">The <c>hnmo://</c> URI to forward.</param>
    /// <param name="endpoint">Optional override endpoint matching <see cref="TryAcquirePrimary"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if delivered to the primary instance.</returns>
    public static async Task<bool> TrySendToPrimaryAsync(
        string rawUri,
        string? endpoint = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawUri) || Encoding.UTF8.GetByteCount(rawUri) > MaxPayloadBytes)
        {
            return false;
        }

        var resolvedEndpoint = string.IsNullOrWhiteSpace(endpoint) ? GetDefaultEndpoint() : endpoint.Trim();
        var payload = Encoding.UTF8.GetBytes(rawUri.Trim() + "\n");

        if (OperatingSystem.IsWindows())
        {
            try
            {
                await using var client = new NamedPipeClientStream(".", resolvedEndpoint, PipeDirection.Out, PipeOptions.Asynchronous);
                await client.ConnectAsync(1500, cancellationToken).ConfigureAwait(false);
                await client.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
                await client.FlushAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (Exception exception) when (exception is TimeoutException or IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        if (IsSymlinkPath(resolvedEndpoint))
        {
            return false;
        }

        try
        {
            using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await client.ConnectAsync(new UnixDomainSocketEndPoint(resolvedEndpoint), cancellationToken).ConfigureAwait(false);
            var sent = 0;
            while (sent < payload.Length)
            {
                sent += await client.SendAsync(payload.AsMemory(sent), SocketFlags.None, cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
        catch (Exception exception) when (exception is SocketException or IOException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Starts listening for forwarded URIs from secondary launcher invocations until cancelled.
    /// </summary>
    /// <param name="onUriReceived">Callback invoked on each incoming trimmed line.</param>
    /// <param name="cancellationToken">Cancellation token stopping the listener loop.</param>
    /// <returns>A task representing the background accept loop.</returns>
    public async Task ListenAsync(Action<string> onUriReceived, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onUriReceived);
        if (this._disposed)
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            await this.ListenNamedPipeLoopAsync(onUriReceived, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await this.ListenUnixSocketLoopAsync(onUriReceived, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        if (this._unixListener is not null)
        {
            try
            {
                this._unixListener.Dispose();
            }
            catch (IOException)
            {
            }

            this._unixListener = null;
            if (!OperatingSystem.IsWindows() && File.Exists(this._endpointName))
            {
                try
                {
                    File.Delete(this._endpointName);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        if (this._instanceMutex is not null)
        {
            try
            {
                this._instanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }

            this._instanceMutex.Dispose();
        }
    }

    private static string ResolveUnixTempRoot()
    {
        var tmpDir = Environment.GetEnvironmentVariable("TMPDIR");
        if (!string.IsNullOrWhiteSpace(tmpDir) && Path.IsPathFullyQualified(tmpDir) && Directory.Exists(tmpDir))
        {
            return Path.TrimEndingDirectorySeparator(tmpDir);
        }

        return Path.TrimEndingDirectorySeparator(Path.GetTempPath());
    }

    private static bool IsSymlinkPath(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.LinkTarget is not null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static bool CanConnectUnixSocket(string socketPath)
    {
        try
        {
            using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            probe.Connect(new UnixDomainSocketEndPoint(socketPath));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static string SanitizeToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "user";
        }

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.')
            {
                sb.Append(ch);
            }
        }

        return sb.Length > 0 ? sb.ToString() : "user";
    }

    private async Task ListenNamedPipeLoopAsync(Action<string> onUriReceived, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && !this._disposed)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    this._endpointName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    onUriReceived(line.Trim());
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
            }
        }
    }

    private async Task ListenUnixSocketLoopAsync(Action<string> onUriReceived, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxPayloadBytes];
        while (!cancellationToken.IsCancellationRequested && !this._disposed && this._unixListener is not null)
        {
            try
            {
                using var client = await this._unixListener.AcceptAsync(cancellationToken).ConfigureAwait(false);
                var total = 0;
                while (total < buffer.Length)
                {
                    var read = await client.ReceiveAsync(buffer.AsMemory(total), SocketFlags.None, cancellationToken).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    total += read;
                    if (Array.IndexOf(buffer, (byte)'\n', 0, total) >= 0)
                    {
                        break;
                    }
                }

                if (total > 0)
                {
                    var message = Encoding.UTF8.GetString(buffer, 0, total).Trim();
                    if (!string.IsNullOrEmpty(message))
                    {
                        onUriReceived(message);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException or IOException)
            {
                if (this._disposed)
                {
                    break;
                }
            }
        }
    }
}
