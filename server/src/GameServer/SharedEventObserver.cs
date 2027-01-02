// <copyright file="SharedEventObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Channels;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;

/// <summary>Supported 3D live event room kinds.</summary>
public enum SpectatableEventKind
{
    /// <summary>Blood Castle (PvE; Classic allows 1–6).</summary>
    BloodCastle,

    /// <summary>Devil Square (PvE; Classic allows 1–4).</summary>
    DevilSquare,

    /// <summary>Chaos Castle (PvE; excluded on Classic).</summary>
    ChaosCastle,

    /// <summary>Illusion Temple (PvE; excluded on Classic).</summary>
    IllusionTemple,

    /// <summary>Castle Siege (competitive PvP: delayed ~30s, health hidden).</summary>
    CastleSiege,

    /// <summary>Arena 5v5 (competitive PvP: delayed ~30s, health hidden).</summary>
    Arena5v5,
}

/// <summary>Canonical key identifying one running live event room.</summary>
public readonly record struct EventRoomKey(string RealmKey, SpectatableEventKind Kind, int Level, int InstanceIndex = 0, int ServerId = 0)
{
    /// <summary>Gets the compact URL-safe room identifier (unique across realm, game server, event kind, level, and instance).</summary>
    public string RoomId => $"{this.RealmKey.ToLowerInvariant()}-gs{this.ServerId}-{this.Kind.ToString().ToLowerInvariant()}-{this.Level}-{this.InstanceIndex}";
}

/// <summary>Public room info returned by <c>GET /api/website/live-events/rooms</c> (no host KB/s or MB telemetry).</summary>
public sealed record EventRoomPublicInfo(
    [property: JsonPropertyName("roomId")] string RoomId,
    [property: JsonPropertyName("eventKind")] string EventKind,
    [property: JsonPropertyName("eventLevel")] int EventLevel,
    [property: JsonPropertyName("serverId")] int ServerId,
    [property: JsonPropertyName("mapId")] int MapId,
    [property: JsonPropertyName("mapName")] string MapName,
    [property: JsonPropertyName("mapNameVi")] string MapNameVi,
    [property: JsonPropertyName("viewerCount")] int ViewerCount,
    [property: JsonPropertyName("isPvp")] bool IsPvp,
    [property: JsonPropertyName("delaySeconds")] int DelaySeconds,
    [property: JsonPropertyName("healthHidden")] bool HealthHidden,
    [property: JsonPropertyName("endsUtc")] DateTimeOffset? EndsUtc);

/// <summary>Snapshot metrics for one live event room.</summary>
public sealed record EventRoomMetrics(
    string RoomId,
    string RealmKey,
    SpectatableEventKind Kind,
    int Level,
    int MapId,
    string MapName,
    string MapNameVi,
    bool IsPvp,
    int DelaySeconds,
    bool HealthHidden,
    int ViewerCount,
    double OutboundKbps,
    double SessionMb,
    int ObserverAttachCount,
    DateTimeOffset? EndsUtc);

/// <summary>Global telemetry snapshot for <c>/live-view</c> Event Live panel.</summary>
public sealed record EventLiveTelemetrySnapshot(
    bool Enabled,
    int TotalViewers,
    double TotalOutboundKbps,
    double TotalSessionMb,
    long SlowDisconnects,
    long CapRejections,
    IReadOnlyList<EventRoomMetrics> Rooms);

/// <summary>Result of attempting to subscribe a viewer to an event room.</summary>
public sealed record EventViewerJoinResult(
    bool Accepted,
    EventViewerSubscription? Subscription,
    string? ErrorCode);

/// <summary>Realm rules enforcing Classic 0.97d bounds for live event viewing.</summary>
public static class EventSpectatorRealmRules
{
    /// <summary>Returns whether <paramref name="kind"/> at <paramref name="level"/> may be watched on <paramref name="realmKey"/>.</summary>
    public static bool IsEventAllowed(string realmKey, SpectatableEventKind kind, int level)
    {
        if (string.Equals(realmKey, "classic", StringComparison.OrdinalIgnoreCase))
        {
            return kind switch
            {
                SpectatableEventKind.BloodCastle => level >= 1 && level <= ClassicRules.HighestBloodCastle,
                SpectatableEventKind.DevilSquare => level >= 1 && level <= ClassicRules.HighestDevilSquare,
                _ => false,
            };
        }

        return level >= 0;
    }

