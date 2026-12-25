// <copyright file="Listener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Pipelines.Sockets.Unofficial;

/// <summary>
/// A tcp listener which automatically creates instances of <see cref="Connection"/>s for accepted clients.
/// </summary>
/// <remarks>
/// Every <see cref="Start"/> creates one <see cref="AcceptRun"/> (a generation) with its own <see cref="TcpListener"/> and
/// exactly one worker, which keeps exactly one accept pending. Callbacks never read a shared "current listener" field:
/// everything which belongs to a generation is reached through its run, so a late result of an old generation can
/// neither act on a newer listener nor be handed to the subscribers.
/// </remarks>
public class Listener
{
    /// <summary>
    /// The default finite pending-connections listen backlog.
    /// </summary>
    public const int DefaultBacklog = 512;

    /// <summary>
    /// The default cap on concurrent accepted sockets executing pre-handshake setup and admission.
    /// </summary>
    public const int DefaultMaxPendingHandshakes = 256;

    private const long AcceptErrorLogIntervalMs = 10_000;
    private readonly ILogger _logger;
    private readonly int _port;
    private readonly Func<PipeReader, IPipelinedDecryptor?>? _decryptorCreator;
    private readonly Func<PipeWriter, IPipelinedEncryptor?>? _encryptorCreator;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IPAddress _bindAddress;
    private readonly bool _bridge;
    private readonly TimeSpan? _idleTimeout;
    private readonly SemaphoreSlim _pendingHandshakes;
    private readonly object _lifecycleLock = new();
    private AcceptRun? _run;
    private AcceptRun? _lastRun;
    private long _lastAcceptErrorLogTicks;
    private long _suppressedAcceptErrors;
    private long _lastHandshakeThrottleLogTicks;
    private long _suppressedHandshakeDrops;

