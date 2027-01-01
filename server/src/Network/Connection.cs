// <copyright file="Connection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.IO.Pipelines;
using System.Net;
using System.Threading;
using HNMO.Network.SimpleModulus;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;
using Nito.AsyncEx.Synchronous;
using Pipelines.Sockets.Unofficial;

/// <summary>
/// A connection which works on <see cref="IDuplexPipe"/>.
/// </summary>
/// <seealso cref="HNMO.Network.PacketPipeReaderBase" />
public sealed class Connection : PacketPipeReaderBase, IConnection
{
    private static readonly ActivitySource ActivitySource = new(typeof(Connection).FullName ?? nameof(Connection));
    private static readonly Meter ConnectionMeter = new(MeterName);
    private static readonly Counter<long> IncomingBytesCounter = ConnectionMeter.CreateCounter<long>("IncomingBytes", "bytes");
    private static readonly Counter<long> OutgoingBytesCounter = ConnectionMeter.CreateCounter<long>("OutgoingBytes", "bytes");
    private static readonly Counter<long> InvalidBlocksCounter = ConnectionMeter.CreateCounter<long>("InvalidBlocks");
    private static readonly Counter<long> ConnectionCounter = ConnectionMeter.CreateCounter<long>("ConnectionCount");
    private static long _totalIncomingBytes;
    private static long _totalOutgoingBytes;

    /// <summary>
    /// The start of an RDP connection attempt.
    /// </summary>
    /// <remarks>
    /// Some hackers try to break into servers.
    /// The packet mostly contains the content "Cookie: mstshash=Administr".
    /// </remarks>
    private static readonly byte[] RdpConnectionAttemptHeader = { 0x03, 0x00, 0x00 };

    private readonly IPipelinedEncryptor? _encryptionPipe;
    private readonly ILogger<Connection> _logger;
    private readonly EndPoint _remoteEndPoint;
    private readonly TimeSpan? _idleTimeout;

    /// <summary>
    /// Lock for the lifecycle of the <see cref="_outgoingCapture"/>. The sinks themselves are
    /// lock-free; this one is just held when a capture is started or stopped, which is a rare
    /// operation and never happens on the path of a data packet.
    /// </summary>
    private static readonly AsyncLocal<Connection?> ActiveDisconnectedEventOwner = new();
    private readonly object _captureLifecycleLock = new();
    private readonly TaskCompletionSource _disconnectCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private IDuplexPipe? _duplexPipe;
    private int _disconnected;
    private int _completed;
    private int _countedInMetric;
    private ExtendedPipeWriter? _outputWriter;
    private long _lastReceiveTimestamp = Stopwatch.GetTimestamp();
    private int _idleProbeSent;
    private Timer? _idleWatchdogTimer;

    private ImmutableArray<IPacketCaptureSink> _captureSinks = ImmutableArray<IPacketCaptureSink>.Empty;

    private CapturedPacketReader? _outgoingCapture;