    /// <summary>Returns whether <paramref name="kind"/> is competitive PvP (delayed ~30s anti-ghosting).</summary>
    public static bool IsCompetitivePvp(SpectatableEventKind kind)
        => kind is SpectatableEventKind.CastleSiege
            or SpectatableEventKind.Arena5v5
            or SpectatableEventKind.ChaosCastle
            or SpectatableEventKind.IllusionTemple;
}

/// <summary>One viewer's read-only bounded subscription to a <see cref="SharedEventRoom"/>.</summary>
public sealed class EventViewerSubscription : IDisposable
{
    private readonly Channel<LiveSpectatorFrame> _channel;
    private readonly Action<EventViewerSubscription> _onDispose;
    private string? _endReason;
    private int _disposed;

    internal EventViewerSubscription(
        string viewerId,
        string roomId,
        int queueCapacity,
        Action<EventViewerSubscription> onDispose)
    {
        this.ViewerId = viewerId;
        this.RoomId = roomId;
        this._onDispose = onDispose;
        this._channel = Channel.CreateBounded<LiveSpectatorFrame>(new BoundedChannelOptions(Math.Max(1, queueCapacity))
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
    }

    /// <summary>Gets the opaque viewer identifier (no account/login data).</summary>
    public string ViewerId { get; }

    /// <summary>Gets the room ID this viewer is subscribed to.</summary>
    public string RoomId { get; }

    /// <summary>Gets the close reason, if closed.</summary>
    public string? EndReason => Volatile.Read(ref this._endReason);

    /// <summary>Gets a value indicating whether the subscription has been closed.</summary>
    public bool IsClosed => Volatile.Read(ref this._disposed) != 0;

    /// <summary>Reads all queued frames until the subscription ends.</summary>
    public async IAsyncEnumerable<LiveSpectatorFrame> ReadAllAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var frame in this._channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return frame;
        }
    }

    internal bool TryEnqueue(LiveSpectatorFrame frame)
        => Volatile.Read(ref this._disposed) == 0 && this._channel.Writer.TryWrite(frame);

    internal void Close(string reason)
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        Volatile.Write(ref this._endReason, reason);
        var endFrame = new LiveSpectatorFrame(
            LiveSpectatorFrameKind.Message,
            JsonSerializer.SerializeToUtf8Bytes(new { type = "end", reason }));
        this._channel.Writer.TryWrite(endFrame);
        this._channel.Writer.TryComplete();
        this._onDispose(this);
    }

    /// <inheritdoc />
    public void Dispose() => this.Close("closed");
}

/// <summary>
/// One shared observer per running event room that filters packets with <see cref="SpectatorRoomScope.EventPublic"/>,
/// maintains a scene snapshot for late joiners, optionally buffers frames for ~30s in competitive PvP,
/// and fans out to all connected viewers with O(1) GameServer cost.
/// </summary>
public sealed class SharedEventRoom
{
    private readonly object _gate = new();
    private readonly object _attachTransitionGate = new();
    private readonly Dictionary<string, EventViewerSubscription> _viewers = new(StringComparer.Ordinal);
    private readonly Dictionary<ushort, byte[]> _liveEntities = new();
    private readonly Queue<(DateTimeOffset ReleaseAtUtc, LiveSpectatorFrame? Frame, Action? SnapshotApply)> _delayQueue = new();
    private readonly Action<bool>? _onObserverAttachedChanged;
    private readonly Action? _beforeLateJoinSnapshot;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly int _viewerQueueCapacity;
    private readonly DateTimeOffset _startedUtc;
    private long _totalBytesSent;
    private long _slowDisconnects;
    private int _observerAttachCount;
    private bool _observerAttached;
    private bool _closed;

