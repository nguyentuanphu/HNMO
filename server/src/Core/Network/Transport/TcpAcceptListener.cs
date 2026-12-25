// <copyright file="TcpAcceptListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Diagnostics;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Microsoft.Extensions.Logging;
using Pipelines.Sockets.Unofficial;

/// <summary>
/// TCP listener managing generation-isolated accept loops, bounded pending handshakes, optional loopback-only
/// <c>PROXY</c> v1 bridge admission, TCP keep-alive configuration, and connection creation.
/// </summary>
public class Listener
{
    /// <summary>Default TCP listen backlog.</summary>
    public const int DefaultBacklog = 512;

    /// <summary>Default cap on concurrently running pre-connection handshakes.</summary>
    public const int DefaultMaxPendingHandshakes = 256;

    /// <summary>Transient accept-error retry delays in milliseconds.</summary>
    internal static readonly int[] AcceptRetryDelaysMs = [25, 50, 100, 200, 400, 800, 1000];

    private static readonly SocketError[] TransientSocketErrors =
    [
        SocketError.ConnectionReset,
        SocketError.ConnectionAborted,
        SocketError.Interrupted,
        SocketError.OperationAborted,
        SocketError.NoBufferSpaceAvailable,
        SocketError.TooManyOpenSockets,
    ];

    private readonly object lifecycleLock = new();
    private readonly int port;
    private readonly bool bridge;
    private readonly ILoggerFactory loggerFactory;
    private readonly ILogger<Listener> logger;
    private readonly TimeSpan? idleTimeout;
    private readonly int maxPendingHandshakes;
    private readonly TimeSpan dropLogWindow = TimeSpan.FromSeconds(10);

    private AcceptRun? activeRun;
    private int currentPendingHandshakes;
    private long lastDropLogTimestamp;
    private int suppressedDrops;

