// <copyright file="SharedEventRoomObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipelines;
using System.Net;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Attaches one virtual read-only <see cref="IWorldObserver"/> to a running <see cref="MiniGameContext"/> event map,
/// forwarding validated <see cref="SpectatorRoomScope.EventPublic"/> packets into a <see cref="SharedEventRoom"/>.
/// Invisible game masters are strictly excluded from both snapshot and live updates, bots carry zero markers,
/// and a background timer flushes delayed PvP frames even when no new packets arrive.
/// </summary>
public sealed class SharedEventRoomObserver : IWorldObserver, IAsyncDisposable
{
    private static readonly byte[] WebClientVersion = "20404"u8.ToArray();
    private static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(500);

    private readonly SharedEventRoom _room;
    private readonly EventSpectatorFanoutHub _hub;
    private readonly GameMap _map;
    private readonly RemotePlayer _eyes;
    private readonly ConcurrentDictionary<IObservable, byte> _observed = new();
    private readonly AsyncLocal<ushort?> _capturingObjectId = new();
    private readonly AsyncLocal<bool> _capturingImmediate = new();
    private readonly AsyncLocal<bool> _capturingSnapshotOnly = new();
    private readonly object _attachGate = new();
    private CancellationTokenSource? _flushStop;
    private Task _flushLoop = Task.CompletedTask;
    private volatile bool _attached;
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="SharedEventRoomObserver"/> class.</summary>
    public SharedEventRoomObserver(
        IGameServerContext gameContext,
        GameMap map,
        SharedEventRoom room,
        EventSpectatorFanoutHub? hub = null)
    {
        this._map = map;
        this._room = room;
        this._hub = hub ?? EventSpectatorFanoutHub.Default;
        this.Logger = gameContext.LoggerFactory.CreateLogger<SharedEventRoomObserver>();
        this._eyes = new RemotePlayer(gameContext, new CaptureConnection(this.OnRawPacket), ClientVersionResolver.Resolve(WebClientVersion));
    }

    /// <inheritdoc />
    public ILogger Logger { get; }

    /// <inheritdoc />
    public ICustomPlugInContainer<IViewPlugIn> ViewPlugIns => this._eyes.ViewPlugIns;

    /// <summary>Gets a value indicating whether the observer is currently attached to the map and objects.</summary>
    public bool IsAttached => this._attached;

    /// <summary>Gets the number of objects currently observed (for tests/diagnostics).</summary>
    public int ObservedObjectCount => this._observed.Count;

    /// <summary>Returns <see langword="true"/> when <paramref name="obj"/> may be shown in a public live event room.</summary>
    public static bool IsPubliclyVisible(ILocateable obj)
        => obj is not Player player || !IsInvisibleGameMaster(player);

    /// <summary>Returns whether <paramref name="player"/> is an invisible GameMaster.</summary>
    public static bool IsInvisibleGameMaster(Player player)
        => player.SelectedCharacter?.CharacterStatus == CharacterStatus.GameMaster
            && player.IsInvisible;

    /// <summary>Converts a <see cref="MiniGameType"/> to its <see cref="SpectatableEventKind"/> if supported.</summary>
    public static SpectatableEventKind? ToEventKind(MiniGameType type) => type switch
    {
        MiniGameType.BloodCastle => SpectatableEventKind.BloodCastle,
        MiniGameType.DevilSquare => SpectatableEventKind.DevilSquare,
        MiniGameType.ChaosCastle => SpectatableEventKind.ChaosCastle,
        MiniGameType.IllusionTemple => SpectatableEventKind.IllusionTemple,
        _ => null,
    };

    /// <summary>Registers the room in the hub. Does not attach to the map until the first viewer joins.</summary>
    public void Start() => this._hub.OpenRoom(this._room);

