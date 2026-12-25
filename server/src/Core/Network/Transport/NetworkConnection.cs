// <copyright file="NetworkConnection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.IO;
using System.IO.Pipelines;
using System.Net;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.Network.SimpleModulus;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;

/// <summary>
/// Manages a single framed connection over an <see cref="IDuplexPipe"/> with optional encryption pipelines,
/// idle-timeout watchdog, metrics, tracing, and live packet capture fan-out.
/// </summary>
public sealed class Connection : PacketPipeReaderBase, IConnection
{
    /// <summary>Meter and activity source name emitted by <see cref="Connection"/>.</summary>
    public static readonly string MeterName = typeof(Connection).FullName!;

    private static readonly Meter ConnectionMeter = new(MeterName);
    private static readonly Counter<long> IncomingBytesCounter = ConnectionMeter.CreateCounter<long>("IncomingBytes", "bytes");
    private static readonly Counter<long> OutgoingBytesCounter = ConnectionMeter.CreateCounter<long>("OutgoingBytes", "bytes");
    private static readonly Counter<long> InvalidBlocksCounter = ConnectionMeter.CreateCounter<long>("InvalidBlocks");
    private static readonly UpDownCounter<long> ConnectionCountCounter = ConnectionMeter.CreateUpDownCounter<long>("ConnectionCount");
    private static readonly ActivitySource ConnectionActivitySource = new(MeterName);
    private static readonly TimeSpan SendLimit = TimeSpan.FromSeconds(1);
    private static readonly AsyncLocal<Connection?> CurrentDisconnectOwner = new();

    private readonly IDuplexPipe duplexPipe;
    private readonly IPipelinedDecryptor? decryptor;
    private readonly IPipelinedEncryptor? encryptor;
    private readonly ILogger<Connection> logger;
    private readonly EndPoint? remoteEndPoint;
    private readonly EndPoint? localEndPoint;
    private readonly TimeSpan? idleTimeout;
    private readonly ExtendedPipeWriter outputWriter;
    private readonly object captureSync = new();
    private readonly TaskCompletionSource disconnectCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private IPacketCaptureSink[] captureSinks = Array.Empty<IPacketCaptureSink>();
    private Pipe? capturePipe;
    private CaptureFrameReader? captureReader;
    private Task? captureReaderTask;
    private ITimer? idleWatchdogTimer;
    private long lastReceiveTimestamp;
    private int idleProbeSent;
    private int receiveStarted;
    private int connectionCountAdded;
    private int disconnectStarted;
    private int disposed;

    /// <summary>Initializes a new instance of the <see cref="Connection"/> class.</summary>
    /// <param name="duplexPipe">Underlying transport pipe.</param>
    /// <param name="decryptor">Optional inbound decryptor pipeline.</param>
    /// <param name="encryptor">Optional outbound encryptor pipeline.</param>
    /// <param name="logger">Connection logger.</param>
    /// <param name="remoteEndPoint">Optional resolved remote endpoint override.</param>
    /// <param name="idleTimeout">Optional idle disconnect timeout.</param>
    /// <param name="localEndPoint">Optional local endpoint.</param>
    /// <param name="timeProvider">Measures the time without packets and the time of a send; by default the one of the system.</param>
    public Connection(
        IDuplexPipe duplexPipe,
        IPipelinedDecryptor? decryptor,
        IPipelinedEncryptor? encryptor,
        ILogger<Connection> logger,
        EndPoint? remoteEndPoint = null,
        TimeSpan? idleTimeout = null,
        EndPoint? localEndPoint = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(duplexPipe);
        ArgumentNullException.ThrowIfNull(logger);

        this.duplexPipe = duplexPipe;
        this.decryptor = decryptor;
        this.encryptor = encryptor;
        this.logger = logger;
        this.remoteEndPoint = remoteEndPoint;
        this.localEndPoint = localEndPoint;
        this.idleTimeout = idleTimeout;
        this.TimeProvider = timeProvider ?? TimeProvider.System;
        this.Id = Guid.NewGuid();
        this.Source = decryptor?.Reader ?? duplexPipe.Input;
        this.outputWriter = new ExtendedPipeWriter(encryptor?.Writer ?? duplexPipe.Output, OutgoingBytesCounter);
        this.lastReceiveTimestamp = this.TimeProvider.GetTimestamp();
    }

