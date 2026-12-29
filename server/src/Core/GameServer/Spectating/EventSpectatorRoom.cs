// <copyright file="EventSpectatorRoom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Spectating;

using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Thread-safe per-room event spectator relay that maintains exactly one shared upstream
/// observer subscription while one or more viewer sinks are attached.
/// </summary>
public sealed class EventSpectatorRoom : IEventSpectatorRoom, IDisposable
{
    private readonly Lock _sync = new();
    private readonly Lock _upstreamSync = new();
    private readonly Dictionary<string, ISpectatorSink> _viewers = new(StringComparer.Ordinal);
    private readonly Action<string>? _onAttachUpstream;
    private readonly Action<string>? _onDetachUpstream;
    private readonly Action<string, string, Exception>? _onSinkError;
    private readonly TimeProvider _timeProvider;

    private bool _isUpstreamAttached;
    private bool _isClosed;
    private bool _isDisposed;
    private long _sequence;
    private long _publishedFrames;
    private long _failedDeliveries;

    /// <summary>Initializes a new instance of the <see cref="EventSpectatorRoom"/> class.</summary>
    /// <param name="roomId">The identifier of the event instance or room.</param>
    /// <param name="maxViewers">The maximum number of simultaneous viewers allowed.</param>
    /// <param name="onAttachUpstream">Optional callback invoked once when viewers transition from 0 to 1.</param>
    /// <param name="onDetachUpstream">Optional callback invoked once when viewers transition from 1 to 0, or on close/dispose.</param>
    /// <param name="onSinkError">Optional callback invoked when a viewer sink throws during delivery.</param>
    /// <param name="timeProvider">Optional clock used for emitted frame timestamps.</param>
    public EventSpectatorRoom(
        string roomId,
        int maxViewers,
        Action<string>? onAttachUpstream = null,
        Action<string>? onDetachUpstream = null,
        Action<string, string, Exception>? onSinkError = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxViewers, 1);

        this.RoomId = roomId;
        this.MaxViewers = maxViewers;
        this._onAttachUpstream = onAttachUpstream;
        this._onDetachUpstream = onDetachUpstream;
        this._onSinkError = onSinkError;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public string RoomId { get; }

    /// <inheritdoc />
    public int MaxViewers { get; }

    /// <inheritdoc />
    public int ViewerCount
    {
        get
        {
            lock (this._sync)
            {
                return this._viewers.Count;
            }
        }
    }

    /// <inheritdoc />
    public bool IsUpstreamAttached
    {
        get
        {
            lock (this._sync)
            {
                return this._isUpstreamAttached;
            }
        }
    }

    /// <inheritdoc />
    public SpectatorJoinResult TryJoin(ISpectatorSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentException.ThrowIfNullOrWhiteSpace(sink.ViewerId);

        bool shouldAttach;
        lock (this._sync)
        {
            if (this._isDisposed)
            {
                return SpectatorJoinResult.Disposed;
            }

            if (this._isClosed)
            {
                return SpectatorJoinResult.RoomClosed;
            }

            if (this._viewers.ContainsKey(sink.ViewerId))
            {
                return SpectatorJoinResult.AlreadyJoined;
            }

            if (this._viewers.Count >= this.MaxViewers)
            {
                return SpectatorJoinResult.RoomFull;
            }

            this._viewers.Add(sink.ViewerId, sink);
            shouldAttach = this._viewers.Count == 1;
        }

        if (shouldAttach)
        {
            try
            {
                this.ReconcileUpstream();
            }
            catch
            {
                lock (this._sync)
                {
                    this._viewers.Remove(sink.ViewerId);
                }

                this.ReconcileUpstream();
                throw;
            }
        }

        return SpectatorJoinResult.Joined;
    }

    /// <inheritdoc />
    public bool Leave(string viewerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(viewerId);

        bool removed;
        bool shouldDetach;
        lock (this._sync)
        {
            removed = this._viewers.Remove(viewerId);
            shouldDetach = removed && this._viewers.Count == 0;
        }

        if (shouldDetach)
        {
            this.ReconcileUpstream();
        }

        return removed;
    }

    /// <inheritdoc />
    public async ValueTask<int> PublishAsync(string eventKind, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventKind);

        ISpectatorSink[] targets;
        SpectatorEventFrame frame;
        lock (this._sync)
        {
            if (this._isClosed || this._isDisposed || this._viewers.Count == 0)
            {
                return 0;
            }

            var sequence = ++this._sequence;
            this._publishedFrames++;
            frame = new SpectatorEventFrame(this.RoomId, sequence, this._timeProvider.GetUtcNow(), eventKind, payload);
            targets = [.. this._viewers.Values];
        }

        foreach (var sink in targets)
        {
            try
            {
                await sink.DeliverAsync(frame, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // One failing viewer sink must not disrupt the room or other spectators.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Interlocked.Increment(ref this._failedDeliveries);
                this._onSinkError?.Invoke(this.RoomId, sink.ViewerId, exception);
            }
        }

        return targets.Length;
    }

    /// <inheritdoc />
    public SpectatorRoomSnapshot GetSnapshot()
    {
        lock (this._sync)
        {
            return new SpectatorRoomSnapshot(
                this.RoomId,
                this._viewers.Count,
                this.MaxViewers,
                this._isUpstreamAttached,
                this._sequence,
                this._publishedFrames,
                Interlocked.Read(ref this._failedDeliveries),
                this._isClosed);
        }
    }

    /// <summary>Closes the room, clears all attached viewers, and detaches upstream once if attached.</summary>
    public void Close()
    {
        lock (this._sync)
        {
            if (this._isClosed)
            {
                return;
            }

            this._isClosed = true;
            this._viewers.Clear();
        }

        this.ReconcileUpstream();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (this._sync)
        {
            if (this._isDisposed)
            {
                return;
            }

            this._isClosed = true;
            this._isDisposed = true;
            this._viewers.Clear();
        }

        this.ReconcileUpstream();
    }

    private void ReconcileUpstream()
    {
        lock (this._upstreamSync)
        {
            while (true)
            {
                bool shouldAttach;
                bool isAttached;
                lock (this._sync)
                {
                    shouldAttach = !this._isClosed && !this._isDisposed && this._viewers.Count > 0;
                    isAttached = this._isUpstreamAttached;
                    if (shouldAttach == isAttached)
                    {
                        return;
                    }
                }

                if (shouldAttach)
                {
                    this._onAttachUpstream?.Invoke(this.RoomId);
                    lock (this._sync)
                    {
                        this._isUpstreamAttached = true;
                    }
                }
                else
                {
                    try
                    {
                        this._onDetachUpstream?.Invoke(this.RoomId);
                    }
                    finally
                    {
                        lock (this._sync)
                        {
                            this._isUpstreamAttached = false;
                        }
                    }
                }
            }
        }
    }
}