    /// <summary>Initializes a new instance of the <see cref="Listener"/> class.</summary>
    /// <param name="port">TCP port to bind (<c>0</c> selects an ephemeral port).</param>
    /// <param name="loggerFactory">Logger factory.</param>
    /// <param name="bridge">When <see langword="true"/>, binds <c>127.0.0.1</c> only and requires <c>PROXY</c> v1 headers (spec Q9).</param>
    /// <param name="idleTimeout">Optional idle disconnect timeout applied to accepted connections.</param>
    /// <param name="maxPendingHandshakes">Maximum concurrent pre-connection handshakes.</param>
    public Listener(
        int port,
        ILoggerFactory loggerFactory,
        bool bridge = false,
        TimeSpan? idleTimeout = null,
        int maxPendingHandshakes = DefaultMaxPendingHandshakes)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPendingHandshakes, 1);

        this.port = port;
        this.bridge = bridge;
        this.loggerFactory = loggerFactory;
        this.logger = loggerFactory.CreateLogger<Listener>();
        this.idleTimeout = idleTimeout;
        this.maxPendingHandshakes = maxPendingHandshakes;
    }

    /// <summary>Raised before reading <c>PROXY</c> headers, allowing raw socket admission checks.</summary>
    public event EventHandler<ClientAcceptingEventArgs>? ClientAccepting;

    /// <summary>Raised after endpoint resolution (including <c>PROXY</c> v1 on bridge listeners).</summary>
    public event EventHandler<ClientAcceptingEventArgs>? ClientEndpointAccepting;

    /// <summary>Raised when a connection has been created and is ready to be owned by the server.</summary>
    public event EventHandler<ClientAcceptedEventArgs>? ClientAccepted;

    /// <summary>Gets a value indicating whether the listener currently has an active bound socket.</summary>
    public bool IsBound
    {
        get
        {
            lock (this.lifecycleLock)
            {
                return this.activeRun is { IsActive: true };
            }
        }
    }

    /// <summary>Gets the actual bound TCP port, or <c>0</c> if stopped.</summary>
    public int BoundPort
    {
        get
        {
            lock (this.lifecycleLock)
            {
                return this.activeRun is { IsActive: true } run ? run.BoundPort : 0;
            }
        }
    }

    /// <summary>Gets a value indicating whether this listener operates in loopback-only bridge mode.</summary>
    public bool IsBridge => this.bridge;

    /// <summary>Binds and starts accepting sockets.</summary>
    /// <param name="backlog">TCP listen backlog.</param>
    public virtual void Start(int backlog = DefaultBacklog)
    {
        lock (this.lifecycleLock)
        {
            if (this.activeRun is { IsActive: true })
            {
                return;
            }

            var bindAddress = this.bridge ? IPAddress.Loopback : IPAddress.Any;
            var tcpListener = new TcpListener(bindAddress, this.port);
            tcpListener.Start(backlog);
            var boundPort = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
            var run = new AcceptRun(tcpListener, boundPort);
            this.activeRun = run;
            _ = this.RunAcceptLoopAsync(run);
        }
    }

    /// <summary>Stops accepting sockets and cancels the active generation.</summary>
    public virtual void Stop()
    {
        AcceptRun? runToStop;
        lock (this.lifecycleLock)
        {
            runToStop = this.activeRun;
            this.activeRun = null;
        }

        runToStop?.Stop();
    }

    /// <summary>Virtual accept hook allowing tests to inject synthetic sockets or errors.</summary>
    /// <param name="listener">Bound <see cref="TcpListener"/>.</param>
    /// <param name="cancellationToken">Generation cancellation token.</param>
    /// <returns>Accepted socket.</returns>
    protected virtual ValueTask<Socket> AcceptOnceAsync(TcpListener listener, CancellationToken cancellationToken)
        => listener.AcceptSocketAsync(cancellationToken);

    /// <summary>Virtual hook finalizing an accepted socket (no-op by default).</summary>
    /// <param name="socket">Accepted socket.</param>
    protected virtual void EndAcceptSocket(Socket socket)
    {
    }

    /// <summary>Virtual retry wait hook for transient accept failures.</summary>
    /// <param name="delay">Backoff delay.</param>
    /// <param name="cancellationToken">Generation cancellation token.</param>
    /// <returns>A task completing after the delay or cancellation.</returns>
    protected virtual Task WaitBeforeRetryAsync(TimeSpan delay, CancellationToken cancellationToken)
        => Task.Delay(delay, cancellationToken);

    /// <summary>Creates the optional inbound decryptor pipeline for a new connection.</summary>
    /// <param name="source">Raw transport reader.</param>
    /// <returns>Decryptor pipeline, or <see langword="null"/> for plaintext.</returns>
    protected virtual IPipelinedDecryptor? CreateDecryptor(PipeReader source) => null;

    /// <summary>Creates the optional outbound encryptor pipeline for a new connection.</summary>
    /// <param name="target">Raw transport writer.</param>
    /// <returns>Encryptor pipeline, or <see langword="null"/> for plaintext.</returns>
    protected virtual IPipelinedEncryptor? CreateEncryptor(PipeWriter target) => null;

    private static bool IsTransient(SocketError error) => TransientSocketErrors.Contains(error);

    private static void ConfigureSocket(Socket socket)
    {
        try
        {
            socket.NoDelay = true;
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 10);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 2);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
        }
        catch (SocketException)
        {
            // Keep-alive tuning is best-effort on closed/reset sockets.
        }
        catch (PlatformNotSupportedException)
        {
            // Ignore unsupported platform options.
        }
    }

    private static void SafeDispose(Socket socket)
    {
        try
        {
            socket.Close();
        }
        catch
        {
            // Ignore close errors.
        }

        try
        {
            socket.Dispose();
        }
        catch
        {
            // Ignore dispose errors.
        }
    }

    private async Task RunAcceptLoopAsync(AcceptRun run)
    {
        var consecutiveFailures = 0;
        while (run.IsActive)
        {
            Socket? socket = null;
            try
            {
                socket = await this.AcceptOnceAsync(run.TcpListener, run.StopToken).ConfigureAwait(false);
                consecutiveFailures = 0;
                this.EndAcceptSocket(socket);

                if (!run.IsActive)
                {
                    SafeDispose(socket);
                    break;
                }

                if (!this.TryAcquirePendingSlot())
                {
                    this.LogThrottledDrop();
                    SafeDispose(socket);
                    continue;
                }

                ThreadPool.QueueUserWorkItem(
                    static state => _ = state.Listener.HandleAcceptedAsync(state.Run, state.Socket),
                    (Listener: this, Run: run, Socket: socket),
                    preferLocal: false);
            }
            catch (OperationCanceledException)
            {
                if (socket is not null)
                {
                    SafeDispose(socket);
                }

                break;
            }
            catch (SocketException ex) when (run.IsActive && IsTransient(ex.SocketErrorCode))
            {
                if (socket is not null)
                {
                    SafeDispose(socket);
                }

                var delayIndex = Math.Min(consecutiveFailures, AcceptRetryDelaysMs.Length - 1);
                consecutiveFailures++;
                var delay = TimeSpan.FromMilliseconds(AcceptRetryDelaysMs[delayIndex]);
                try
                {
                    await this.WaitBeforeRetryAsync(delay, run.StopToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
            catch (ObjectDisposedException)
            {
                if (socket is not null)
                {
                    SafeDispose(socket);
                }

                break;
            }
            catch (Exception ex)
            {
                if (socket is not null)
                {
                    SafeDispose(socket);
                }

                if (run.IsActive)
                {
                    this.logger.LogError(ex, "Listener accept loop stopped on port {Port}.", run.BoundPort);
                }

                break;
            }
        }

        run.Stop();
        lock (this.lifecycleLock)
        {
            if (ReferenceEquals(this.activeRun, run))
            {
                this.activeRun = null;
            }
        }
    }

    private async Task HandleAcceptedAsync(AcceptRun run, Socket socket)
    {
        var cleanups = new List<Action>();
        var handedOff = false;
        Connection? connection = null;
        var permitReleased = 0;

        void ReleasePermit()
        {
            if (Interlocked.Exchange(ref permitReleased, 1) == 0)
            {
                Interlocked.Decrement(ref this.currentPendingHandshakes);
            }
        }

        void ExecuteCleanupsOnce()
        {
            var list = Interlocked.Exchange(ref cleanups, null!);
            if (list is null)
            {
                return;
            }

            foreach (var cleanup in list)
            {
                try
                {
                    cleanup();
                }
                catch
                {
                    // Swallow cleanup exceptions.
                }
            }
        }

        try
        {
            if (!run.IsActive)
            {
                return;
            }

            var acceptingArgs = new ClientAcceptingEventArgs(socket);
            this.ClientAccepting?.Invoke(this, acceptingArgs);
            acceptingArgs.Seal();
            var rawCleanups = acceptingArgs.DetachCleanups();
            if (rawCleanups is not null)
            {
                cleanups.AddRange(rawCleanups);
            }

            if (acceptingArgs.Cancel || !run.IsActive)
            {
                return;
            }

            ConfigureSocket(socket);

            EndPoint? resolvedRemote = socket.RemoteEndPoint;
            if (this.bridge)
            {
                var proxyResult = await ProxyHeader.ReadRequiredAsync(socket, socket.RemoteEndPoint, ProxyHeader.RequiredDeadline, run.StopToken).ConfigureAwait(false);
                if (proxyResult.Failure != ProxyHeader.Failure.None || proxyResult.EndPoint is null)
                {
                    this.logger.LogWarning("Rejected bridge socket on port {Port}: PROXY v1 failure {Failure}.", run.BoundPort, proxyResult.Failure);
                    return;
                }

                resolvedRemote = proxyResult.EndPoint;
            }

            if (!run.IsActive)
            {
                return;
            }

            var endpointArgs = new ClientAcceptingEventArgs(socket, resolvedRemote);
            this.ClientEndpointAccepting?.Invoke(this, endpointArgs);
            endpointArgs.Seal();
            var endpointCleanups = endpointArgs.DetachCleanups();
            if (endpointCleanups is not null)
            {
                cleanups.AddRange(endpointCleanups);
            }

            if (endpointArgs.Cancel || !run.IsActive)
            {
                return;
            }

            var socketConnection = new SocketPipe(SocketConnection.Create(socket));
            var decryptor = this.CreateDecryptor(socketConnection.Input);
            var encryptor = this.CreateEncryptor(socketConnection.Output);
            connection = new Connection(
                socketConnection,
                decryptor,
                encryptor,
                this.loggerFactory.CreateLogger<Connection>(),
                resolvedRemote,
                this.idleTimeout,
                socket.LocalEndPoint);

            connection.Disconnected += () =>
            {
                ExecuteCleanupsOnce();
                return ValueTask.CompletedTask;
            };

            if (!run.IsActive || this.ClientAccepted is not { } acceptedHandler)
            {
                return;
            }

            handedOff = true;
            ReleasePermit();
            acceptedHandler(this, new ClientAcceptedEventArgs(connection));
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Error while admitting accepted socket on port {Port}.", run.BoundPort);
        }
        finally
        {
            ReleasePermit();
            if (!handedOff)
            {
                if (connection is not null)
                {
                    try
                    {
                        await connection.DisconnectAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        // Ignore drop failure.
                    }
                }
                else
                {
                    SafeDispose(socket);
                }

                ExecuteCleanupsOnce();
            }
        }
    }

    private bool TryAcquirePendingSlot()
    {
        while (true)
        {
            var current = Volatile.Read(ref this.currentPendingHandshakes);
            if (current >= this.maxPendingHandshakes)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref this.currentPendingHandshakes, current + 1, current) == current)
            {
                return true;
            }
        }
    }

    private void LogThrottledDrop()
    {
        var now = Stopwatch.GetTimestamp();
        var last = Interlocked.Read(ref this.lastDropLogTimestamp);
        if (last != 0 && Stopwatch.GetElapsedTime(last, now) < this.dropLogWindow)
        {
            Interlocked.Increment(ref this.suppressedDrops);
            return;
        }

        if (Interlocked.CompareExchange(ref this.lastDropLogTimestamp, now, last) == last)
        {
            var dropped = Interlocked.Exchange(ref this.suppressedDrops, 0) + 1;
            this.logger.LogWarning("Dropped {DroppedCount} incoming connection(s) on port {Port}: pending handshake limit reached.", dropped, this.port);
        }
        else
        {
            Interlocked.Increment(ref this.suppressedDrops);
        }
    }

    private sealed class AcceptRun
    {
        private readonly CancellationTokenSource stopCts = new();
        private int stopped;

        public AcceptRun(TcpListener tcpListener, int boundPort)
        {
            this.TcpListener = tcpListener;
            this.BoundPort = boundPort;
        }

        public TcpListener TcpListener { get; }

        public int BoundPort { get; }

        public CancellationToken StopToken => this.stopCts.Token;

        public bool IsActive => Volatile.Read(ref this.stopped) == 0;

        public void Stop()
        {
            if (Interlocked.Exchange(ref this.stopped, 1) != 0)
            {
                return;
            }

            try
            {
                this.stopCts.Cancel();
            }
            catch
            {
                // Ignore cancellation errors.
            }

            try
            {
                this.TcpListener.Stop();
            }
            catch
            {
                // Ignore stop errors.
            }
        }
    }
}