    /// <summary>Initializes a new instance of the <see cref="SharedEventRoom"/> class.</summary>
    public SharedEventRoom(
        EventRoomKey key,
        int mapId,
        string mapName,
        string mapNameVi,
        DateTimeOffset? endsUtc = null,
        int pvpDelaySeconds = 30,
        bool? hideHealthOverride = null,
        int viewerQueueCapacity = 4096,
        Action<bool>? onObserverAttachedChanged = null,
        Func<DateTimeOffset>? utcNow = null,
        Action? beforeLateJoinSnapshot = null)
    {
        this.Key = key;
        this.MapId = mapId;
        this.MapName = mapName;
        this.MapNameVi = mapNameVi;
        this.EndsUtc = endsUtc;
        this.IsPvp = EventSpectatorRealmRules.IsCompetitivePvp(key.Kind);
        this.DelaySeconds = this.IsPvp ? Math.Max(0, pvpDelaySeconds) : 0;
        // Health/shield (0x26) is hidden in every public event room (both PvE and PvP) by default.
        this.HealthHidden = hideHealthOverride ?? true;
        this._viewerQueueCapacity = Math.Max(1, viewerQueueCapacity);
        this._onObserverAttachedChanged = onObserverAttachedChanged;
        this._beforeLateJoinSnapshot = beforeLateJoinSnapshot;
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        this._startedUtc = this._utcNow();
    }

    /// <summary>Gets the canonical room key.</summary>
    public EventRoomKey Key { get; }

    /// <summary>Gets the event map ID.</summary>
    public int MapId { get; }

    /// <summary>Gets the English map name.</summary>
    public string MapName { get; }

    /// <summary>Gets the Vietnamese map name.</summary>
    public string MapNameVi { get; }

    /// <summary>Gets the UTC end time if known.</summary>
    public DateTimeOffset? EndsUtc { get; }

    /// <summary>Gets a value indicating whether this room is competitive PvP.</summary>
    public bool IsPvp { get; }

    /// <summary>Gets the anti-ghosting output delay in seconds.</summary>
    public int DelaySeconds { get; }

    /// <summary>Gets a value indicating whether health/shield packets (<c>0x26</c>) are stripped.</summary>
    public bool HealthHidden { get; }

    /// <summary>Gets the number of times the single shared observer was attached.</summary>
    public int ObserverAttachCount => Volatile.Read(ref this._observerAttachCount);

    /// <summary>Gets a value indicating whether the shared observer is currently attached.</summary>
    public bool IsObserverAttached => Volatile.Read(ref this._observerAttached);

    /// <summary>Gets the current number of active viewers.</summary>
    public int ViewerCount
    {
        get
        {
            lock (this._gate)
            {
                return this._viewers.Count;
            }
        }
    }

    /// <summary>Gets the number of slow viewers dropped from this room.</summary>
    public long SlowDisconnects => Interlocked.Read(ref this._slowDisconnects);

    /// <summary>Upserts the single current public snapshot frame for an alive object (replaces any older frame for <paramref name="objectId"/>).</summary>
    public bool RecordSnapshotFrame(ushort objectId, ReadOnlySpan<byte> rawPacket, SpectatorPacketDirection direction = SpectatorPacketDirection.ServerToClient, bool immediate = false)
    {
        if (!TryValidatePublicFrame(rawPacket, direction, this.HealthHidden))
        {
            return false;
        }

        var now = this._utcNow();
        var data = rawPacket.ToArray();
        lock (this._gate)
        {
            if (!immediate && (this._delayQueue.Count > 0 || this.DelaySeconds > 0))
            {
                this._delayQueue.Enqueue((now.AddSeconds(this.DelaySeconds), null, () => this._liveEntities[objectId] = data));
            }
            else
            {
                this._liveEntities[objectId] = data;
            }
        }

        return true;
    }

    /// <summary>Removes an object from the live scene snapshot when it leaves the map or dies (delayed alongside the stream in PvP).</summary>
    public void RemoveSnapshotObject(ushort objectId)
    {
        var now = this._utcNow();
        lock (this._gate)
        {
            if (this._delayQueue.Count > 0 || this.DelaySeconds > 0)
            {
                this._delayQueue.Enqueue((now.AddSeconds(this.DelaySeconds), null, () => this._liveEntities.Remove(objectId)));
            }
            else
            {
                this._liveEntities.Remove(objectId);
            }
        }
    }