    /// <inheritdoc />
    public event AsyncEventHandler<ReadOnlySequence<byte>>? PacketReceived;

    /// <inheritdoc />
    public event AsyncEventHandler? Disconnected;

    /// <summary>Raised once on the thread pool when idle duration reaches half of the configured timeout.</summary>
    public event Action? IdleProbeRequested;

    /// <summary>Raised when a framing, crypto, or data validation error closes the connection.</summary>
    public event Action<Exception>? MalformedPacketReceived;

    /// <inheritdoc />
    public Guid Id { get; }

    /// <inheritdoc />
    public bool Connected => Volatile.Read(ref this.disconnectStarted) == 0 && Volatile.Read(ref this.disposed) == 0;

    /// <inheritdoc />
    public EndPoint? EndPoint => this.remoteEndPoint;

    /// <inheritdoc />
    public EndPoint? LocalEndPoint => this.localEndPoint;

    /// <inheritdoc />
    public PipeWriter Output => this.outputWriter;

    /// <inheritdoc />
    public AsyncLock OutputLock { get; } = new();

    /// <summary>Gets or sets an optional predicate gating whether incoming packets continue to be accepted.</summary>
    public Func<bool>? ShouldAcceptPacket { get; set; }

    /// <summary>Gets what measures the time.</summary>
    internal TimeProvider TimeProvider { get; }

    /// <inheritdoc />
    protected override ILogger? ReaderLogger => this.logger;

    /// <inheritdoc />
    public override Task BeginReceiveAsync()
    {
        if (Interlocked.Exchange(ref this.receiveStarted, 1) != 0)
        {
            return Task.CompletedTask;
        }

        if (Interlocked.Exchange(ref this.connectionCountAdded, 1) == 0)
        {
            ConnectionCountCounter.Add(1);
        }

        this.lastReceiveTimestamp = this.TimeProvider.GetTimestamp();
        this.StartIdleWatchdog();
        return base.BeginReceiveAsync();
    }

    /// <inheritdoc />
    public async Task DisconnectAsync()
    {
        if (ReferenceEquals(CurrentDisconnectOwner.Value, this))
        {
            return;
        }

        if (Interlocked.Exchange(ref this.disconnectStarted, 1) != 0)
        {
#pragma warning disable VSTHRD003 // The first caller completes it, and it doesn't need this one.
            await this.disconnectCompleted.Task.ConfigureAwait(false);
#pragma warning restore VSTHRD003
            return;
        }

        try
        {
            if (Interlocked.Exchange(ref this.connectionCountAdded, 0) == 1)
            {
                ConnectionCountCounter.Add(-1);
            }

            this.StopIdleWatchdog();
            this.StopCapture();

            try
            {
                this.Source.CancelPendingRead();
                await this.Source.CompleteAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore concurrent completion.
            }

            try
            {
                this.outputWriter.CancelPendingFlush();
                await this.outputWriter.CompleteAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore concurrent completion.
            }

            if (this.duplexPipe is SocketPipe socketPipe)
            {
                // The one who is disconnected should still see the reason.
                await socketPipe.WaitUntilSentAsync(SendLimit).ConfigureAwait(false);
            }

            if (this.duplexPipe is IDisposable disposablePipe)
            {
                try
                {
                    disposablePipe.Dispose();
                }
                catch
                {
                    // Ignore transport dispose errors on teardown.
                }
            }

            var handler = this.Disconnected;
            if (handler is not null)
            {
                var previousOwner = CurrentDisconnectOwner.Value;
                CurrentDisconnectOwner.Value = this;
                try
                {
                    await handler.SafeInvokeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    this.logger.LogError(ex, "Disconnected handler threw for connection {ConnectionId}.", this.Id);
                }
                finally
                {
                    CurrentDisconnectOwner.Value = previousOwner;
                }
            }
        }
        finally
        {
            this.disconnectCompleted.TrySetResult();
        }
    }

