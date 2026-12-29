// <copyright file="EventSpectatorRelay.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Spectating;

using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Manages shared <see cref="EventSpectatorRoom"/> instances across active event rooms,
/// creating rooms lazily on first viewer and pruning them immediately when the last viewer leaves.
/// </summary>
public sealed class EventSpectatorRelay : IEventSpectatorRelay, IDisposable
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, EventSpectatorRoom> _rooms = new(StringComparer.Ordinal);
    private readonly int _defaultMaxViewersPerRoom;
    private readonly Action<string>? _onAttachUpstream;
    private readonly Action<string>? _onDetachUpstream;
    private readonly Action<string, string, Exception>? _onSinkError;
    private readonly TimeProvider _timeProvider;

    private bool _isDisposed;

    /// <summary>Initializes a new instance of the <see cref="EventSpectatorRelay"/> class.</summary>
    /// <param name="defaultMaxViewersPerRoom">Maximum simultaneous viewers allowed per room.</param>
    /// <param name="onAttachUpstream">Optional callback invoked once per room when viewers transition 0 to 1.</param>
    /// <param name="onDetachUpstream">Optional callback invoked once per room when viewers transition 1 to 0, or on close/dispose.</param>
    /// <param name="onSinkError">Optional callback invoked when a viewer sink throws during delivery.</param>
    /// <param name="timeProvider">Optional clock used for emitted frame timestamps.</param>
    public EventSpectatorRelay(
        int defaultMaxViewersPerRoom = 64,
        Action<string>? onAttachUpstream = null,
        Action<string>? onDetachUpstream = null,
        Action<string, string, Exception>? onSinkError = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(defaultMaxViewersPerRoom, 1);

        this._defaultMaxViewersPerRoom = defaultMaxViewersPerRoom;
        this._onAttachUpstream = onAttachUpstream;
        this._onDetachUpstream = onDetachUpstream;
        this._onSinkError = onSinkError;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public int ActiveRoomCount
    {
        get
        {
            lock (this._sync)
            {
                return this._rooms.Count;
            }
        }
    }

    /// <inheritdoc />
    public int TotalViewerCount
    {
        get
        {
            lock (this._sync)
            {
                return this._rooms.Values.Sum(room => room.ViewerCount);
            }
        }
    }

    /// <inheritdoc />
    public SpectatorJoinResult JoinRoom(string roomId, ISpectatorSink sink)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentException.ThrowIfNullOrWhiteSpace(sink.ViewerId);

        EventSpectatorRoom room;
        bool created = false;
        lock (this._sync)
        {
            if (this._isDisposed)
            {
                return SpectatorJoinResult.Disposed;
            }

            if (!this._rooms.TryGetValue(roomId, out room!))
            {
                room = new EventSpectatorRoom(
                    roomId,
                    this._defaultMaxViewersPerRoom,
                    this._onAttachUpstream,
                    this._onDetachUpstream,
                    this._onSinkError,
                    this._timeProvider);
                this._rooms.Add(roomId, room);
                created = true;
            }
        }

        try
        {
            var result = room.TryJoin(sink);
            if (created && result != SpectatorJoinResult.Joined)
            {
                this.RemoveIfEmpty(roomId, room);
            }

            return result;
        }
        catch
        {
            if (created)
            {
                this.RemoveIfEmpty(roomId, room);
            }

            throw;
        }
    }

    /// <inheritdoc />
    public bool LeaveRoom(string roomId, string viewerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(viewerId);

        EventSpectatorRoom? room;
        lock (this._sync)
        {
            if (!this._rooms.TryGetValue(roomId, out room))
            {
                return false;
            }
        }

        var removed = room.Leave(viewerId);
        if (removed && room.ViewerCount == 0)
        {
            this.RemoveIfEmpty(roomId, room);
        }

        return removed;
    }

    /// <inheritdoc />
    public int RemoveViewerFromAllRooms(string viewerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(viewerId);

        KeyValuePair<string, EventSpectatorRoom>[] snapshot;
        lock (this._sync)
        {
            snapshot = [.. this._rooms];
        }

        var removedCount = 0;
        foreach (var (roomId, room) in snapshot)
        {
            if (room.Leave(viewerId))
            {
                removedCount++;
                if (room.ViewerCount == 0)
                {
                    this.RemoveIfEmpty(roomId, room);
                }
            }
        }

        return removedCount;
    }

    /// <inheritdoc />
    public ValueTask<int> PublishAsync(string roomId, string eventKind, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventKind);

        EventSpectatorRoom? room;
        lock (this._sync)
        {
            if (!this._rooms.TryGetValue(roomId, out room))
            {
                return ValueTask.FromResult(0);
            }
        }

        return room.PublishAsync(eventKind, payload, cancellationToken);
    }

    /// <inheritdoc />
    public bool CloseRoom(string roomId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        EventSpectatorRoom? room;
        lock (this._sync)
        {
            if (!this._rooms.Remove(roomId, out room))
            {
                return false;
            }
        }

        room.Dispose();
        return true;
    }

    /// <inheritdoc />
    public SpectatorRoomSnapshot? GetRoomSnapshot(string roomId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        lock (this._sync)
        {
            return this._rooms.TryGetValue(roomId, out var room) ? room.GetSnapshot() : null;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<SpectatorRoomSnapshot> GetSnapshots()
    {
        lock (this._sync)
        {
            return [.. this._rooms.Values.Select(room => room.GetSnapshot()).OrderBy(snapshot => snapshot.RoomId, StringComparer.Ordinal)];
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        EventSpectatorRoom[] toDispose;
        lock (this._sync)
        {
            if (this._isDisposed)
            {
                return;
            }

            this._isDisposed = true;
            toDispose = [.. this._rooms.Values];
            this._rooms.Clear();
        }

        foreach (var room in toDispose)
        {
            room.Dispose();
        }
    }

    private void RemoveIfEmpty(string roomId, EventSpectatorRoom room)
    {
        bool shouldDispose = false;
        lock (this._sync)
        {
            if (this._rooms.TryGetValue(roomId, out var current) && ReferenceEquals(current, room) && room.ViewerCount == 0)
            {
                this._rooms.Remove(roomId);
                shouldDispose = true;
            }
        }

        if (shouldDispose)
        {
            room.Dispose();
        }
    }
}