    /// <summary>Gets the current bounded live-entity snapshot count (for diagnostics/tests).</summary>
    public int LiveEntityCount
    {
        get
        {
            lock (this._gate)
            {
                return this._liveEntities.Count;
            }
        }
    }

    /// <summary>Publishes one raw game packet from the shared observer to all viewers (after EventPublic filtering and optional PvP delay).</summary>
    public bool PublishPacket(ReadOnlySpan<byte> rawPacket, SpectatorPacketDirection direction = SpectatorPacketDirection.ServerToClient)
    {
        if (!TryValidatePublicFrame(rawPacket, direction, this.HealthHidden))
        {
            return false;
        }

        var frame = new LiveSpectatorFrame(LiveSpectatorFrameKind.Packet, rawPacket.ToArray());
        var now = this._utcNow();
        List<EventViewerSubscription> toDrop = [];

        lock (this._gate)
        {
            if (this._closed)
            {
                return false;
            }

            if (this.DelaySeconds > 0)
            {
                this._delayQueue.Enqueue((now.AddSeconds(this.DelaySeconds), frame, null));
                this.FlushReadyLocked(now, toDrop);
            }
            else
            {
                this.BroadcastLocked(frame, toDrop);
            }
        }

        DropSlowViewers(toDrop);
        return true;
    }

    /// <summary>Releases any delayed PvP frames whose release timestamp has elapsed.</summary>
    public int FlushDelayedFrames()
    {
        var now = this._utcNow();
        List<EventViewerSubscription> toDrop = [];
        int flushed;
        lock (this._gate)
        {
            flushed = this.FlushReadyLocked(now, toDrop);
        }

        DropSlowViewers(toDrop);
        return flushed;
    }

    /// <summary>Builds the public room descriptor returned by <c>/rooms</c> (excludes host-only KB/s, MB, and attach count).</summary>
    public EventRoomPublicInfo GetPublicInfo()
        => new(
            this.Key.RoomId,
            this.Key.Kind.ToString(),
            this.Key.Level,
            this.Key.ServerId,
            this.MapId,
            this.MapName,
            this.MapNameVi,
            this.ViewerCount,
            this.IsPvp,
            this.DelaySeconds,
            this.HealthHidden,
            this.EndsUtc);

    /// <summary>Builds a metrics snapshot for AdminPanel <c>/live-view</c>.</summary>
    public EventRoomMetrics GetMetrics()
    {
        var elapsedSeconds = Math.Max(1.0, (this._utcNow() - this._startedUtc).TotalSeconds);
        var bytes = Interlocked.Read(ref this._totalBytesSent);
        var kbps = (bytes / 1024.0) / elapsedSeconds;
        var mb = bytes / (1024.0 * 1024.0);
        return new EventRoomMetrics(
            this.Key.RoomId,
            this.Key.RealmKey,
            this.Key.Kind,
            this.Key.Level,
            this.MapId,
            this.MapName,
            this.MapNameVi,
            this.IsPvp,
            this.DelaySeconds,
            this.HealthHidden,
            this.ViewerCount,
            Math.Round(kbps, 2),
            Math.Round(mb, 3),
            this.ObserverAttachCount,
            this.EndsUtc);
    }

    /// <summary>Clears cached snapshot entities and any queued delayed frames (called when the last viewer detaches).</summary>
    internal void ClearBuffers()
    {
        lock (this._gate)
        {
            this._liveEntities.Clear();
            this._delayQueue.Clear();
        }
    }

