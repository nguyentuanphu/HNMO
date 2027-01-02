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
    private readonly CancellationTokenSource _stop = new();
    private readonly AsyncLocal<ushort?> _capturingObjectId = new();
    private Task _flushLoop = Task.CompletedTask;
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

    /// <summary>Registers the room in the hub, subscribes to map object events, and starts the delayed-frame flush loop.</summary>
    public void Start()
    {
        this._hub.OpenRoom(this._room);
        this._map.ObjectAdded += this.OnObjectAddedAsync;
        this._map.ObjectRemoved += this.OnObjectRemovedAsync;
        if (this._room.DelaySeconds > 0)
        {
            this._flushLoop = Task.Run(() => this.FlushLoopAsync(this._stop.Token));
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await this.SeedExistingObjectsAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.Logger.LogDebug(ex, "SharedEventRoomObserver: failed to seed existing objects for {RoomId}.", this._room.Key.RoomId);
            }
        });
    }

    /// <summary>Captures spawn packets for every publicly visible object already on the map so late joiners get a full first picture.</summary>
    public async ValueTask SeedExistingObjectsAsync()
    {
        foreach (var item in this._map.GetAttackablesInRange(new HNMO.Pathfinding.Point(128, 128), 255))
        {
            await this.LocateableAddedAsync(item).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask LocateableAddedAsync(ILocateable item)
    {
        if (!IsPubliclyVisible(item))
        {
            return;
        }

        if (item is IObservable observable)
        {
            await observable.AddObserverAsync(this).ConfigureAwait(false);
        }

        if (item is ISupportIdUpdate { Id: > 0 } withId)
        {
            // Capture the real server spawn packet for this object into the room snapshot as well as the live stream.
            var previous = this._capturingObjectId.Value;
            this._capturingObjectId.Value = withId.Id;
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
                this._capturingObjectId.Value = previous;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask LocateableRemovedAsync(ILocateable item)
    {
        if (!IsPubliclyVisible(item))
        {
            return;
        }

        if (item is ISupportIdUpdate { Id: > 0 } withId)
        {
            this._room.RemoveSnapshotObject(withId.Id);
            if (this._eyes.ViewPlugIns.GetPlugIn<IObjectsOutOfScopePlugIn>() is { } outView)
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

        await this._stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await this._flushLoop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        this._map.ObjectAdded -= this.OnObjectAddedAsync;
        this._map.ObjectRemoved -= this.OnObjectRemovedAsync;
        this._hub.CloseRoom(this._room.Key.RoomId, "room_ended");
        await this._eyes.DisposeAsync().ConfigureAwait(false);
        this._stop.Dispose();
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
        if (packet.Length < 3)
        {
            return;
        }

        if (this._capturingObjectId.Value is { } objectId)
        {
            this._room.RecordSnapshotFrame(objectId, packet);
        }

        this._room.PublishPacket(packet);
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

    /// <summary>Registers the global <see cref="MiniGameContext"/> lifecycle listeners once per process.</summary>
    public static void EnsureRegistered()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        MiniGameContext.ContextStarted += OnMiniGameStarted;
        MiniGameContext.ContextEnded += OnMiniGameEnded;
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
        var key = new EventRoomKey(realmKey, kind, miniGame.Definition.GameLevel, InstanceIndex: 0, ServerId: gsCtx.Id);
        var room = new SharedEventRoom(key, miniGame.Map.Definition.Number, mapNameEn, mapNameVi, endsUtc);
        var observer = new SharedEventRoomObserver(gsCtx, miniGame.Map, room);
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