    /// <summary>
    /// Initializes a new instance of the <see cref="Listener" /> class.
    /// </summary>
    /// <param name="port">The port on which the tcp listener should listen to.</param>
    /// <param name="decryptorCreator">The decryptor creator function.</param>
    /// <param name="encryptorCreator">The encryptor creator function.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public Listener(int port, Func<PipeReader, IPipelinedDecryptor?>? decryptorCreator, Func<PipeWriter, IPipelinedEncryptor?>? encryptorCreator, ILoggerFactory loggerFactory)
        : this(port, decryptorCreator, encryptorCreator, loggerFactory, bridge: false, idleTimeout: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Listener" /> class.
    /// </summary>
    /// <param name="port">The port on which the tcp listener should listen to.</param>
    /// <param name="decryptorCreator">The decryptor creator function.</param>
    /// <param name="encryptorCreator">The encryptor creator function.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="idleTimeout">Optional idle timeout after which silent connections are disconnected.</param>
    public Listener(int port, Func<PipeReader, IPipelinedDecryptor?>? decryptorCreator, Func<PipeWriter, IPipelinedEncryptor?>? encryptorCreator, ILoggerFactory loggerFactory, TimeSpan? idleTimeout)
        : this(port, decryptorCreator, encryptorCreator, loggerFactory, bridge: false, idleTimeout: idleTimeout)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Listener" /> class.
    /// </summary>
    /// <param name="port">The port on which the tcp listener should listen to.</param>
    /// <param name="decryptorCreator">The decryptor creator function.</param>
    /// <param name="encryptorCreator">The encryptor creator function.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="bridge">
    /// <c>true</c> for the listener of HNMO's web bridge: bound to this computer only, and every connection must start
    /// with a valid "PROXY" line (<see cref="ProxyHeader.ReadRequiredAsync"/>), which gives the connection the player's
    /// address; a connection without one is closed. <c>false</c>: a players' listener, which never reads such a line.
    /// </param>
    public Listener(int port, Func<PipeReader, IPipelinedDecryptor?>? decryptorCreator, Func<PipeWriter, IPipelinedEncryptor?>? encryptorCreator, ILoggerFactory loggerFactory, bool bridge)
        : this(port, decryptorCreator, encryptorCreator, loggerFactory, bridge, idleTimeout: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Listener" /> class.
    /// </summary>
    /// <param name="port">The port on which the tcp listener should listen to.</param>
    /// <param name="decryptorCreator">The decryptor creator function.</param>
    /// <param name="encryptorCreator">The encryptor creator function.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="bridge">
    /// <c>true</c> for the listener of HNMO's web bridge: bound to this computer only, and every connection must start
    /// with a valid "PROXY" line (<see cref="ProxyHeader.ReadRequiredAsync"/>), which gives the connection the player's
    /// address; a connection without one is closed. <c>false</c>: a players' listener, which never reads such a line.
    /// </param>
    /// <param name="idleTimeout">Optional idle timeout after which silent connections are disconnected.</param>
    public Listener(int port, Func<PipeReader, IPipelinedDecryptor?>? decryptorCreator, Func<PipeWriter, IPipelinedEncryptor?>? encryptorCreator, ILoggerFactory loggerFactory, bool bridge, TimeSpan? idleTimeout)
        : this(port, decryptorCreator, encryptorCreator, loggerFactory, bridge, idleTimeout, DefaultMaxPendingHandshakes)
    {
    }

    internal Listener(int port, Func<PipeReader, IPipelinedDecryptor?>? decryptorCreator, Func<PipeWriter, IPipelinedEncryptor?>? encryptorCreator, ILoggerFactory loggerFactory, bool bridge, TimeSpan? idleTimeout, int maxPendingHandshakes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPendingHandshakes, 1);

        this._port = port;
        this._bridge = bridge;
        this._idleTimeout = idleTimeout;
        this._bindAddress = bridge ? IPAddress.Loopback : IPAddress.Any;
        this._decryptorCreator = decryptorCreator;
        this._encryptorCreator = encryptorCreator;
        this._loggerFactory = loggerFactory;
        this._pendingHandshakes = new SemaphoreSlim(maxPendingHandshakes, maxPendingHandshakes);

        this._logger = this._loggerFactory.CreateLogger<Listener>();
    }

    /// <summary>
    /// Occurs when a client has been accepted by the tcp listener.
    /// </summary>
    public event AsyncEventHandler<ClientAcceptedEventArgs>? ClientAccepted;

    /// <summary>
    /// Occurs when a client has been accepted by the tcp listener, but before a <see cref="Connection"/> is created.
    /// </summary>
    public event AsyncEventHandler<ClientAcceptingEventArgs>? ClientAccepting;

    /// <summary>
    /// Occurs after the client's effective remote endpoint is known (including relayed PROXY header resolution),
    /// right before a <see cref="Connection"/> is created.
    /// </summary>
    public event AsyncEventHandler<ClientAcceptingEventArgs>? ClientEndpointAccepting;

    /// <summary>
    /// Gets a value indicating whether this listener is bound to a specific local port.
    /// </summary>
    public bool IsBound => Volatile.Read(ref this._run)?.IsBound ?? false;

    /// <summary>
    /// Gets the local port the listener is bound to (useful when it was created with port 0); 0 when it is not running.
    /// </summary>
    public int BoundPort => Volatile.Read(ref this._run)?.BoundPort ?? 0;

    /// <summary>
    /// Gets a task which completes when the worker of the latest started generation has ended (for tests).
    /// </summary>
    internal Task? WorkerStopped => Volatile.Read(ref this._lastRun)?.Stopped.Task;

    /// <summary>
    /// Starts the tcp listener and begins to accept connections. Starting a listener which is running already does nothing.
    /// </summary>
    /// <param name="backlog">The maximum length of the pending connections queue.</param>
    public void Start(int backlog = DefaultBacklog)
    {
        lock (this._lifecycleLock)
        {
            if (this._run is not null)
            {
                return;
            }

            var tcpListener = new TcpListener(this._bindAddress, this._port);
            try
            {
                tcpListener.Start(backlog);
            }
            catch
            {
                StopQuietly(tcpListener);
                throw;
            }

            var run = new AcceptRun(tcpListener);
            this._run = run;
            this._lastRun = run;
            var firstAccept = this.BeginAccept(run);
            run.Worker = Task.Run(() => this.RunAsync(run, firstAccept));
        }
    }

    /// <summary>
    /// Stops the tcp listener: the port is closed before this method returns, and the worker ends.
    /// </summary>
    public void Stop()
    {
        lock (this._lifecycleLock)
        {
            var run = this._run;
            this._run = null;
            run?.Close();
        }
    }

    /// <summary>
    /// Gets the delay before the next accept is armed after <paramref name="failures"/> failed accepts in a row.
    /// </summary>
    /// <param name="failures">The number of failed accepts in a row (at least one).</param>
    /// <returns>The delay: 25, 50, 100, 200, 400, 800 and then 1000 milliseconds.</returns>
    protected static TimeSpan GetRetryDelay(int failures)
    {
        var exponent = Math.Clamp(failures - 1, 0, 6);
        return TimeSpan.FromMilliseconds(Math.Min(1000, 25 << exponent));
    }

    /// <summary>
    /// Takes the pending accept of the specified tcp listener. Virtual so that tests can script accepts.
    /// </summary>
    /// <param name="listener">The tcp listener of one generation.</param>
    /// <returns>The task which completes with the accepted socket.</returns>
    protected virtual Task<Socket> AcceptOnceAsync(TcpListener listener)
    {
        return Task.Factory.FromAsync(listener.BeginAcceptSocket, result => this.EndAcceptSocket(listener, result), null);
    }

    /// <summary>
    /// Waits before the next accept is tried after a transient failure. Virtual so that tests can control the time.
    /// </summary>
    /// <param name="delay">The delay.</param>
    /// <returns>The task which completes when the wait is over.</returns>
    protected virtual Task WaitBeforeRetryAsync(TimeSpan delay)
    {
        return Task.Delay(delay);
    }

    /// <summary>
    /// Completes an asynchronous accept operation. Virtual so that tests can simulate accept failures.
    /// </summary>
    /// <param name="listener">The tcp listener.</param>
    /// <param name="result">The result of the accept operation.</param>
    /// <returns>The accepted socket.</returns>
    protected virtual Socket EndAcceptSocket(TcpListener listener, IAsyncResult result)
    {
        return listener.EndAcceptSocket(result);
    }

    /// <summary>
    /// Creates the decryptor for the specified reader.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The created decryptor.</returns>
    protected virtual IPipelinedDecryptor? CreateDecryptor(PipeReader reader)
    {
        return this._decryptorCreator?.Invoke(reader);
    }

    /// <summary>
    /// Creates the encryptor for the specified writer.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <returns>The created encryptor.</returns>
    protected virtual IPipelinedEncryptor? CreateEncryptor(PipeWriter writer)
    {
        return this._encryptorCreator?.Invoke(writer);
    }

    private static bool IsTransient(Exception exception)
    {
        return exception is SocketException
        {
            SocketErrorCode: SocketError.ConnectionReset
                or SocketError.ConnectionAborted
                or SocketError.Interrupted
                or SocketError.OperationAborted
                or SocketError.NoBufferSpaceAvailable
                or SocketError.TooManyOpenSockets,
        };
    }

    private static Exception Unwrap(Exception exception)
    {
        return exception is AggregateException { InnerExceptions.Count: 1 } aggregate ? aggregate.InnerExceptions[0] : exception;
    }

    private static void DiscardLate(Task<Socket> accept)
    {
        _ = accept.ContinueWith(
            static task =>
            {
                if (task.IsCompletedSuccessfully)
                {
                    DisposeQuietly(task.Result);
                }
                else
                {
                    _ = task.Exception; // observed.
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static void ConfigureTcpKeepAlive(Socket socket)
    {
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 10);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 2);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
        }
        catch (SocketException)
        {
            // Some OS builds or socket types do not allow custom keep-alive intervals.
        }
    }

    private static void StopQuietly(TcpListener listener)
    {
        try
        {
            listener.Stop();
        }
        catch (Exception)
        {
            // already closed.
        }
    }

    private static void DisposeQuietly(Socket socket)
    {
        try
        {
            socket.Dispose();
        }
        catch (Exception)
        {
            // already closed.
        }
    }

    private Task<Socket> BeginAccept(AcceptRun run)
    {
        try
        {
            return this.AcceptOnceAsync(run.Listener);
        }
        catch (Exception ex)
        {
            // A synchronous failure of the begin part is handled like an asynchronous one.
            return Task.FromException<Socket>(ex);
        }
    }

    private void CloseRun(AcceptRun run)
    {
        lock (this._lifecycleLock)
        {
            if (ReferenceEquals(this._run, run))
            {
                this._run = null;
            }

            run.Close();
        }
    }

    private void LogAcceptError(Exception ex)
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref this._lastAcceptErrorLogTicks);
        if (last != 0 && now - last < AcceptErrorLogIntervalMs)
        {
            Interlocked.Increment(ref this._suppressedAcceptErrors);
            return;
        }

        Interlocked.Exchange(ref this._lastAcceptErrorLogTicks, now == 0 ? 1 : now);
        var suppressed = Interlocked.Exchange(ref this._suppressedAcceptErrors, 0);
        this._logger.LogWarning(ex, "Error accepting the client socket on port {Port}; the listener keeps accepting ({Suppressed} similar errors not logged).", this._port, suppressed);
    }