    internal EventViewerSubscription? TrySubscribe(int maxPerRoom, out string? errorCode)
    {
        errorCode = null;
        EventViewerSubscription sub;
        int viewerCount;
        bool wasEmpty;

        lock (this._gate)
        {
            if (this._closed)
            {
                errorCode = "room_not_found";
                return null;
            }

            if (this._viewers.Count >= maxPerRoom)
            {
                errorCode = "cap_reached";
                return null;
            }

            wasEmpty = this._viewers.Count == 0;
            var viewerId = Guid.NewGuid().ToString("N");
            sub = new EventViewerSubscription(viewerId, this.Key.RoomId, this._viewerQueueCapacity, this.OnViewerClosed);
            this._viewers[viewerId] = sub;
            viewerCount = this._viewers.Count;
        }

        if (wasEmpty)
        {
            this.ReconcileObserverAttachment();
        }
        else if (this.DelaySeconds == 0)
        {
            // Refresh live positions for late joiners in non-delayed rooms without broadcasting to existing viewers.
            this._beforeLateJoinSnapshot?.Invoke();
        }

        List<byte[]> snapshotCopy;
        lock (this._gate)
        {
            snapshotCopy = [.. this._liveEntities.Values];
        }

        var waitingDelaySeconds = this.DelaySeconds > 0 && snapshotCopy.Count == 0 ? this.DelaySeconds : 0;
        var helloBytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "hello",
            realm = this.Key.RealmKey,
            roomId = this.Key.RoomId,
            eventKind = this.Key.Kind.ToString(),
            eventLevel = this.Key.Level,
            mapId = this.MapId,
            mapName = this.MapName,
            mapNameVi = this.MapNameVi,
            clientVersion = "20404",
            isPvp = this.IsPvp,
            delaySeconds = this.DelaySeconds,
            waitingDelaySeconds,
            healthHidden = this.HealthHidden,
            viewerCount,
            endsUtc = this.EndsUtc,
        });
        sub.TryEnqueue(new LiveSpectatorFrame(LiveSpectatorFrameKind.Message, helloBytes));
        Interlocked.Add(ref this._totalBytesSent, helloBytes.Length);

        // Late joiners immediately receive the full current scene snapshot before live deltas.
        foreach (var pkt in snapshotCopy)
        {
            if (!sub.TryEnqueue(new LiveSpectatorFrame(LiveSpectatorFrameKind.Packet, pkt)))
            {
                Interlocked.Increment(ref this._slowDisconnects);
                sub.Close("too_slow");
                errorCode = "too_slow";
                return null;
            }

            Interlocked.Add(ref this._totalBytesSent, pkt.Length);
        }

        return sub;
    }

    internal void CloseAllViewers(string reason, bool closeRoom)
    {
        List<EventViewerSubscription> snapshot;
        lock (this._gate)
        {
            if (closeRoom)
            {
                this._closed = true;
                this._delayQueue.Clear();
                this._liveEntities.Clear();
            }

            snapshot = [.. this._viewers.Values];
            this._viewers.Clear();
        }

        foreach (var viewer in snapshot)
        {
            viewer.Close(reason);
        }

        this.ReconcileObserverAttachment();
    }

    private static bool TryValidatePublicFrame(ReadOnlySpan<byte> rawPacket, SpectatorPacketDirection direction, bool hideHealth)
    {
        if (!SpectatorSessionManager.TryExtractPacketHeader(rawPacket, out var code, out var subCode))
        {
            return false;
        }

        return SpectatorPacketAllowlist.IsAllowed(SpectatorRoomScope.EventPublic, direction, code, subCode, hideHealth);
    }

    private static void DropSlowViewers(List<EventViewerSubscription> toDrop)
    {
        foreach (var viewer in toDrop)
        {
            viewer.Close("too_slow");
        }
    }

    private int FlushReadyLocked(DateTimeOffset now, List<EventViewerSubscription> toDrop)
    {
        var count = 0;
        while (this._delayQueue.Count > 0 && this._delayQueue.Peek().ReleaseAtUtc <= now)
        {
            var (_, frame, snapshotApply) = this._delayQueue.Dequeue();
            if (snapshotApply is not null)
            {
                snapshotApply();
                continue;
            }

            if (frame is { } f)
            {
                this.BroadcastLocked(f, toDrop);
                count++;
            }
        }

        return count;
    }

    private void BroadcastLocked(LiveSpectatorFrame frame, List<EventViewerSubscription> toDrop)
    {
        foreach (var viewer in this._viewers.Values)
        {
            if (viewer.TryEnqueue(frame))
            {
                Interlocked.Add(ref this._totalBytesSent, frame.Data.Length);
            }
            else
            {
                Interlocked.Increment(ref this._slowDisconnects);
                toDrop.Add(viewer);
            }
        }
    }

    private void OnViewerClosed(EventViewerSubscription sub)
    {
        bool shouldReconcile;
        lock (this._gate)
        {
            this._viewers.Remove(sub.ViewerId);
            shouldReconcile = this._viewers.Count == 0 && this._observerAttached;
        }

        if (shouldReconcile)
        {
            this.ReconcileObserverAttachment();
        }
    }

    /// <summary>Serializes attach/detach transitions and re-checks the current viewer count inside the transition lock.</summary>
    private void ReconcileObserverAttachment()
    {
        lock (this._attachTransitionGate)
        {
            bool target;
            lock (this._gate)
            {
                target = !this._closed && this._viewers.Count > 0;
                if (target == this._observerAttached)
                {
                    return;
                }

                this._observerAttached = target;
                if (target)
                {
                    Interlocked.Increment(ref this._observerAttachCount);
                }
            }

            this._onObserverAttachedChanged?.Invoke(target);
        }
    }
}