    /// <inheritdoc />
    public void AddCaptureSink(IPacketCaptureSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        while (true)
        {
            var current = Volatile.Read(ref this.captureSinks);
            if (Array.IndexOf(current, sink) >= 0)
            {
                break;
            }

            var next = new IPacketCaptureSink[current.Length + 1];
            Array.Copy(current, next, current.Length);
            next[^1] = sink;
            if (ReferenceEquals(Interlocked.CompareExchange(ref this.captureSinks, next, current), current))
            {
                break;
            }
        }

        lock (this.captureSync)
        {
            if (this.capturePipe is null)
            {
                var options = new PipeOptions(pauseWriterThreshold: 0, resumeWriterThreshold: 0, useSynchronizationContext: false);
                this.capturePipe = new Pipe(options);
                this.captureReader = new CaptureFrameReader(
                    this.capturePipe.Reader,
                    packet => this.NotifyCaptureSinks(packet, sent: true),
                    ex =>
                    {
                        this.logger.LogWarning(ex, "Outgoing packet capture stopped due to malformed frame on {ConnectionId}.", this.Id);
                        this.StopCapture();
                    });
                this.outputWriter.PendingCaptureWriter = this.capturePipe.Writer;
                this.captureReaderTask = this.captureReader.BeginReceiveAsync();
            }
        }
    }

    /// <inheritdoc />
    public void RemoveCaptureSink(IPacketCaptureSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var removed = false;
        while (true)
        {
            var current = Volatile.Read(ref this.captureSinks);
            var index = Array.IndexOf(current, sink);
            if (index < 0)
            {
                break;
            }

            var next = current.Length == 1 ? Array.Empty<IPacketCaptureSink>() : new IPacketCaptureSink[current.Length - 1];
            if (index > 0)
            {
                Array.Copy(current, 0, next, 0, index);
            }

            if (index < current.Length - 1)
            {
                Array.Copy(current, index + 1, next, index, current.Length - index - 1);
            }

            if (ReferenceEquals(Interlocked.CompareExchange(ref this.captureSinks, next, current), current))
            {
                removed = true;
                break;
            }
        }

        if (removed && Volatile.Read(ref this.captureSinks).Length == 0)
        {
            this.StopCapture();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) != 0)
        {
            return;
        }

        this.StopIdleWatchdog();
        try
        {
#pragma warning disable VSTHRD002 // The specification says that it waits.
            this.DisconnectAsync().GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        }
        catch
        {
            // Dispose must not throw on shutdown.
        }