    /// <summary>
    /// The one worker of a generation: it keeps exactly one accept pending until the generation ends.
    /// </summary>
    private async Task RunAsync(AcceptRun run, Task<Socket> firstAccept)
    {
        var failures = 0;
        var pending = firstAccept;
        try
        {
            while (run.IsActive)
            {
                var current = pending ?? this.BeginAccept(run);
                pending = null;
                Socket socket;
                try
                {
                    if (!ReferenceEquals(await Task.WhenAny(current, run.StopRequested.Task).ConfigureAwait(false), current))
                    {
                        // Stopped while the accept is pending: the worker ends at once. A socket which is accepted
                        // later still belongs to the old generation and is closed, never dispatched.
                        DiscardLate(current);
                        return;
                    }

                    socket = await current.ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    var error = Unwrap(ex);
                    if (!run.IsActive)
                    {
                        // Stopped: the accept was aborted, which is expected and not logged as an error.
                        this._logger.LogDebug(error, "The listener on port {Port} was stopped.", this._port);
                        return;
                    }

                    if (!IsTransient(error))
                    {
                        this._logger.LogError(error, "The listener on port {Port} cannot accept clients anymore and is closed.", this._port);
                        this.CloseRun(run);
                        return;
                    }

                    failures++;
                    this.LogAcceptError(error);
                    await this.WaitOrStopAsync(run, GetRetryDelay(failures)).ConfigureAwait(false);
                    continue;
                }

                if (!run.IsActive)
                {
                    // Accepted by an old generation: never dispatched.
                    DisposeQuietly(socket);
                    return;
                }

                failures = 0;
                this.Dispatch(run, socket);
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Unexpected error in the accept loop of port {Port}; the listener is closed.", this._port);
            this.CloseRun(run);
        }
        finally
        {
            if (pending is not null)
            {
                // The generation ended before the first accept was taken: a socket it gets later is closed.
                DiscardLate(pending);
            }

            run.Stopped.TrySetResult();
        }
    }

    private async Task WaitOrStopAsync(AcceptRun run, TimeSpan delay)
    {
        try
        {
            await Task.WhenAny(this.WaitBeforeRetryAsync(delay), run.StopRequested.Task).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._logger.LogDebug(ex, "The wait before the next accept failed.");
        }
    }

    private void Dispatch(AcceptRun run, Socket socket)
    {
        if (!this._pendingHandshakes.Wait(0))
        {
            this.RecordThrottledHandshake();
            DisposeQuietly(socket);
            return;
        }

        try
        {
            // On the thread pool, so that the subscribers can never block the next accept.
            _ = Task.Run(() => this.HandleAcceptedWithPermitAsync(run, socket));
        }
        catch (Exception ex)
        {
            this._pendingHandshakes.Release();
            this._logger.LogError(ex, "Could not dispatch an accepted client.");
            DisposeQuietly(socket);
        }
    }

    private async Task HandleAcceptedWithPermitAsync(AcceptRun run, Socket socket)
    {
        try
        {
            await this.HandleAcceptedAsync(run, socket).ConfigureAwait(false);
        }
        finally
        {
            this._pendingHandshakes.Release();
        }
    }

    private void RecordThrottledHandshake()
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref this._lastHandshakeThrottleLogTicks);
        if (last != 0 && now - last < AcceptErrorLogIntervalMs)
        {
            Interlocked.Increment(ref this._suppressedHandshakeDrops);
            return;
        }