/// <summary>
/// Host-local fan-out hub coordinating all active <see cref="SharedEventRoom"/> instances,
/// enforcing global/per-room caps, switch-off teardown, and emergency disconnects.
/// </summary>
public sealed class EventSpectatorFanoutHub
{
    /// <summary>Gets the shared host-local hub instance used by GameServer and AdminPanel <c>/live-view</c>.</summary>
    public static EventSpectatorFanoutHub Default { get; } = new();

    private readonly object _joinGate = new();
    private readonly ConcurrentDictionary<string, SharedEventRoom> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _enabled;
    private long _capRejections;

    /// <summary>Initializes a new instance of the <see cref="EventSpectatorFanoutHub"/> class.</summary>
    public EventSpectatorFanoutHub(
        bool enabled = false,
        int maxEventSpectators = 20,
        int maxSpectatorsPerRoom = 10,
        bool requireAuthenticatedViewer = true)
    {
        this._enabled = enabled;
        this.MaxEventSpectators = Math.Max(1, maxEventSpectators);
        this.MaxSpectatorsPerRoom = Math.Clamp(maxSpectatorsPerRoom, 1, this.MaxEventSpectators);
        this.RequireAuthenticatedViewer = requireAuthenticatedViewer;
    }

    /// <summary>Gets a value indicating whether live event viewing is switched on.</summary>
    public bool Enabled => this._enabled;

    /// <summary>Gets or sets the maximum simultaneous event viewers across all rooms.</summary>
    public int MaxEventSpectators { get; set; }

    /// <summary>Gets or sets the maximum simultaneous viewers inside a single room.</summary>
    public int MaxSpectatorsPerRoom { get; set; }

    /// <summary>Gets or sets whether viewers must be authenticated.</summary>
    public bool RequireAuthenticatedViewer { get; set; }

    /// <summary>Registers or retrieves a running event room.</summary>
    public SharedEventRoom OpenRoom(SharedEventRoom room)
    {
        this._rooms[room.Key.RoomId] = room;
        return room;
    }

    /// <summary>Gets an active room by ID.</summary>
    public SharedEventRoom? GetRoom(string roomId)
        => this._rooms.TryGetValue(roomId, out var room) ? room : null;

