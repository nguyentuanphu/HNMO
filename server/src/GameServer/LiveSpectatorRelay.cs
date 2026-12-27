// <copyright file="LiveSpectatorRelay.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipelines;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.LiveView;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;

/// <summary>
/// Follows a character over the maps and gives what the game would send to a client standing there: the players,
/// monsters, drops and effects around it. The follower can't be seen, can't act and never gets anything private.
/// </summary>
internal sealed class LiveSpectatorRelay : ILiveSpectatorStream, IWorldObserver, ILocateable, IBucketMapObserver, ISupportIdUpdate
{
    /// <summary>The most frames which wait for a slow browser. Then the view ends, because a lost frame would leave ghosts in it.</summary>
    internal const int QueueCapacity = 4096;

    private static readonly TimeSpan FollowInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>The time in which a character which can't be found (the change to the offline mode, or a new login) may come back.</summary>
    private static readonly TimeSpan ReturnTime = TimeSpan.FromSeconds(5);

    /// <summary>How often the VIP of the account is looked at again.</summary>
    private static readonly TimeSpan VipCheckInterval = TimeSpan.FromSeconds(10);

    /// <summary>The version which the web client announces in every season.</summary>
    private static readonly byte[] WebClientVersion = "20404"u8.ToArray();

    private readonly Channel<LiveSpectatorFrame> _frames = Channel.CreateBounded<LiveSpectatorFrame>(new BoundedChannelOptions(QueueCapacity) { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private readonly AsyncLock _moveLock = new();
    private readonly SpectatorSession _session;
    private readonly Func<Player?> _findPlayer;
    private readonly Func<bool> _isAllowed;
    private readonly Func<Player, bool> _hasVip;
    private readonly RemotePlayer _eyes;
    private readonly ObserverToWorldViewAdapter _adapter;
    private volatile GameMap? _map;
    private Player? _watched;
    private ushort _followedId;
    private bool _isFollowedOffline;
    private string? _endReason;
    private Task _following = Task.CompletedTask;
    private int _isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="LiveSpectatorRelay"/> class.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="session">The session which counts for the limits.</param>
    /// <param name="findPlayer">Finds the character; it's another object after a login or after the start of the offline mode.</param>
    /// <param name="isAllowed">Tells whether the live view is still switched on.</param>
    /// <param name="hasVip">Tells whether the VIP of the account is still enough.</param>
    public LiveSpectatorRelay(IGameServerContext gameContext, SpectatorSession session, Func<Player?> findPlayer, Func<bool> isAllowed, Func<Player, bool> hasVip)
    {
        this._session = session;
        this._findPlayer = findPlayer;
        this._isAllowed = isAllowed;
        this._hasVip = hasVip;
        this.Logger = gameContext.LoggerFactory.CreateLogger<LiveSpectatorRelay>();

        // It never joins the game: it's only the receiver for which the server writes its packets.
        this._eyes = new RemotePlayer(gameContext, new FrameConnection(this.OnFrame), ClientVersionResolver.Resolve(WebClientVersion));
        this._adapter = new ObserverToWorldViewAdapter(this, gameContext.Configuration.InfoRange);
        this.InfoRange = gameContext.Configuration.InfoRange;
    }

    /// <inheritdoc />
    public ILogger Logger { get; }

    /// <inheritdoc />
    public ICustomPlugInContainer<IViewPlugIn> ViewPlugIns => this._eyes.ViewPlugIns;

    /// <inheritdoc />
    public GameMap? CurrentMap => this._map;

    /// <inheritdoc />
    public Point Position { get; set; }

    /// <inheritdoc cref="ISupportIdUpdate.Id" />
    public ushort Id { get; set; }

    /// <inheritdoc />
    public int InfoRange { get; }

    /// <inheritdoc />
    public IList<Bucket<ILocateable>> ObservingBuckets => this._adapter.ObservingBuckets;

    /// <summary>
    /// Starts to follow the character.
    /// </summary>
    public void Start()
    {
        this.SendMessage(new
        {
            type = "hello",
            realm = this._session.RealmKey,
            character = this._session.CharacterName,
            clientVersion = System.Text.Encoding.ASCII.GetString(WebClientVersion),
            range = this.InfoRange,
            expiresUtc = this._session.ExpiresUtc,
        });
        this._following = Task.Run(this.FollowAsync);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<LiveSpectatorFrame> ReadAllAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var frame in this._frames.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return frame;
        }

        yield return new LiveSpectatorFrame(LiveSpectatorFrameKind.Message, Serialize(new { type = "end", reason = this._endReason ?? "closed" }));
    }

    /// <inheritdoc />
    public async ValueTask LocateableAddedAsync(ILocateable item)
    {
        // The map may still tell about an object after this left it. Then the object would keep this as an observer for ever.
        if (this._map is not { } map || (item.CurrentMap is { } itemMap && itemMap != map))
        {
            return;
        }

        await this._adapter.LocateableAddedAsync(item).ConfigureAwait(false);
        if (this._map != map && item is IObservable observable)
        {
            await this._adapter.LocateableRemovedAsync(item).ConfigureAwait(false);
            await observable.RemoveObserverAsync(this).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask LocateableRemovedAsync(ILocateable item) => this._adapter.LocateableRemovedAsync(item);

    /// <inheritdoc />
    public ValueTask LocateablesOutOfScopeAsync(IEnumerable<ILocateable> oldObjects) => this._adapter.LocateablesOutOfScopeAsync(oldObjects);

    /// <inheritdoc />
    public ValueTask NewLocateablesInScopeAsync(IEnumerable<ILocateable> newObjects) => this._adapter.NewLocateablesInScopeAsync(newObjects);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._isDisposed, 1) != 0)
        {
            return;
        }

        await this._stop.CancelAsync().ConfigureAwait(false);
        await this._following.ConfigureAwait(false);
        this._session.Dispose();
        await this._adapter.DisposeAsync().ConfigureAwait(false);
        await this._eyes.DisposeAsync().ConfigureAwait(false);
        this._stop.Dispose();
    }