    /// <summary>Attaches to the map, seeds existing visible objects with immediate snapshot frames, and starts the delayed flush loop if needed.</summary>
    public void Attach()
    {
        CancellationTokenSource? cts = null;
        lock (this._attachGate)
        {
            if (this._attached || Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            this._attached = true;
            this._map.ObjectAdded += this.OnObjectAddedAsync;
            this._map.ObjectRemoved += this.OnObjectRemovedAsync;
            if (this._room.DelaySeconds > 0)
            {
                cts = new CancellationTokenSource();
                this._flushStop = cts;
                this._flushLoop = Task.Run(() => this.FlushLoopAsync(cts.Token));
            }
        }

        // In non-delayed rooms, seed snapshot-only immediately so we don't double-send to the first viewer.
        // In delayed rooms (30s anti-ghosting), seed through the delay queue AND publish through the same queue
        // so the first viewer gets the whole scene at 30s (nothing before 30s), while later viewers get it on join.
        try
        {
            var isImmediate = this._room.DelaySeconds == 0;
            this.SeedExistingObjectsAsync(immediateSnapshot: isImmediate, subscribeObservers: true, snapshotOnly: isImmediate).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            this.Logger.LogDebug(ex, "SharedEventRoomObserver: failed to seed existing objects for {RoomId}.", this._room.Key.RoomId);
        }
    }

    /// <summary>Detaches from the map, stops the flush loop, and removes this observer from every tracked object.</summary>
    public void Detach()
    {
        CancellationTokenSource? cts;
        Task flushTask;
        lock (this._attachGate)
        {
            if (!this._attached)
            {
                return;
            }

            this._attached = false;
            this._map.ObjectAdded -= this.OnObjectAddedAsync;
            this._map.ObjectRemoved -= this.OnObjectRemovedAsync;
            cts = this._flushStop;
            this._flushStop = null;
            flushTask = this._flushLoop;
            this._flushLoop = Task.CompletedTask;
        }

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
                flushTask.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                cts.Dispose();
            }
        }

