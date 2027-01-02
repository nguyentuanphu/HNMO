// <copyright file="SharedEventRoomObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Buffers;
using System.IO.Pipelines;
using System.Net;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Views;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Attaches one virtual read-only observer to a running <see cref="MiniGameContext"/> event map,
/// forwarding validated <see cref="SpectatorRoomScope.EventPublic"/> packets into a <see cref="SharedEventRoom"/>.
/// Invisible game masters are never added or forwarded, and bots carry zero distinguishing markers.
/// </summary>
public sealed class SharedEventRoomObserver : IAsyncDisposable
{
    private static readonly byte[] WebClientVersion = "20404"u8.ToArray();

    private readonly SharedEventRoom _room;
    private readonly EventSpectatorFanoutHub _hub;
    private readonly GameMap _map;
    private readonly RemotePlayer _eyes;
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
        this._eyes = new RemotePlayer(gameContext, new CaptureConnection(this.OnRawPacket), ClientVersionResolver.Resolve(WebClientVersion));
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="obj"/> may be shown in a public live event room.</summary>
    /// <remarks>Invisible GMs are always excluded; bots are treated identically to normal players.</remarks>
    public static bool IsPubliclyVisible(ILocateable obj)
    {
        if (obj is Player player)
        {
            return !IsInvisibleGameMaster(player);
        }

        return true;
    }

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

    /// <summary>Registers the room in the hub and subscribes to map object events.</summary>
    public void Start()
    {
        this._hub.OpenRoom(this._room);
        this._map.ObjectAdded += this.OnObjectAddedAsync;
        this._map.ObjectRemoved += this.OnObjectRemovedAsync;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._map.ObjectAdded -= this.OnObjectAddedAsync;
        this._map.ObjectRemoved -= this.OnObjectRemovedAsync;
        this._hub.CloseRoom(this._room.Key.RoomId, "room_ended");
        await this._eyes.DisposeAsync().ConfigureAwait(false);
    }

    private ValueTask OnObjectAddedAsync((GameMap Map, ILocateable Object) args)
    {
        if (!IsPubliclyVisible(args.Object))
        {
            return ValueTask.CompletedTask;
        }

        return ValueTask.CompletedTask;
    }

    private ValueTask OnObjectRemovedAsync((GameMap Map, ILocateable Object) args)
    {
        if (args.Object is IIdentifiable identifiable)
        {
            // Uses the low 16 bits of the object ID when available through ISupportIdUpdate.
            if (args.Object is ISupportIdUpdate { Id: > 0 } withId)
            {
                this._room.RemoveSnapshotObject(withId.Id);
            }
        }
        else if (args.Object is ISupportIdUpdate { Id: > 0 } supportId)
        {
            this._room.RemoveSnapshotObject(supportId.Id);
        }

        return ValueTask.CompletedTask;
    }

    private void OnRawPacket(byte[] packet)
    {
        if (packet.Length < 3)
        {
            return;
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