    private static byte[] Serialize(object message) => JsonSerializer.SerializeToUtf8Bytes(message);

    private async Task FollowAsync()
    {
        try
        {
            await this.FollowUntilEndAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            this.End("closed");
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "The live view of a character ended with an error.");
            this.End("error");
        }

        try
        {
            await this.LeaveMapAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "The live view could not leave the map.");
        }
    }

    private async ValueTask FollowUntilEndAsync()
    {
        using var timer = new PeriodicTimer(FollowInterval);
        var lastSeenUtc = DateTimeOffset.UtcNow;
        var lastVipCheckUtc = lastSeenUtc;
        do
        {
            var now = DateTimeOffset.UtcNow;
            if (this._endReason is not null)
            {
                return;
            }

            if (this._session.IsExpired(now))
            {
                this.End("time_over");
                return;
            }

            if (this._session.IsClosed || !this._isAllowed())
            {
                this.End("switched_off");
                return;
            }

            if (this._findPlayer() is { } player)
            {
                lastSeenUtc = now;
                if (now - lastVipCheckUtc >= VipCheckInterval)
                {
                    lastVipCheckUtc = now;
                    if (!this._hasVip(player))
                    {
                        this.End("vip_ended");
                        return;
                    }
                }

                // Between two maps it has none, until its client has loaded the new one. A slow device takes its time for that.
                if (player is { CurrentMap: { } map, Id: not 0 })
                {
                    await this.StayWithAsync(player, map).ConfigureAwait(false);
                }
            }
            else if (now - lastSeenUtc > ReturnTime)
            {
                this.End("character_left");
                return;
            }
            else
            {
                // It may come back.
            }
        }
        while (await timer.WaitForNextTickAsync(this._stop.Token).ConfigureAwait(false));
    }

    private async ValueTask StayWithAsync(Player player, GameMap map)
    {
        var position = player.Position;
        var id = player.Id;
        var isOffline = player is OfflinePlayer;
        if (this._map != map)
        {
            await this.LeaveMapAsync().ConfigureAwait(false);
            this._followedId = id;
            this._isFollowedOffline = isOffline;
            this.SendMessage(new
            {
                type = "map",
                mapId = (int)map.Definition.Number,
                mapName = LiveNames.English(map.Definition.Name),
                mapNameVi = LiveNames.Vietnamese(map.Definition.Name),
                x = position.X,
                y = position.Y,
                objectId = id,
                isOffline,
            });
            this.Position = position;
            this._map = map;
            await map.AddAsync(this).ConfigureAwait(false);
            this.WatchHitsOf(player);
            return;
        }

        if (this._followedId != id || this._isFollowedOffline != isOffline)
        {
            this._followedId = id;
            this._isFollowedOffline = isOffline;
            this.WatchHitsOf(player);
            this.SendMessage(new { type = "character", objectId = id, x = position.X, y = position.Y, isOffline });
        }

        if (this.Position != position)
        {
            await map.MoveAsync(this, position, this._moveLock, MoveType.Instant, false, false).ConfigureAwait(false);
        }
    }

    private void WatchHitsOf(Player? player)
    {
        if (this._watched != player)
        {
            this._watched?.HitWatchers.TryRemove(this, out _);
            player?.HitWatchers.TryAdd(this, 0);
            this._watched = player;
        }
    }

    private async ValueTask LeaveMapAsync()
    {
        this.WatchHitsOf(null);
        if (this._map is { } map)
        {
            this._map = null;
            await map.RemoveAsync(this).ConfigureAwait(false);
            this.Id = 0;
        }
    }

    private void OnFrame(byte[] frame)
    {
        if (SpectatorSessionManager.TryExtractPacketHeader(frame, out var code, out var subCode)
            && SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, code, subCode))
        {
            this.Write(new LiveSpectatorFrame(LiveSpectatorFrameKind.Packet, frame));
        }
    }

    private void SendMessage(object message) => this.Write(new LiveSpectatorFrame(LiveSpectatorFrameKind.Message, Serialize(message)));

    private void Write(LiveSpectatorFrame frame)
    {
        if (!this._frames.Writer.TryWrite(frame))
        {
            this.End("too_slow");
        }
    }

    private void End(string reason)
    {
        Interlocked.CompareExchange(ref this._endReason, reason, null);
        this._frames.Writer.TryComplete();
    }

    /// <summary>
    /// Takes the packets which the server writes for a client.
    /// </summary>
    private sealed class FrameConnection(Action<byte[]> onFrame) : IConnection
    {
        private readonly FrameWriter _output = new(onFrame);

        /// <inheritdoc />
        [SuppressMessage("Usage", "CS0067", Justification = "Nothing is ever received.")]
        public event AsyncEventHandler<ReadOnlySequence<byte>>? PacketReceived
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public event AsyncEventHandler? Disconnected
        {
            add { }
            remove { }
        }

        public Guid Id { get; } = Guid.NewGuid();

        public bool Connected { get; private set; } = true;

        public EndPoint? EndPoint => null;

        public EndPoint? LocalEndPoint => null;

        public PipeWriter Output => this._output;

        public AsyncLock OutputLock { get; } = new();

        public Task BeginReceiveAsync() => Task.CompletedTask;

        public ValueTask DisconnectAsync()
        {
            this.Connected = false;
            return ValueTask.CompletedTask;
        }

        public void AddCaptureSink(IPacketCaptureSink sink)
        {
            // There is no traffic to capture.
        }

        public void RemoveCaptureSink(IPacketCaptureSink sink)
        {
            // There is no traffic to capture.
        }

        public void Dispose() => this.Connected = false;
    }

    /// <summary>
    /// Cuts the written bytes into packets at once, so that their order relative to the messages stays right.
    /// </summary>
    private sealed class FrameWriter(Action<byte[]> onFrame) : PipeWriter
    {
        private byte[] _buffer = new byte[1024];
        private int _length;

        public override void Advance(int bytes) => this._length += bytes;

        public override void CancelPendingFlush()
        {
            // A flush is never pending.
        }

        public override void Complete(Exception? exception = null) => this._length = 0;

        public override Memory<byte> GetMemory(int sizeHint = 0)
        {
            var needed = this._length + Math.Max(sizeHint, 256);
            if (needed > this._buffer.Length)
            {
                Array.Resize(ref this._buffer, Math.Max(needed, this._buffer.Length * 2));
            }

            // The rest of the previous packets must not shine through in fields which a packet leaves out.
            var free = this._buffer.AsMemory(this._length);
            free.Span.Clear();
            return free;
        }

        public override Span<byte> GetSpan(int sizeHint = 0) => this.GetMemory(sizeHint).Span;

        public override ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default)
        {
            var written = this._buffer.AsSpan(0, this._length);
            while (written.Length >= 3)
            {
                var isLong = written[0] is 0xC2 or 0xC4;
                var length = isLong ? (written[1] << 8) | written[2] : written[1];
                if (written[0] is < 0xC1 or > 0xC4 || length < 3 || length > written.Length)
                {
                    break;
                }

                var frame = written[..length].ToArray();

                // Nothing is encrypted here, so it's the plain kind of the header.
                frame[0] = isLong ? (byte)0xC2 : (byte)0xC1;
                onFrame(frame);
                written = written[length..];
            }

            this._length = 0;
            return ValueTask.FromResult(new FlushResult(false, false));
        }
    }
}