        this.DetachAllObservedObjectsAsync().AsTask().GetAwaiter().GetResult();
        this._room.ClearBuffers();
    }

    /// <summary>Refreshes snapshot packets for all publicly visible objects currently on the map (used for late joiners in non-delayed rooms).</summary>
    public void RefreshSnapshotFromMap()
    {
        if (!this._attached || this._room.DelaySeconds > 0)
        {
            return;
        }

        try
        {
            this.SeedExistingObjectsAsync(immediateSnapshot: true, subscribeObservers: false, snapshotOnly: true).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            this.Logger.LogDebug(ex, "SharedEventRoomObserver: failed to refresh snapshot for {RoomId}.", this._room.Key.RoomId);
        }
    }

    /// <summary>Captures spawn packets for every publicly visible object already on the map so joiners get a full fresh picture.</summary>
    public async ValueTask SeedExistingObjectsAsync(bool immediateSnapshot = false, bool subscribeObservers = true, bool snapshotOnly = false)
    {
        foreach (var item in this._map.GetAttackablesInRange(new HNMO.Pathfinding.Point(128, 128), 255))
        {
            await this.CaptureAndMaybeObserveAsync(item, immediateSnapshot, subscribeObservers, snapshotOnly).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask LocateableAddedAsync(ILocateable item)
        => this.CaptureAndMaybeObserveAsync(item, immediateSnapshot: false, subscribeObservers: true, snapshotOnly: false);

    /// <inheritdoc />
    public async ValueTask LocateableRemovedAsync(ILocateable item)
    {
        // Always detach from observed objects even if the player became an invisible GM before leaving.
        if (item is IObservable observable && this._observed.TryRemove(observable, out _))
        {
            try
            {
                await observable.RemoveObserverAsync(this).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.Logger.LogDebug(ex, "SharedEventRoomObserver: failed to detach observer on leave for {RoomId}.", this._room.Key.RoomId);
            }
        }

        if (!IsPubliclyVisible(item))
        {
            return;
        }

        if (item is ISupportIdUpdate { Id: > 0 } withId)
        {
            this._room.RemoveSnapshotObject(withId.Id);
            if (this._attached && this._eyes.ViewPlugIns.GetPlugIn<IObjectsOutOfScopePlugIn>() is { } outView)
            {
                await outView.ObjectsOutOfScopeAsync([item]).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask LocateablesOutOfScopeAsync(IEnumerable<ILocateable> oldObjects)
    {
        foreach (var item in oldObjects)
        {
            await this.LocateableRemovedAsync(item).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask NewLocateablesInScopeAsync(IEnumerable<ILocateable> newObjects)
    {
        foreach (var item in newObjects)
        {
            await this.LocateableAddedAsync(item).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this.Detach();
        this._hub.CloseRoom(this._room, "room_ended");
        await this._eyes.DisposeAsync().ConfigureAwait(false);
    }

    private async ValueTask CaptureAndMaybeObserveAsync(ILocateable item, bool immediateSnapshot, bool subscribeObservers, bool snapshotOnly)
    {
        if (!this._attached || !IsPubliclyVisible(item))
        {
            return;
        }

        if (subscribeObservers && item is IObservable observable && this._observed.TryAdd(observable, 0))
        {
            await observable.AddObserverAsync(this).ConfigureAwait(false);
        }

        if (item is ISupportIdUpdate { Id: > 0 } withId)
        {
            var previousId = this._capturingObjectId.Value;
            var previousImmediate = this._capturingImmediate.Value;
            var previousSnapshotOnly = this._capturingSnapshotOnly.Value;
            this._capturingObjectId.Value = withId.Id;
            this._capturingImmediate.Value = immediateSnapshot;
            this._capturingSnapshotOnly.Value = snapshotOnly;
            try
            {
                var view = this._eyes.ViewPlugIns.GetPlugIn<INewPlayersInScopePlugIn>();
                if (view is not null && item is Player player)
                {
                    await view.NewPlayersInScopeAsync([player]).ConfigureAwait(false);
                }
                else if (item is NonPlayerCharacter npc && this._eyes.ViewPlugIns.GetPlugIn<INewNpcsInScopePlugIn>() is { } npcView)
                {
                    await npcView.NewNpcsInScopeAsync([npc]).ConfigureAwait(false);
                }
            }
            finally
            {
                this._capturingObjectId.Value = previousId;
                this._capturingImmediate.Value = previousImmediate;
                this._capturingSnapshotOnly.Value = previousSnapshotOnly;
            }
        }
    }

    private async ValueTask DetachAllObservedObjectsAsync()
    {
        var keys = this._observed.Keys.ToList();
        foreach (var observable in keys)
        {
            if (!this._observed.TryRemove(observable, out _))
            {
                continue;
            }

            try
            {
                await observable.RemoveObserverAsync(this).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.Logger.LogDebug(ex, "SharedEventRoomObserver: failed to detach observer during teardown for {RoomId}.", this._room.Key.RoomId);
            }
        }
    }

    private ValueTask OnObjectAddedAsync((GameMap Map, ILocateable Object) args)
        => this.LocateableAddedAsync(args.Object);

    private ValueTask OnObjectRemovedAsync((GameMap Map, ILocateable Object) args)
        => this.LocateableRemovedAsync(args.Object);

    private async Task FlushLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(FlushInterval);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            this._room.FlushDelayedFrames();
        }
    }

    private void OnRawPacket(byte[] packet)
    {
        if (!this._attached || packet.Length < 3)
        {
            return;
        }

        if (this._capturingObjectId.Value is { } objectId)
        {
            this._room.RecordSnapshotFrame(objectId, packet, immediate: this._capturingImmediate.Value);
        }

        if (!this._capturingSnapshotOnly.Value)
        {
            this._room.PublishPacket(packet);
        }
    }

    /// <summary>Minimal in-memory connection capturing plaintext server packets for fan-out.</summary>
    private sealed class CaptureConnection(Action<byte[]> onPacket) : IConnection
    {
        private readonly Pipe _output = new();

        public Guid Id { get; } = Guid.NewGuid();

        public EndPoint EndPoint { get; } = new IPEndPoint(IPAddress.Loopback, 0);

        public EndPoint? LocalEndPoint { get; } = new IPEndPoint(IPAddress.Loopback, 0);

        public bool Connected => true;

        public PipeWriter Output => this._output.Writer;

        public Nito.AsyncEx.AsyncLock OutputLock { get; } = new();

        public event AsyncEventHandler<ReadOnlySequence<byte>>? PacketReceived { add { } remove { } }

        public event AsyncEventHandler? Disconnected { add { } remove { } }

        public void AddCaptureSink(IPacketCaptureSink sink)
        {
        }

        public void RemoveCaptureSink(IPacketCaptureSink sink)
        {
        }

        public Task BeginReceiveAsync() => Task.CompletedTask;

        public ValueTask DisconnectAsync() => ValueTask.CompletedTask;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public ValueTask SendAsync(Func<IBufferWriter<byte>, int> packetBuilder)
        {
            var writer = new ArrayBufferWriter<byte>(64);
            var len = packetBuilder(writer);
            if (len > 0)
            {
                onPacket(writer.WrittenSpan[..len].ToArray());
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask SendAsync(ReadOnlyMemory<byte> data)
        {
            if (!data.IsEmpty)
            {
                onPacket(data.ToArray());
            }

            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// Automatically creates and disposes a <see cref="SharedEventRoomObserver"/> whenever a real <see cref="MiniGameContext"/>
/// starts or ends on a <see cref="GameServer"/>.
/// </summary>
public static class SharedEventRoomLifecycle
{
    private static readonly ConcurrentDictionary<MiniGameContext, SharedEventRoomObserver> Observers = new();
    private static int _registered;
    private static int _nextInstanceIndex;

    /// <summary>Registers the global <see cref="MiniGameContext"/> lifecycle listeners once per process and syncs persisted hub settings for <paramref name="gsCtx"/>.</summary>
    public static void EnsureRegistered(IGameServerContext gsCtx)
    {
        SyncFromPlugin(gsCtx);
        gsCtx.PlugInManager.PlugInConfigurationChanged += (_, e) =>
        {
            if (e.PlugInType == typeof(HNMO.GameLogic.PlugIns.LiveEventStream.LiveEventStreamPlugIn))
            {
                SyncFromPlugin(gsCtx);
            }
        };

        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        MiniGameContext.ContextStarted += OnMiniGameStarted;
        MiniGameContext.ContextEnded += OnMiniGameEnded;
    }

    private static void SyncFromPlugin(IGameServerContext gsCtx)
    {
        var cfg = gsCtx.FeaturePlugIns.GetPlugIn<HNMO.GameLogic.PlugIns.LiveEventStream.LiveEventStreamPlugIn>()?.Configuration;
        if (cfg is null)
        {
            return;
        }

        EventSpectatorFanoutHub.Default.MaxEventSpectators = Math.Max(1, cfg.MaxViewers);
        EventSpectatorFanoutHub.Default.SetEnabled(cfg.Enabled);
    }

    private static string ResolveRealmKey(IGameServerContext gsCtx)
    {
        var env = Environment.GetEnvironmentVariable("HNMO_SEASON");
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env.Trim().ToLowerInvariant();
        }

        return HnmoSeasonInstance.IsClassic ? "classic" : "s6";
    }

    private static void OnMiniGameStarted(MiniGameContext miniGame)
    {
        if (miniGame.GameContext is not IGameServerContext gsCtx)
        {
            return;
        }

        if (SharedEventRoomObserver.ToEventKind(miniGame.Definition.Type) is not { } kind)
        {
            return;
        }

        var realmKey = ResolveRealmKey(gsCtx);
        if (!EventSpectatorRealmRules.IsEventAllowed(realmKey, kind, miniGame.Definition.GameLevel))
        {
            return;
        }

        var mapNameEn = miniGame.Map.Definition.Name.GetTranslation(CultureInfo.InvariantCulture) ?? miniGame.Definition.Type.ToString();
        var mapNameVi = miniGame.Map.Definition.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) ?? mapNameEn;
        var endsUtc = DateTimeOffset.UtcNow + miniGame.Definition.EnterDuration + miniGame.Definition.GameDuration;
        var instanceIndex = Interlocked.Increment(ref _nextInstanceIndex);
        var key = new EventRoomKey(realmKey, kind, miniGame.Definition.GameLevel, InstanceIndex: instanceIndex, ServerId: gsCtx.Id);

        SharedEventRoomObserver? observer = null;
        var room = new SharedEventRoom(
            key,
            miniGame.Map.Definition.Number,
            mapNameEn,
            mapNameVi,
            endsUtc,
            onObserverAttachedChanged: attached =>
            {
                if (observer is null)
                {
                    return;
                }

                if (attached)
                {
                    observer.Attach();
                }
                else
                {
                    observer.Detach();
                }
            },
            beforeLateJoinSnapshot: () => observer?.RefreshSnapshotFromMap());
        observer = new SharedEventRoomObserver(gsCtx, miniGame.Map, room);
        if (Observers.TryAdd(miniGame, observer))
        {
            observer.Start();
        }
    }

    private static void OnMiniGameEnded(MiniGameContext miniGame)
    {
        if (Observers.TryRemove(miniGame, out var observer))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await observer.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    observer.Logger.LogDebug(ex, "SharedEventRoomObserver: dispose failed for {RoomId}.", miniGame.Key);
                }
            });
        }
    }
}