        Interlocked.Exchange(ref this._lastHandshakeThrottleLogTicks, now == 0 ? 1 : now);
        var suppressed = Interlocked.Exchange(ref this._suppressedHandshakeDrops, 0);
        this._logger.LogWarning("Dropped an incoming client on port {Port} because pending handshakes reached capacity ({Suppressed} similar drops not logged).", this._port, suppressed);
    }

    /// <summary>
    /// Handles one accepted socket. The raw socket belongs to this method until a <see cref="Connection"/> exists and
    /// the subscribers took it; every other way out releases the admission and closes everything.
    /// </summary>
    private async Task HandleAcceptedAsync(AcceptRun run, Socket socket)
    {
        ClientAcceptingEventArgs? admission = null;
        ClientAcceptingEventArgs? endpointAdmission = null;
        Connection? connection = null;
        var handedOff = false;
        try
        {
            if (!run.IsActive)
            {
                return;
            }

            if (this.ClientAccepting is { } clientAccepting)
            {
                admission = new ClientAcceptingEventArgs(socket);
                await clientAccepting.SafeInvokeAsync(admission).ConfigureAwait(false);
                admission.Seal();
                if (admission.Cancel)
                {
                    return;
                }
            }

            if (!run.IsActive)
            {
                return;
            }

            socket.NoDelay = true; // todo: option?
            ConfigureTcpKeepAlive(socket);

            // The web bridge's listener: the browser's address comes first, as a "PROXY" line; nothing else is
            // created before it was read, and a connection without a valid one is closed.
            EndPoint? relayed = null;
            if (this._bridge)
            {
                var (source, failure) = await ProxyHeader.ReadRequiredAsync(socket, ProxyHeader.RequiredDeadline, run.StopToken).ConfigureAwait(false);
                if (source is null)
                {
                    this._logger.LogWarning("Closed a web bridge connection on port {Port}: no valid PROXY line ({Reason}).", this._port, failure);
                    return;
                }

                relayed = source;
            }

            if (!run.IsActive)
            {
                return;
            }

            if (this.ClientEndpointAccepting is { } clientEndpointAccepting)
            {
                endpointAdmission = new ClientAcceptingEventArgs(socket, relayed ?? socket.RemoteEndPoint);
                await clientEndpointAccepting.SafeInvokeAsync(endpointAdmission).ConfigureAwait(false);
                endpointAdmission.Seal();
                if (endpointAdmission.Cancel)
                {
                    return;
                }
            }

            if (!run.IsActive)
            {
                return;
            }

            connection = this.CreateConnection(socket, relayed);
            if (admission is not null || endpointAdmission is not null)
            {
                // From now on the lease is given back by the connection, whichever way it ends.
                var rawLease = admission;
                var endpointLease = endpointAdmission;
                connection.Disconnected += () =>
                {
                    rawLease?.Release();
                    endpointLease?.Release();
                    return ValueTask.CompletedTask;
                };
            }

            if (!run.IsActive)
            {
                return;
            }

            if (this.ClientAccepted is { } clientAccepted)
            {
                await clientAccepted.SafeInvokeAsync(new ClientAcceptedEventArgs(connection)).ConfigureAwait(false);
                handedOff = true;
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Unexpected error while handling an accepted client of port {Port}.", this._port);
        }
        finally
        {
            if (!handedOff)
            {
                await this.DropAsync(socket, connection, admission, endpointAdmission).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask DropAsync(Socket socket, Connection? connection, ClientAcceptingEventArgs? admission, ClientAcceptingEventArgs? endpointAdmission)
    {
        try
        {
            if (connection is not null)
            {
                await connection.DisconnectAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this._logger.LogDebug(ex, "Error while disconnecting a client which was not handed over.");
        }
        finally
        {
            DisposeQuietly(socket);
            admission?.Release();
            endpointAdmission?.Release();
        }
    }

    private Connection CreateConnection(Socket clientSocket, EndPoint? remoteEndPoint)
    {
        SocketConnection? socketConnection = null;
        try
        {
            socketConnection = SocketConnection.Create(clientSocket);
            return new Connection(socketConnection, this.CreateDecryptor(socketConnection.Input), this.CreateEncryptor(socketConnection.Output), this._loggerFactory.CreateLogger<Connection>(), remoteEndPoint, this._idleTimeout);
        }
        catch
        {
            try
            {
                socketConnection?.Dispose();
            }
            catch (Exception)
            {
                // the caller closes the socket anyway.
            }

            throw;
        }
    }

    private sealed class AcceptRun
    {
        private readonly CancellationTokenSource _stop = new();
        private int _active = 1;

        public AcceptRun(TcpListener listener)
        {
            this.Listener = listener;
            this.BoundPort = (listener.LocalEndpoint as IPEndPoint)?.Port ?? 0;
        }

        public int BoundPort { get; }

        public TcpListener Listener { get; }

        public Task? Worker { get; set; }

        public TaskCompletionSource StopRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken StopToken => this._stop.Token;

        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsActive => Volatile.Read(ref this._active) == 1;

        public bool IsBound
        {
            get
            {
                try
                {
                    return this.IsActive && this.Listener.Server.IsBound;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
            }
        }

        public void Close()
        {
            if (Interlocked.Exchange(ref this._active, 0) == 0)
            {
                return;
            }

            this.StopRequested.TrySetResult();
            this._stop.Cancel();
            StopQuietly(this.Listener);
        }
    }
}