    /// <summary>Returns all active public room descriptors for a realm (or all realms when <paramref name="realmKey"/> is null).</summary>
    public IReadOnlyList<EventRoomPublicInfo> GetPublicRooms(string? realmKey = null)
        => [.. this._rooms.Values
            .Where(r => realmKey is null || string.Equals(r.Key.RealmKey, realmKey, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.GetPublicInfo())];

    /// <summary>Returns all active room metrics for a realm (or all realms when <paramref name="realmKey"/> is null).</summary>
    public IReadOnlyList<EventRoomMetrics> GetRooms(string? realmKey = null)
        => [.. this._rooms.Values
            .Where(r => realmKey is null || string.Equals(r.Key.RealmKey, realmKey, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.GetMetrics())];

    /// <summary>Attempts to subscribe one viewer to <paramref name="roomId"/>.</summary>
    public EventViewerJoinResult Join(string realmKey, string roomId, bool isAuthenticated = true, bool isHostLinked = true)
    {
        if (!this._enabled || !isHostLinked)
        {
            return new EventViewerJoinResult(false, null, "feature_disabled");
        }

        if (this.RequireAuthenticatedViewer && !isAuthenticated)
        {
            return new EventViewerJoinResult(false, null, "unauthorized");
        }

        if (!this._rooms.TryGetValue(roomId, out var room)
            || !string.Equals(room.Key.RealmKey, realmKey, StringComparison.OrdinalIgnoreCase)
            || !EventSpectatorRealmRules.IsEventAllowed(realmKey, room.Key.Kind, room.Key.Level))
        {
            return new EventViewerJoinResult(false, null, "room_not_found");
        }

        EventViewerSubscription? sub;
        string? err;
        lock (this._joinGate)
        {
            var totalViewers = this._rooms.Values.Sum(r => r.ViewerCount);
            if (totalViewers >= this.MaxEventSpectators)
            {
                Interlocked.Increment(ref this._capRejections);
                return new EventViewerJoinResult(false, null, "cap_reached");
            }

            sub = room.TrySubscribe(this.MaxSpectatorsPerRoom, out err);
            if (sub is null)
            {
                if (err == "cap_reached")
                {
                    Interlocked.Increment(ref this._capRejections);
                }

                return new EventViewerJoinResult(false, null, err ?? "room_not_found");
            }
        }

        return new EventViewerJoinResult(true, sub, null);
    }

    /// <summary>Ends a running event room cleanly only if it is the exact same room instance.</summary>
    public bool CloseRoom(SharedEventRoom room, string reason = "room_ended")
    {
        if (!this._rooms.TryRemove(new KeyValuePair<string, SharedEventRoom>(room.Key.RoomId, room)))
        {
            return false;
        }

        room.CloseAllViewers(reason, closeRoom: true);
        return true;
    }

    /// <summary>Ends a running event room cleanly and closes all its viewers.</summary>
    public bool CloseRoom(string roomId, string reason = "room_ended")
    {
        if (!this._rooms.TryRemove(roomId, out var room))
        {
            return false;
        }

        room.CloseAllViewers(reason, closeRoom: true);
        return true;
    }

    /// <summary>Disconnects all viewers in one room (keeping the room open).</summary>
    public bool DisconnectRoomViewers(string roomId, string reason = "disconnected")
    {
        if (!this._rooms.TryGetValue(roomId, out var room))
        {
            return false;
        }

        room.CloseAllViewers(reason, closeRoom: false);
        return true;
    }

    /// <summary>Disconnects all event viewers across every room immediately.</summary>
    public void DisconnectAllViewers(string reason = "disconnected")
    {
        foreach (var room in this._rooms.Values)
        {
            room.CloseAllViewers(reason, closeRoom: false);
        }
    }

    /// <summary>Turns Event Live ON or OFF; turning it OFF immediately closes every viewer with <c>disabled</c>.</summary>
    public void SetEnabled(bool enabled)
    {
        this._enabled = enabled;
        if (!enabled)
        {
            this.DisconnectAllViewers("disabled");
        }
    }

    /// <summary>Returns the aggregated telemetry snapshot for AdminPanel <c>/live-view</c>.</summary>
    public EventLiveTelemetrySnapshot GetTelemetry()
    {
        var rooms = this._rooms.Values.Select(r => r.GetMetrics()).ToList();
        return new EventLiveTelemetrySnapshot(
            this._enabled,
            rooms.Sum(r => r.ViewerCount),
            Math.Round(rooms.Sum(r => r.OutboundKbps), 2),
            Math.Round(rooms.Sum(r => r.SessionMb), 3),
            this._rooms.Values.Sum(r => r.SlowDisconnects),
            Interlocked.Read(ref this._capRejections),
            rooms);
    }
}
