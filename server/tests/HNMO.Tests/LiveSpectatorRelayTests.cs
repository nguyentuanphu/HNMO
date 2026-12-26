// <copyright file="LiveSpectatorRelayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Tests of <see cref="LiveSpectatorRelay"/> with the real packets of the server.
/// </summary>
[TestFixture]
public sealed class LiveSpectatorRelayTests
{
    private static readonly PlugInManager Views = CreateViews();

    private GameServerContext _context = null!;
    private RemotePlayer _player = null!;
    private MemoryStream _playerOutput = null!;
    private GameMap _map = null!;
    private Player? _found;
    private bool _isAllowed;
    private bool _hasVip;
    private SpectatorSessionManager _sessions = null!;

    /// <summary>Puts a player on a map.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._isAllowed = true;
        this._hasVip = true;
        this._sessions = new SpectatorSessionManager();
        var configuration = PlayerTestHelper.CreateGameConfiguration();
        configuration.InfoRange = 12;
        var mapInitializer = new MapInitializer(configuration, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var context = new GameServerContext(
            new GameServerDefinition { GameConfiguration = configuration, ServerConfiguration = new GameServerConfiguration { MaximumPlayers = 10 } },
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            Mock.Of<IFriendServer>(),
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            NullLoggerFactory.Instance,
            Views,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = context.PlugInManager;
        mapInitializer.PathFinderPool = context.PathFinderPool;
        this._context = context;
        (this._player, this._playerOutput) = CastleSiegeRemoteViewTestHelper.CreatePlayer(this._context, ClientVersionResolver.Resolve("20404"u8.ToArray()));
        await PlayerTestHelper.EnterWorldAsync(this._player, PlayerTestHelper.CreateCharacter(this._context)).ConfigureAwait(false);
        this._player.SelectedCharacter!.Name = "Hero";
        if (this._player.CurrentMap is { } entered)
        {
            await entered.RemoveAsync(this._player).ConfigureAwait(false);
        }

        this._map = this.CreateMap(0);
        await this.MoveToMapAsync(this._map, new Point(100, 100)).ConfigureAwait(false);
        this._found = this._player;
    }

    /// <summary>Releases the game.</summary>
    [TearDown]
    public Task TearDownAsync() => this._context.DisposeAsync().AsTask();

    /// <summary>The viewer first gets the map, then the character itself as another player would see it.</summary>
    [Test]
    public async Task ShowsTheMapAndTheCharacterAsync()
    {
        await using var relay = this.Open();
        var reader = new Reader(relay);
        using var hello = JsonDocument.Parse(await reader.NextMessageAsync("hello").ConfigureAwait(false));
        using var map = JsonDocument.Parse(await reader.NextMessageAsync("map").ConfigureAwait(false));
        var shown = await reader.NextPacketAsync(0x12).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(hello.RootElement.GetProperty("character").GetString(), Is.EqualTo("Hero"));
            Assert.That(map.RootElement.GetProperty("x").GetInt32(), Is.EqualTo(100));
            Assert.That(map.RootElement.GetProperty("objectId").GetInt32(), Is.EqualTo(this._player.Id));
            Assert.That(System.Text.Encoding.UTF8.GetString(shown), Does.Contain("Hero"));
            Assert.That(shown[0], Is.AnyOf((byte)0xC1, (byte)0xC2));
        });
    }

    /// <summary>The viewer sees something which appears next to the character, and follows it to another place.</summary>
    [Test]
    public async Task FollowsTheCharacterAsync()
    {
        await using var relay = this.Open();
        var reader = new Reader(relay);
        await reader.NextPacketAsync(0x12).ConfigureAwait(false);

        var npc = this.CreateNpc(new Point(160, 160));
        await this._map.AddAsync(npc).ConfigureAwait(false);
        await this._map.MoveAsync(this._player, new Point(158, 158), new Nito.AsyncEx.AsyncLock(), MoveType.Instant).ConfigureAwait(false);
        var packet = await reader.NextPacketAsync(0x13).ConfigureAwait(false);
        Assert.That(packet, Is.Not.Empty);
        Assert.That(relay.Position, Is.EqualTo(new Point(158, 158)));
    }

    /// <summary>After a change of the map the new one is announced before its first packet.</summary>
    [Test]
    public async Task FollowsToAnotherMapAsync()
    {
        await using var relay = this.Open();
        var reader = new Reader(relay);
        await reader.NextPacketAsync(0x12).ConfigureAwait(false);
        await this._map.RemoveAsync(this._player).ConfigureAwait(false);
        await this.MoveToMapAsync(this.CreateMap(3), new Point(20, 30)).ConfigureAwait(false);
        using var map = JsonDocument.Parse(await reader.NextMessageAsync("map").ConfigureAwait(false));
        Assert.That(map.RootElement.GetProperty("mapId").GetInt32(), Is.EqualTo(3));
        Assert.That(System.Text.Encoding.UTF8.GetString(await reader.NextPacketAsync(0x12).ConfigureAwait(false)), Does.Contain("Hero"));
    }

    /// <summary>
    /// The client of a slow device needs longer to load a map than a character may be gone: the view waits for it and goes on
    /// in the new map. When the character then leaves the game, the view ends as usual.
    /// </summary>
    [Test]
    public async Task WaitsForASlowMapChangeAsync()
    {
        await using var relay = this.Open();
        var reader = new Reader(relay);
        await reader.NextPacketAsync(0x12).ConfigureAwait(false);
        await this._map.RemoveAsync(this._player).ConfigureAwait(false);
        typeof(Player).GetProperty(nameof(Player.CurrentMap))!.GetSetMethod(true)!.Invoke(this._player, [null]);
        await Task.Delay(TimeSpan.FromSeconds(7)).ConfigureAwait(false);
        await this.MoveToMapAsync(this.CreateMap(3), new Point(20, 30)).ConfigureAwait(false);
        using var map = JsonDocument.Parse(await reader.NextMessageAsync("map").ConfigureAwait(false));
        Assert.That(map.RootElement.GetProperty("mapId").GetInt32(), Is.EqualTo(3));

        this._found = null;
        var last = (await reader.ReadToEndAsync().ConfigureAwait(false))[^1];
        Assert.That(System.Text.Encoding.UTF8.GetString(last.Data.Span), Does.Contain("\"character_left\""));
    }

    /// <summary>The character leaves the game while its client still loads the new map: the view ends as for every other character which left.</summary>
    [Test]
    public async Task EndsWhenTheCharacterLeavesDuringAMapChangeAsync()
    {
        await using var relay = this.Open();
        var reader = new Reader(relay);
        await reader.NextPacketAsync(0x12).ConfigureAwait(false);
        await this._map.RemoveAsync(this._player).ConfigureAwait(false);
        typeof(Player).GetProperty(nameof(Player.CurrentMap))!.GetSetMethod(true)!.Invoke(this._player, [null]);
        await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        this._found = null;
        var rest = await reader.ReadToEndAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(System.Text.Encoding.UTF8.GetString(rest[^1].Data.Span), Does.Contain("\"character_left\""));
            Assert.That(rest.Where(f => f.Kind == LiveSpectatorFrameKind.Message).Select(f => System.Text.Encoding.UTF8.GetString(f.Data.Span)), Has.None.Contains("\"type\":\"map\""));
        });
    }

    /// <summary>Nobody in the game notices the viewer: no packet for the player when it comes, moves or goes.</summary>
    [Test]
    public async Task IsNotNoticedInTheGameAsync()
    {
        this._playerOutput.SetLength(0);
        var relay = this.Open();
        var reader = new Reader(relay);
        await reader.NextPacketAsync(0x12).ConfigureAwait(false);
        Assert.That(this._map.GetObject(relay.Id), Is.Not.InstanceOf<IObservable>());
        await relay.DisposeAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this._playerOutput.Length, Is.Zero);
            Assert.That(relay.CurrentMap, Is.Null);
            Assert.That(relay.ObservingBuckets, Is.Empty);
        });
    }

    /// <summary>Private packets, for example the inventory, never reach the viewer.</summary>
    [Test]
    public async Task KeepsPrivatePacketsAwayAsync()
    {
        await using var relay = this.Open();
        var reader = new Reader(relay);
        await reader.NextPacketAsync(0x12).ConfigureAwait(false);
        await relay.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!.ShowMessageAsync("private text", MessageType.BlueNormal).ConfigureAwait(false);
        this._isAllowed = false;
        var all = await reader.ReadToEndAsync().ConfigureAwait(false);
        Assert.That(all.Where(f => f.Kind == LiveSpectatorFrameKind.Packet).Select(f => System.Text.Encoding.UTF8.GetString(f.Data.Span)), Has.None.Contains("private text"));
    }

    /// <summary>
    /// The packets with which the server shows a player its own things never pass, whatever way they would come: here the
    /// real ones are written to the connection of the viewer.
    /// </summary>
    /// <param name="kind">What the packets show.</param>
    [TestCase("inventory")]
    [TestCase("trade")]
    [TestCase("shop")]
    [TestCase("vault")]
    [TestCase("party")]
    [TestCase("whisper")]
    public async Task KeepsThePacketsOfThePlayerAwayAsync(string kind)
    {
        await using var relay = this.Open();
        var reader = new Reader(relay);
        await reader.NextPacketAsync(0x12).ConfigureAwait(false);
        this._playerOutput.SetLength(0);
        await this.ShowPrivateAsync(kind).ConfigureAwait(false);
        var data = this._playerOutput.ToArray();
        Assert.That(data, Is.Not.Empty, "The server has to write something.");

        var viewer = (RemotePlayer)typeof(LiveSpectatorRelay).GetField("_eyes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(relay)!;
        await viewer.Connection!.Output.WriteAsync(data).ConfigureAwait(false);
        byte[] visible = [0xC1, 0x05, 0x14, 0x01, 0x77];
        await viewer.Connection.Output.WriteAsync(visible).ConfigureAwait(false);
        this._isAllowed = false;
        var packets = (await reader.ReadToEndAsync().ConfigureAwait(false)).Where(f => f.Kind == LiveSpectatorFrameKind.Packet).Select(f => f.Data.ToArray()).ToList();
        Assert.That(packets, Is.EqualTo(new[] { visible }), "Only the packet about the surroundings passes.");
    }

    /// <summary>The view ends with a reason: switched off by the host, or the character is gone for some seconds.</summary>
    /// <param name="isSwitchedOff">Whether it's switched off.</param>
    /// <param name="reason">The expected reason.</param>
    [TestCase(true, "switched_off")]
    [TestCase(false, "character_left")]
    public async Task EndsWithAReasonAsync(bool isSwitchedOff, string reason)
    {
        await using var relay = this.Open();
        var reader = new Reader(relay);
        await reader.NextPacketAsync(0x12).ConfigureAwait(false);
        if (isSwitchedOff)
        {
            this._isAllowed = false;
        }
        else
        {
            this._found = null;
        }

        var last = (await reader.ReadToEndAsync().ConfigureAwait(false))[^1];
        using var end = JsonDocument.Parse(last.Data);
        Assert.That(end.RootElement.GetProperty("type").GetString(), Is.EqualTo("end"));
        Assert.That(end.RootElement.GetProperty("reason").GetString(), Is.EqualTo(reason));
    }

    /// <summary>The view ends some seconds after the VIP of the account ended.</summary>
    [Test]
    public async Task EndsWithTheVipAsync()
    {
        await using var relay = this.Open();
        this._hasVip = false;
        var last = (await new Reader(relay).ReadToEndAsync().ConfigureAwait(false))[^1];
        Assert.That(System.Text.Encoding.UTF8.GetString(last.Data.Span), Does.Contain("\"vip_ended\""));
    }

    /// <summary>
    /// The map may tell about an object when the viewer just left. The object must not keep the viewer, otherwise each
    /// closed view would stay in the memory and get packets for ever.
    /// </summary>
    [Test]
    public async Task IsNotKeptByAnObjectWhichAppearsTooLateAsync()
    {
        var relay = this.Open();
        await new Reader(relay).NextPacketAsync(0x12).ConfigureAwait(false);
        var npc = this.CreateNpc(new Point(101, 101));
        await this._map.AddAsync(npc).ConfigureAwait(false);
        Assert.That(npc.Observers, Does.Contain(relay));
        this._isAllowed = false;
        await new Reader(relay).ReadToEndAsync().ConfigureAwait(false);
        SpinWait.SpinUntil(() => !npc.Observers.Contains(relay), TimeSpan.FromSeconds(10));
        Assert.That(npc.Observers, Does.Not.Contain(relay));

        await relay.LocateableAddedAsync(npc).ConfigureAwait(false);
        Assert.That(npc.Observers, Does.Not.Contain(relay));
        await relay.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// The viewer sees the damage which the followed character makes and takes. Another player next to it gets no packet more
    /// than before, and a closed view gets nothing any more.
    /// </summary>
    [Test]
    public async Task ShowsTheHitsOfTheCharacterOnlyToItsViewerAsync()
    {
        var (other, otherOutput) = CastleSiegeRemoteViewTestHelper.CreatePlayer(this._context, ClientVersionResolver.Resolve("20404"u8.ToArray()));
        await PlayerTestHelper.EnterWorldAsync(other, PlayerTestHelper.CreateCharacter(this._context)).ConfigureAwait(false);
        await other.CurrentMap!.RemoveAsync(other).ConfigureAwait(false);
        typeof(Player).GetProperty(nameof(Player.CurrentMap))!.GetSetMethod(true)!.Invoke(other, [this._map]);
        other.Position = new Point(101, 100);
        await this._map.AddAsync(other).ConfigureAwait(false);

        var relay = this.Open();
        var reader = new Reader(relay);
        await reader.NextPacketAsync(0x12).ConfigureAwait(false);
        SpinWait.SpinUntil(() => !this._player.HitWatchers.IsEmpty, TimeSpan.FromSeconds(10));
        Assert.That(this._player.HitWatchers.Keys, Is.EqualTo(new[] { relay }));

        otherOutput.SetLength(0);
        this._playerOutput.SetLength(0);
        await this._player.ShowHitAsync(this._player, new HitInfo(77, 0, DamageAttributes.Undefined)).ConfigureAwait(false);
        var hit = await reader.NextPacketAsync(0x11).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(hit, Is.Not.Empty);
            Assert.That(this._playerOutput.Length, Is.GreaterThan(0));
            Assert.That(otherOutput.Length, Is.Zero, "Others learn nothing about the damage.");
            Assert.That(other.HitWatchers, Is.Empty);
        });

        // A hit of somebody else doesn't concern the viewer.
        await other.ShowHitAsync(other, new HitInfo(1, 0, DamageAttributes.Undefined)).ConfigureAwait(false);
        this._isAllowed = false;
        var rest = await reader.ReadToEndAsync().ConfigureAwait(false);
        Assert.That(rest.Where(f => f.Kind == LiveSpectatorFrameKind.Packet).Select(f => f.Data.Span[2]), Has.None.EqualTo((byte)0x11));
        await relay.DisposeAsync().ConfigureAwait(false);
        Assert.That(this._player.HitWatchers, Is.Empty);
    }

    /// <summary>A real hit on a monster reaches the viewer of the attacker.</summary>
    [Test]
    public async Task ShowsTheDamageOnAMonsterAsync()
    {
        await using var relay = this.Open();
        var reader = new Reader(relay);
        await reader.NextPacketAsync(0x12).ConfigureAwait(false);
        SpinWait.SpinUntil(() => !this._player.HitWatchers.IsEmpty, TimeSpan.FromSeconds(10));
        var definition = new HNMO.Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 3, ObjectKind = NpcObjectKind.Monster, Designation = "Spider" };
        definition.Attributes.Add(new HNMO.Persistence.BasicModel.MonsterAttribute { AttributeDefinition = HNMO.GameLogic.Attributes.Stats.Level, Value = 1 });
        definition.Attributes.Add(new HNMO.Persistence.BasicModel.MonsterAttribute { AttributeDefinition = HNMO.GameLogic.Attributes.Stats.MaximumHealth, Value = 1000 });
        var area = new HNMO.Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = definition, X1 = 101, X2 = 101, Y1 = 101, Y2 = 101, Quantity = 1 };
        await using var monster = new Monster(area, definition, this._map, NullDropGenerator.Instance, Mock.Of<INpcIntelligence>(), this._context.PlugInManager, this._context.PathFinderPool);
        monster.Initialize();
        await (ValueTask)typeof(AttackableNpcBase).GetMethod("HitAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(monster, [new HitInfo(10, 0, DamageAttributes.Undefined), this._player, null, null])!;
        Assert.That(await reader.NextPacketAsync(0x11).ConfigureAwait(false), Is.Not.Empty);
    }

    /// <summary>A closed view gives its place free for the next one.</summary>
    [Test]
    public async Task FreesItsPlaceAsync()
    {
        for (var i = 0; i < 4; i++)
        {
            await using var relay = this.Open();
        }
    }

    private static PlugInManager CreateViews()
    {
        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        manager.DiscoverAndRegisterPlugInsOf<HNMO.GameLogic.Views.IViewPlugIn>();
        return manager;
    }

    private async ValueTask ShowPrivateAsync(string kind)
    {
        var views = this._player.ViewPlugIns;
        switch (kind)
        {
            case "inventory":
                await views.GetPlugIn<HNMO.GameLogic.Views.Inventory.IUpdateInventoryListPlugIn>()!.UpdateInventoryListAsync().ConfigureAwait(false);
                break;
            case "trade":
                await views.GetPlugIn<HNMO.GameLogic.Views.Trade.IShowTradeRequestPlugIn>()!.ShowTradeRequestAsync(this._player).ConfigureAwait(false);
                await views.GetPlugIn<HNMO.GameLogic.Views.Trade.ISetTradeMoneyPlugIn>()!.SetTradeMoneyAsync(123).ConfigureAwait(false);
                await views.GetPlugIn<HNMO.GameLogic.Views.Trade.IShowTradeRequestAnswerPlugIn>()!.ShowTradeRequestAnswerAsync(true).ConfigureAwait(false);
                break;
            case "shop":
                await views.GetPlugIn<HNMO.GameLogic.Views.NPC.IShowMerchantStoreItemListPlugIn>()!.ShowMerchantStoreItemListAsync([], HNMO.GameLogic.Views.NPC.StoreKind.Normal).ConfigureAwait(false);
                await views.GetPlugIn<HNMO.GameLogic.Views.PlayerShop.IShowShopItemListPlugIn>()!.ShowShopItemListAsync(this._player, false).ConfigureAwait(false);
                break;
            case "vault":
                await views.GetPlugIn<HNMO.GameLogic.Views.Vault.IUpdateVaultMoneyPlugIn>()!.UpdateVaultMoneyAsync(false).ConfigureAwait(false);
                await views.GetPlugIn<HNMO.GameLogic.Views.Vault.IUpdateVaultStatePlugIn>()!.UpdateStateAsync().ConfigureAwait(false);
                break;
            case "party":
                await views.GetPlugIn<HNMO.GameLogic.Views.Party.IShowPartyRequestPlugIn>()!.ShowPartyRequestAsync(this._player).ConfigureAwait(false);
                await views.GetPlugIn<HNMO.GameLogic.Views.Party.IPartyMemberRemovedPlugIn>()!.PartyMemberRemovedAsync(1).ConfigureAwait(false);
                await views.GetPlugIn<HNMO.GameLogic.Views.IChatViewPlugIn>()!.ChatMessageAsync("private text", "Friend", HNMO.GameLogic.Views.ChatMessageType.Party).ConfigureAwait(false);
                break;
            default:
                await views.GetPlugIn<HNMO.GameLogic.Views.IChatViewPlugIn>()!.ChatMessageAsync("private text", "Friend", HNMO.GameLogic.Views.ChatMessageType.Whisper).ConfigureAwait(false);
                break;
        }
    }

    private LiveSpectatorRelay Open()
    {
        var joined = this._sessions.TryJoin("s6", "alice", "Hero");
        Assert.That(joined.Session, Is.Not.Null, joined.ErrorCode);
        var relay = new LiveSpectatorRelay(this._context, joined.Session!, () => this._found, () => this._isAllowed, _ => this._hasVip);
        relay.Start();
        return relay;
    }

    private GameMap CreateMap(short number)
    {
        var definition = new Mock<GameMapDefinition>();
        definition.SetupAllProperties();
        definition.Object.Number = number;
        definition.Object.TerrainData = new byte[ushort.MaxValue + 3];
        return new GameMap(definition.Object, TimeSpan.FromMinutes(1), 8);
    }

    private async ValueTask MoveToMapAsync(GameMap map, Point position)
    {
        typeof(Player).GetProperty(nameof(Player.CurrentMap))!.GetSetMethod(true)!.Invoke(this._player, [map]);
        this._player.Position = position;
        await map.AddAsync(this._player).ConfigureAwait(false);
    }

    private NonPlayerCharacter CreateNpc(Point position)
    {
        var definition = new HNMO.DataModel.Configuration.MonsterDefinition { Number = 240, ObjectKind = NpcObjectKind.PassiveNpc, Designation = "Keeper" };
        var area = new MonsterSpawnArea { MonsterDefinition = definition, X1 = position.X, X2 = position.X, Y1 = position.Y, Y2 = position.Y, Quantity = 1 };
        var npc = new NonPlayerCharacter(area, definition, this._map);
        npc.Initialize();
        return npc;
    }

    /// <summary>Reads the frames and waits for the wanted one.</summary>
    private sealed class Reader(ILiveSpectatorStream stream)
    {
        private readonly CancellationTokenSource _timeout = new(TimeSpan.FromSeconds(30));
        private IAsyncEnumerator<LiveSpectatorFrame>? _frames;

        public async Task<byte[]> NextPacketAsync(byte code)
        {
            while (true)
            {
                var frame = await this.NextAsync().ConfigureAwait(false);
                if (frame.Kind == LiveSpectatorFrameKind.Packet && frame.Data.Span is var data && data[data[0] == 0xC2 ? 3 : 2] == code)
                {
                    return frame.Data.ToArray();
                }
            }
        }

        public async Task<string> NextMessageAsync(string type)
        {
            while (true)
            {
                var frame = await this.NextAsync().ConfigureAwait(false);
                if (frame.Kind == LiveSpectatorFrameKind.Message && System.Text.Encoding.UTF8.GetString(frame.Data.Span) is var text && text.Contains($"\"type\":\"{type}\""))
                {
                    return text;
                }
            }
        }

        public async Task<List<LiveSpectatorFrame>> ReadToEndAsync()
        {
            var result = new List<LiveSpectatorFrame>();
            while (await this.Frames().MoveNextAsync().ConfigureAwait(false))
            {
                result.Add(this.Frames().Current);
            }

            return result;
        }

        private IAsyncEnumerator<LiveSpectatorFrame> Frames() => this._frames ??= stream.ReadAllAsync(this._timeout.Token).GetAsyncEnumerator();

        private async Task<LiveSpectatorFrame> NextAsync()
        {
            Assert.That(await this.Frames().MoveNextAsync().ConfigureAwait(false), Is.True, "The view ended too early.");
            return this.Frames().Current;
        }
    }
}