    /// <summary>
    /// Initializes a new instance of the <see cref="Connection" /> class.
    /// </summary>
    /// <param name="duplexPipe">The duplex pipe of the (socket) connection.</param>
    /// <param name="decryptionPipe">The decryption pipe.</param>
    /// <param name="encryptionPipe">The encryption pipe.</param>
    /// <param name="logger">The logger.</param>
    public Connection(IDuplexPipe duplexPipe, IPipelinedDecryptor? decryptionPipe, IPipelinedEncryptor? encryptionPipe, ILogger<Connection> logger)
        : this(duplexPipe, decryptionPipe, encryptionPipe, logger, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Connection" /> class with the address of the other side as a
    /// relay told it (see <see cref="ProxyHeader"/>).
    /// </summary>
    /// <param name="duplexPipe">The duplex pipe of the (socket) connection.</param>
    /// <param name="decryptionPipe">The decryption pipe.</param>
    /// <param name="encryptionPipe">The encryption pipe.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="remoteEndPoint">The address of the other side; <c>null</c> takes the socket's.</param>
    public Connection(IDuplexPipe duplexPipe, IPipelinedDecryptor? decryptionPipe, IPipelinedEncryptor? encryptionPipe, ILogger<Connection> logger, EndPoint? remoteEndPoint)
        : this(duplexPipe, decryptionPipe, encryptionPipe, logger, remoteEndPoint, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Connection" /> class with the address of the other side and an optional idle timeout.
    /// </summary>
    /// <param name="duplexPipe">The duplex pipe of the (socket) connection.</param>
    /// <param name="decryptionPipe">The decryption pipe.</param>
    /// <param name="encryptionPipe">The encryption pipe.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="remoteEndPoint">The address of the other side; <c>null</c> takes the socket's.</param>
    /// <param name="idleTimeout">Optional idle timeout after which an inactive connection is closed.</param>
    public Connection(IDuplexPipe duplexPipe, IPipelinedDecryptor? decryptionPipe, IPipelinedEncryptor? encryptionPipe, ILogger<Connection> logger, EndPoint? remoteEndPoint, TimeSpan? idleTimeout)
    {
        this._duplexPipe = duplexPipe;
        this._encryptionPipe = encryptionPipe;
        this._logger = logger;
        this._idleTimeout = idleTimeout;
        this.Source = decryptionPipe?.Reader ?? this._duplexPipe!.Input;
        this.IsRelayed = remoteEndPoint is not null;
        this._remoteEndPoint = remoteEndPoint ?? this.SocketConnection?.Socket.RemoteEndPoint ?? new IPEndPoint(IPAddress.Any, 0);
        this.LocalEndPoint = this.SocketConnection?.Socket.LocalEndPoint;
        this.OutputLock = new();
    }

    /// <inheritdoc />
    public event AsyncEventHandler<ReadOnlySequence<byte>>? PacketReceived;

    /// <inheritdoc />
    public event AsyncEventHandler? Disconnected;

    /// <summary>
    /// Occurs halfway through <see cref="_idleTimeout"/> when no client packets have been received, allowing a keep-alive probe to be sent.
    /// </summary>
    public event AsyncEventHandler? IdleProbeRequested;

    /// <summary>
    /// Occurs when an incoming packet or encrypted frame is rejected as malformed before completing the connection.
    /// </summary>
    public event Action<Exception>? MalformedPacketReceived;

    /// <inheritdoc />
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>
    /// Gets the cumulative count of incoming packet bytes across all connections since process start.
    /// </summary>
    public static long TotalIncomingBytes => Interlocked.Read(ref _totalIncomingBytes);

    /// <summary>
    /// Gets the cumulative count of outgoing bytes written across all connections since process start.
    /// </summary>
    public static long TotalOutgoingBytes => Interlocked.Read(ref _totalOutgoingBytes);

    /// <summary>
    /// Adds outgoing bytes written by a connection pipe writer to the process-wide counter.
    /// </summary>
    /// <param name="bytes">Number of outgoing bytes written.</param>
    internal static void RecordOutgoingBytes(long bytes)
    {
        if (bytes > 0)
        {
            Interlocked.Add(ref _totalOutgoingBytes, bytes);
        }
    }

    /// <inheritdoc />
    public bool Connected => this.SocketConnection != null ? this.SocketConnection.ShutdownKind == PipeShutdownKind.None && Volatile.Read(ref this._disconnected) == 0 : Volatile.Read(ref this._disconnected) == 0;

    /// <inheritdoc />
    public EndPoint? EndPoint => this._remoteEndPoint;

    /// <summary>
    /// Gets a value indicating whether <see cref="EndPoint"/> is the player's address as HNMO's web bridge told it (see
    /// <see cref="ProxyHeader"/>), and not the address of the socket.
    /// </summary>
    public bool IsRelayed { get; }

    /// <inheritdoc />
    public EndPoint? LocalEndPoint { get; }

    /// <inheritdoc />
    public PipeWriter Output => this.OutputWriter;

    /// <inheritdoc />
    public AsyncLock OutputLock { get; }

    /// <summary>
    /// Gets or sets an optional pre-dispatch predicate evaluated before invoking <see cref="PacketReceived"/>.
    /// Returning <see langword="false"/> disconnects the connection without dispatching further packets.
    /// </summary>
    public Func<bool>? ShouldAcceptPacket { get; set; }

    /// <summary>
    /// Gets the name of the meter.
    /// </summary>
    internal static string MeterName => typeof(Connection).FullName ?? nameof(Connection);

    /// <summary>
    /// Gets the socket connection, if the <see cref="_duplexPipe"/> is an instance of <see cref="SocketConnection"/>. Otherwise, it returns null.
    /// </summary>
    private SocketConnection? SocketConnection => Volatile.Read(ref this._duplexPipe) as SocketConnection;

    /// <summary>
    /// Gets the <see cref="ExtendedPipeWriter"/> of the <see cref="Output"/>, which is also
    /// the place where the outgoing data packets are captured.
    /// </summary>
    private ExtendedPipeWriter OutputWriter
    {
        get
        {
            var duplexPipe = Volatile.Read(ref this._duplexPipe);
            if (duplexPipe is null || Volatile.Read(ref this._disconnected) != 0)
            {
                throw new InvalidOperationException("Writing is not allowed after writer was completed.");
            }

            return this.GetOrCreateOutputWriter(duplexPipe);
        }
    }

    /// <inheritdoc/>
    public override string ToString() => this._remoteEndPoint?.ToString() ?? $"{base.ToString()} {this.GetHashCode()}";

    /// <inheritdoc/>
    public async Task BeginReceiveAsync()
    {
        this.StartIdleWatchdog();
        try
        {
            if (Interlocked.Exchange(ref this._countedInMetric, 1) == 0)
            {
                ConnectionCounter.Add(1);
            }

            await this.ReadSourceAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // not an error which we need to handle.
        }
        catch (Exception ex)
        {
            await this.OnCompleteAsync(ex).ConfigureAwait(false);
            return;
        }

        await this.OnCompleteAsync(null).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisconnectAsync()
    {
        using var scope = this._logger.BeginScope(this._remoteEndPoint);
        if (Interlocked.Exchange(ref this._disconnected, 1) != 0)
        {
            this._logger.LogDebug("Connection already disconnected.");
            if (!ReferenceEquals(ActiveDisconnectedEventOwner.Value, this))
            {
                await this._disconnectCompleted.Task.ConfigureAwait(false);
            }

            return;
        }

        try
        {
            if (Interlocked.Exchange(ref this._countedInMetric, 0) == 1)
            {
                ConnectionCounter.Add(-1);
            }

            this.StopIdleWatchdog();
            this._logger.LogDebug("Disconnecting...");
            var duplexPipe = Interlocked.Exchange(ref this._duplexPipe, null);
            if (duplexPipe is not null)
            {
                await this.Source.CompleteAsync().ConfigureAwait(false);
                var outputWriter = this.GetOrCreateOutputWriter(duplexPipe);
                outputWriter.CancelPendingFlush();
                await outputWriter.CompleteAsync().ConfigureAwait(false);
                (duplexPipe as IDisposable)?.Dispose();
            }

            this._logger.LogDebug("Disconnected");

            var previousOwner = ActiveDisconnectedEventOwner.Value;
            ActiveDisconnectedEventOwner.Value = this;
            try
            {
                await this.Disconnected.SafeInvokeAsync().ConfigureAwait(false);
            }
            finally
            {
                ActiveDisconnectedEventOwner.Value = previousOwner;
            }
        }
        finally
        {
            this._disconnectCompleted.TrySetResult();
        }
    }

    /// <inheritdoc />
    public void AddCaptureSink(IPacketCaptureSink sink)
    {
        ImmutableInterlocked.Update(ref this._captureSinks, static (sinks, added) => sinks.Contains(added) ? sinks : sinks.Add(added), sink);
        this.StartCapturingOutgoingData();
    }

    /// <inheritdoc />
    public void RemoveCaptureSink(IPacketCaptureSink sink)
    {
        ImmutableInterlocked.Update(ref this._captureSinks, static (sinks, removed) => sinks.Remove(removed), sink);
        if (this._captureSinks.IsEmpty)
        {
            this.StopCapturing();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.StopIdleWatchdog();
        this.DisconnectAsync().AsTask().WaitAndUnwrapException();
        this.PacketReceived = null;
        this.Disconnected = null;
        this.IdleProbeRequested = null;
        this.MalformedPacketReceived = null;
        this.StopCapturing();
    }

    /// <inheritdoc />
    protected override async ValueTask OnCompleteAsync(Exception? exception)
    {
        if (Interlocked.Exchange(ref this._completed, 1) != 0)
        {
            return;
        }

        using var scope = this._logger.BeginScope(this._remoteEndPoint);
        if (exception is InvalidBlockChecksumException)
        {
            InvalidBlocksCounter.Add(1, new KeyValuePair<string, object?>("RemoteEndPoint", this._remoteEndPoint));
        }

        if (exception is InvalidBlockChecksumException
            or InvalidBlockSizeException
            or InvalidPacketCounterException
            or InvalidPacketHeaderException
            or System.IO.InvalidDataException
            or ArgumentException)
        {
            this.MalformedPacketReceived?.Invoke(exception);
        }

        if (exception != null)
        {
            if (exception is ConnectionResetException)
            {
                this._logger.LogInformation(exception, "Connection was closed.");
            }
            else if (exception is ConnectionAbortedException)
            {
                this._logger.LogInformation(exception, "Connection was aborted by the server.");
            }
            else if (exception is InvalidOperationException && exception.Message == "Reading is not allowed after reader was completed.")
            {
                this._logger.LogInformation(exception, "Reader was completed.");
            }
            else if (exception is InvalidPacketHeaderException packetHeaderException
                     && packetHeaderException.Header.Take(3).SequenceEqual(RdpConnectionAttemptHeader))
            {
                this._logger.LogWarning("Connection will be closed, RDP connection attempt by {endPoint}", this.EndPoint);
            }
            else
            {
                this._logger.LogError(exception, "Connection will be disconnected, because of an exception");
            }
        }

        var duplexPipe = Volatile.Read(ref this._duplexPipe);
        if (duplexPipe is not null && Volatile.Read(ref this._disconnected) == 0)
        {
            await this.GetOrCreateOutputWriter(duplexPipe).CompleteAsync(exception).ConfigureAwait(false);
        }

        await this.DisconnectAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the game packet by raising <see cref="PacketReceived" />.
    /// </summary>
    /// <param name="packet">The game packet.</param>
    /// <returns><see langword="true" />, if the flush was successful or not required.<see langword="false" />, if the pipe reader is completed and no longer reading data.</returns>
    protected override async ValueTask<bool> ReadPacketAsync(ReadOnlySequence<byte> packet)
    {
        Interlocked.Exchange(ref this._lastReceiveTimestamp, Stopwatch.GetTimestamp());
        Interlocked.Exchange(ref this._idleProbeSent, 0);
        IncomingBytesCounter.Add(packet.Length);
        Interlocked.Add(ref _totalIncomingBytes, packet.Length);

        using var activity = ActivitySource.CreateActivity("Read Packet", ActivityKind.Server);
        activity?.SetTag("remoteEndPoint", this._remoteEndPoint)
                .SetTag("rawPacket", packet)
                .Start();
        try
        {
            if (Volatile.Read(ref this._disconnected) != 0
                || (this.ShouldAcceptPacket is { } acceptPacket && !acceptPacket()))
            {
                await this.DisconnectAsync().ConfigureAwait(false);
                return false;
            }

            if (!this._captureSinks.IsEmpty)
            {
                if (packet.IsSingleSegment)
                {
                    this.RaisePacketCaptured(packet.FirstSpan, false);
                }
                else
                {
                    this.RaisePacketCaptured(packet.ToArray(), false);
                }
            }

            await this.PacketReceived.SafeInvokeAsync(packet).ConfigureAwait(false);
            return true;
        }
        finally
        {
            activity?.Stop();
        }
    }

    /// <summary>
    /// Gets the <see cref="ExtendedPipeWriter"/>, or creates it, if it doesn't exist yet.
    /// It's created atomically, so that the capturing is attached to the same instance which
    /// is used by the <see cref="Output"/>.
    /// </summary>
    /// <param name="duplexPipe">The duplex pipe of the connection.</param>
    /// <returns>The <see cref="ExtendedPipeWriter"/> of this connection.</returns>
    private ExtendedPipeWriter GetOrCreateOutputWriter(IDuplexPipe duplexPipe)
    {
        if (this._outputWriter is { } existingWriter)
        {
            return existingWriter;
        }

        var createdWriter = new ExtendedPipeWriter(this._encryptionPipe?.Writer ?? duplexPipe.Output, OutgoingBytesCounter);
        return Interlocked.CompareExchange(ref this._outputWriter, createdWriter, null) ?? createdWriter;
    }

    /// <summary>
    /// Starts to capture the outgoing data packets, if it's not running yet. The incoming
    /// packets don't need that, because they arrive as complete packets anyway.
    /// </summary>
    private void StartCapturingOutgoingData()
    {
        lock (this._captureLifecycleLock)
        {
            if (this._outgoingCapture is not null || this._captureSinks.IsEmpty || Volatile.Read(ref this._disconnected) != 0
                || Volatile.Read(ref this._duplexPipe) is not { } duplexPipe)
            {
                return;
            }

            var capture = new CapturedPacketReader(this.OnPacketSent, this.StopCapturing, this._logger);
            this._outgoingCapture = capture;

            // We don't use the OutputWriter property here, because the connection may already
            // be disconnected - in that case there is no outgoing traffic to capture anymore.
            this.GetOrCreateOutputWriter(duplexPipe).PendingCaptureWriter = capture.Writer;
            capture.Start();
        }
    }

    /// <summary>
    /// Stops the capturing of the outgoing data packets, so that nothing is copied anymore
    /// when nobody is watching. The <see cref="ExtendedPipeWriter"/> applies this at the next
    /// packet boundary, so a capture never starts or ends in the middle of a data packet.
    /// </summary>
    private void StopCapturing()
    {
        lock (this._captureLifecycleLock)
        {
            if (this._outgoingCapture is not { } capture)
            {
                return;
            }

            this._outgoingCapture = null;
            if (this._outputWriter is { } outputWriter)
            {
                outputWriter.PendingCaptureWriter = null;
            }

            capture.Stop();
        }
    }

    private void OnPacketSent(ReadOnlySpan<byte> packet)
    {
        this.RaisePacketCaptured(packet, true);
    }

    private void RaisePacketCaptured(ReadOnlySpan<byte> packet, bool sent)
    {
        foreach (var sink in this._captureSinks)
        {
            try
            {
                sink.PacketCaptured(packet, sent);
            }
            catch (Exception ex)
            {
                this._logger.LogWarning(ex, "Error in a packet capture sink of connection {connectionId}.", this.Id);
            }
        }
    }

    private void StartIdleWatchdog()
    {
        if (this._idleTimeout is not { } timeout || timeout <= TimeSpan.Zero)
        {
            return;
        }

        Interlocked.Exchange(ref this._lastReceiveTimestamp, Stopwatch.GetTimestamp());
        Interlocked.Exchange(ref this._idleProbeSent, 0);
        var checkInterval = TimeSpan.FromMilliseconds(Math.Clamp(timeout.TotalMilliseconds / 4, 50, 2000));
        this._idleWatchdogTimer = new Timer(this.OnIdleWatchdogElapsed, timeout, checkInterval, checkInterval);
    }

    private void StopIdleWatchdog()
    {
        Interlocked.Exchange(ref this._idleWatchdogTimer, null)?.Dispose();
    }

    private void OnIdleWatchdogElapsed(object? state)
    {
        if (Volatile.Read(ref this._disconnected) != 0 || state is not TimeSpan timeout)
        {
            return;
        }

        var elapsed = Stopwatch.GetElapsedTime(Interlocked.Read(ref this._lastReceiveTimestamp));
        if (elapsed >= timeout)
        {
            this.StopIdleWatchdog();
            this._logger.LogInformation("Disconnecting idle connection {EndPoint} after {Timeout} without client packets.", this._remoteEndPoint, timeout);
            _ = Task.Run(() => this.DisconnectAsync().AsTask());
            return;
        }

        if (elapsed >= timeout / 2 && Interlocked.CompareExchange(ref this._idleProbeSent, 1, 0) == 0)
        {
            if (this.IdleProbeRequested is { } probeHandler)
            {
                _ = Task.Run(() => probeHandler.SafeInvokeAsync().AsTask());
            }
        }
    }
}