        this.PacketReceived = null;
        this.Disconnected = null;
        this.IdleProbeRequested = null;
        this.MalformedPacketReceived = null;
        this.StopCapture();
    }

    /// <inheritdoc />
    protected override async ValueTask ReadPacketAsync(ReadOnlySequence<byte> packet)
    {
        Interlocked.Exchange(ref this.lastReceiveTimestamp, this.TimeProvider.GetTimestamp());
        Interlocked.Exchange(ref this.idleProbeSent, 0);
        IncomingBytesCounter.Add(packet.Length);

        if (!this.Connected || (this.ShouldAcceptPacket is { } acceptCheck && !acceptCheck()))
        {
            await this.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        Activity? activity = null;
        if (ConnectionActivitySource.HasListeners())
        {
            activity = ConnectionActivitySource.StartActivity("Read Packet", ActivityKind.Server);
            if (activity is not null)
            {
                activity.SetTag("remoteEndPoint", this.EndPoint?.ToString());
                activity.SetTag("rawPacket", packet.ToArray().AsString());
            }
        }

        try
        {
            this.NotifyCaptureSinks(packet, sent: false);
            if (this.PacketReceived is { } handler)
            {
                await handler.SafeInvokeAsync(packet).ConfigureAwait(false);
            }
        }
        finally
        {
            activity?.Dispose();
        }
    }

    /// <inheritdoc />
    protected override async ValueTask OnCompleteAsync(Exception? exception)
    {
        if (exception is not null && IsMalformedException(exception))
        {
            if (exception is InvalidBlockChecksumException)
            {
                InvalidBlocksCounter.Add(1, new KeyValuePair<string, object?>("RemoteEndPoint", this.EndPoint?.ToString()));
            }

            try
            {
                this.MalformedPacketReceived?.Invoke(exception);
            }
            catch (Exception handlerError)
            {
                this.logger.LogWarning(handlerError, "MalformedPacketReceived handler threw on {ConnectionId}.", this.Id);
            }

            try
            {
                await this.outputWriter.CompleteAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore concurrent completion.
            }
        }

        await this.DisconnectAsync().ConfigureAwait(false);
    }

    private static bool IsMalformedException(Exception exception)
        => exception is InvalidBlockChecksumException
            or InvalidBlockSizeException
            or InvalidPacketCounterException
            or InvalidPacketHeaderException
            or InvalidDataException
            or ArgumentException;

    private void StartIdleWatchdog()
    {
        if (this.idleTimeout is not { } timeout || timeout <= TimeSpan.Zero)
        {
            return;
        }

        var intervalMs = Math.Clamp(timeout.TotalMilliseconds / 4.0, 50.0, 2000.0);
        var interval = TimeSpan.FromMilliseconds(intervalMs);
        this.idleWatchdogTimer = this.TimeProvider.CreateTimer(this.OnIdleWatchdogTick, timeout, interval, interval);
    }

    private void StopIdleWatchdog()
    {
        Interlocked.Exchange(ref this.idleWatchdogTimer, null)?.Dispose();
    }

    private void OnIdleWatchdogTick(object? state)
    {
        if (!this.Connected || state is not TimeSpan timeout)
        {
            return;
        }

        var elapsed = this.TimeProvider.GetElapsedTime(Interlocked.Read(ref this.lastReceiveTimestamp));
        if (elapsed >= timeout / 2 && Interlocked.CompareExchange(ref this.idleProbeSent, 1, 0) == 0)
        {
            ThreadPool.QueueUserWorkItem(
                static self =>
                {
                    try
                    {
                        self.IdleProbeRequested?.Invoke();
                    }
                    catch
                    {
                        // Probe callback errors must not crash timer threads.
                    }
                },
                this,
                preferLocal: false);
        }

        if (elapsed >= timeout)
        {
            this.StopIdleWatchdog();
            this.logger.LogInformation("Disconnecting idle connection {ConnectionId} ({EndPoint}) after {Elapsed}.", this.Id, this.EndPoint, elapsed);
            ThreadPool.QueueUserWorkItem(
                static self => _ = self.DisconnectAsync(),
                this,
                preferLocal: false);
        }
    }

    private void NotifyCaptureSinks(ReadOnlySequence<byte> packet, bool sent)
    {
        var sinks = Volatile.Read(ref this.captureSinks);
        if (sinks.Length == 0)
        {
            return;
        }

        byte[]? rented = null;
        ReadOnlySpan<byte> span;
        if (packet.IsSingleSegment)
        {
            span = packet.FirstSpan;
        }
        else
        {
            var length = (int)packet.Length;
            rented = ArrayPool<byte>.Shared.Rent(length);
            packet.CopyTo(rented);
            span = rented.AsSpan(0, length);
        }

        try
        {
            foreach (var sink in sinks)
            {
                try
                {
                    sink.PacketCaptured(span, sent);
                }
                catch (Exception ex)
                {
                    this.logger.LogWarning(ex, "Packet capture sink threw on connection {ConnectionId}.", this.Id);
                }
            }
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    private void StopCapture()
    {
        Pipe? pipeToComplete;
        lock (this.captureSync)
        {
            pipeToComplete = this.capturePipe;
            this.capturePipe = null;
            this.captureReader = null;
            this.captureReaderTask = null;
            this.outputWriter.PendingCaptureWriter = null;
        }

        if (pipeToComplete is not null)
        {
            try
            {
                pipeToComplete.Writer.Complete();
            }
            catch
            {
                // Ignore double completion.
            }
        }
    }
}
