// <copyright file="BotMapFloorTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using Moq;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;
using MonsterSpawnArea = HNMO.Persistence.BasicModel.MonsterSpawnArea;

/// <summary>
/// Tests how bots deal with maps whose parts cannot be walked between, like the floors of the
/// Lost Tower: hunting there through the right warp entry, and following a leader to his floor.
/// </summary>
[TestFixture]
public class BotMapFloorTest
{
    private const short LowerFloorMonsterNumber = 30011;
    private const short UpperFloorMonsterNumber = 30012;
    private const byte LowerFloorMonsterLevel = 10;
    private const byte UpperFloorMonsterLevel = 50;

    private static readonly DateTimeOffset Start = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A follower warps straight to the floor of its leader with a single warp, instead of landing on
    /// the map's spawn gate on another floor first and waiting out the warp cooldown for a second one.
    /// Where it stands on its own map plays no role for that.
    /// </summary>
    /// <param name="botX">The x-coordinate of the bot on its own map.</param>
    /// <param name="botY">The y-coordinate of the bot on its own map.</param>
    [TestCase(100, 100)]
    [TestCase(200, 200, Description = "The same coordinates as the landing area on the other map.")]
    public async ValueTask FollowerWarpsStraightToTheFloorOfItsLeaderAsync(byte botX, byte botY)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var (floorMap, _, _) = AddTwoFloorMap(gameContext, 6);
        floorMap.ExitGates.Single(g => g.X1 == 10).IsSpawnGate = true;
        var (bot, leader, botMap) = await CreateFollowerAsync(gameContext, floorMap).ConfigureAwait(false);
        bot.Position = new Point(botX, botY);
        var mapChangeRecorder = new MapChangeRecordingPlugIn(bot);
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(mapChangeRecorder);
        var timeProvider = new ManualTimeProvider(Start);
        var navigator = new BotNavigator(bot, timeProvider);

        Assert.That(await navigator.TryHandleCrossMapLeaderFollowAsync(botMap, leader).ConfigureAwait(false), Is.True);
        Assert.That(mapChangeRecorder.MapChangeCount, Is.Zero, "the leader has not settled yet");

        timeProvider.Advance(TimeSpan.FromSeconds(20));
        Assert.That(await navigator.TryHandleCrossMapLeaderFollowAsync(botMap, leader).ConfigureAwait(false), Is.True);

        Assert.That(mapChangeRecorder.MapChangeCount, Is.EqualTo(1));
        Assert.That(bot.SelectedCharacter!.PositionX, Is.InRange(200, 205));
        Assert.That(bot.SelectedCharacter.PositionY, Is.InRange(200, 205));
    }

    /// <summary>
    /// When no warp entry of the bot can reach the leader, it still gets to his map through the spawn gate.
    /// </summary>
    [Test]
    public async ValueTask FollowerFallsBackToTheSpawnGateAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var (floorMap, _, upperWarp) = AddTwoFloorMap(gameContext, 6);
        floorMap.ExitGates.Single(g => g.X1 == 10).IsSpawnGate = true;
        gameContext.Configuration.WarpList.Remove(upperWarp);
        var (bot, leader, botMap) = await CreateFollowerAsync(gameContext, floorMap).ConfigureAwait(false);
        var timeProvider = new ManualTimeProvider(Start);
        var navigator = new BotNavigator(bot, timeProvider);

        await navigator.TryHandleCrossMapLeaderFollowAsync(botMap, leader).ConfigureAwait(false);
        timeProvider.Advance(TimeSpan.FromSeconds(20));
        await navigator.TryHandleCrossMapLeaderFollowAsync(botMap, leader).ConfigureAwait(false);

        Assert.That(bot.SelectedCharacter!.PositionX, Is.InRange(10, 15));
        Assert.That(bot.SelectedCharacter.PositionY, Is.InRange(10, 15));
    }

    /// <summary>
    /// A follower which misses a requirement of the leader's map - like wings for Icarus - leaves the
    /// party instead of following, as a player couldn't enter the map either.
    /// </summary>
    [Test]
    public async ValueTask FollowerLeavesThePartyWhenItMissesARequirementOfTheLeadersMapAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var (floorMap, _, _) = AddTwoFloorMap(gameContext, 13);
        floorMap.MapRequirements.Add(new HNMO.Persistence.BasicModel.AttributeRequirement { Attribute = Stats.CanFly, MinimumValue = 1 });

        await AssertFollowerLeavesThePartyAsync(gameContext, floorMap).ConfigureAwait(false);
    }

    /// <summary>
    /// A follower which a rule of the game keeps out of the leader's map - like the battle zone, which is for the
    /// members of a gens only - leaves the party instead of entering around the rule.
    /// </summary>
    [Test]
    public async ValueTask FollowerLeavesThePartyWhenAGateRuleRefusesItAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var (floorMap, _, _) = AddTwoFloorMap(gameContext, 13);
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IWarpGateEnteringPlugIn>(new ClosedMapPlugIn(floorMap));

        await AssertFollowerLeavesThePartyAsync(gameContext, floorMap).ConfigureAwait(false);
    }

    /// <summary>
    /// A bot picks its hunting ground on the floor it stands on. The stronger monsters of another floor
    /// used to win the pick, the walk there failed, and the bot stood without a ground.
    /// </summary>
    [Test]
    public async ValueTask HuntingGroundIsPickedOnTheOwnFloorAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await CreateHunterAsync(gameContext).ConfigureAwait(false);
        var (floorMap, _, _) = AddTwoFloorMap(gameContext, 5);
        var map = new GameMap(floorMap, TimeSpan.FromMinutes(1), 8);
        bot.SetCurrentMapSilently(map);
        bot.Position = new Point(10, 10);

        await new BotNavigator(bot).PickGroundAndTravelAsync(map, CancellationToken.None).ConfigureAwait(false);

        Assert.That(bot.HuntingSpot, Is.Not.Null);
        Assert.That(bot.HuntingSpot!.Position.X, Is.InRange(10, 15));
        Assert.That(bot.HuntingSpot.Position.Y, Is.InRange(10, 15));
    }

    /// <summary>
    /// Picking the tile the bot already stands on keeps the hunting spot instead of treating an empty path as unreachable.
    /// </summary>
    [Test]
    public async ValueTask PickingGroundAlreadyAtBotPositionKeepsHuntingSpotAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await CreateHunterAsync(gameContext).ConfigureAwait(false);
        var terrain = new byte[ushort.MaxValue + 4];
        Array.Fill(terrain, (byte)TerrainAttributeType.Blocked, 3, terrain.Length - 3);
        terrain[3 + (15 * 256) + 15] = 0;

        var singleTileMap = new HNMO.Persistence.BasicModel.GameMapDefinition
        {
            Id = Guid.NewGuid(),
            Number = 6,
            TerrainData = terrain,
        };
        singleTileMap.MonsterSpawns.Add(CreateSpawn(singleTileMap, LowerFloorMonsterNumber, LowerFloorMonsterLevel, new Point(15, 15)));
        gameContext.Configuration.Maps.Add(singleTileMap);

        var map = new GameMap(singleTileMap, TimeSpan.FromMinutes(1), 8);
        bot.SetCurrentMapSilently(map);
        bot.Position = new Point(15, 15);

        await new BotNavigator(bot).PickGroundAndTravelAsync(map, CancellationToken.None).ConfigureAwait(false);

        Assert.That(bot.HuntingSpot, Is.Not.Null);
        Assert.That(bot.HuntingSpot!.Position, Is.EqualTo(new Point(15, 15)));
    }

    /// <summary>
    /// A bot enters a map through the entry which leads to the monsters it came for. It used to take the first
    /// entry of the list, which leads to a floor without them, or to a long walk.
    /// </summary>
    /// <param name="isConnected">Whether the map can be walked through in one piece.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask BotWarpsNextToTheMonstersItCameForAsync(bool isConnected)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await CreateHunterAsync(gameContext).ConfigureAwait(false);
        var target = isConnected ? AddCorridorMap(gameContext, 2) : AddTwoFloorMap(gameContext, 2);
        target.Map.ExitGates.First().IsSpawnGate = true;
        bot.SetCurrentMapSilently(CreateOpenMap(3));

        Assert.That(await new BotNavigator(bot, new ManualTimeProvider(Start)).TryEscapeOrWarpAsync().ConfigureAwait(false), Is.True);

        Assert.That(bot.SelectedCharacter!.PositionX, Is.InRange(200, 201));
    }

    /// <summary>
    /// A bot on the lower floor of a map warps up to a floor of the same map with clearly better monsters.
    /// </summary>
    [Test]
    public async ValueTask BotWarpsToABetterFloorOfItsOwnMapAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await CreateHunterAsync(gameContext).ConfigureAwait(false);
        var (floorMap, _, _) = AddTwoFloorMap(gameContext, 4);
        floorMap.ExitGates.First().IsSpawnGate = true;
        bot.SetCurrentMapSilently(new GameMap(floorMap, TimeSpan.FromMinutes(1), 8));
        bot.Position = new Point(12, 12);
        bot.LastAttackUtc = DateTime.UtcNow;

        Assert.That(await new BotNavigator(bot, new ManualTimeProvider(Start)).TryEscapeOrWarpAsync().ConfigureAwait(false), Is.True);

        Assert.That(bot.SelectedCharacter!.PositionX, Is.InRange(200, 201));
    }

    /// <summary>
    /// A bot which keeps dying to the monsters of one zone stays away from it for a while and settles for the
    /// next best one. It used to respawn, warp back and die again in a loop.
    /// </summary>
    [Test]
    public async ValueTask ZoneIsAvoidedAfterRepeatedDeathsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await CreateHunterAsync(gameContext).ConfigureAwait(false);
        var (floorMap, lowerWarp, upperWarp) = AddTwoFloorMap(gameContext, 10);
        var map = new GameMap(floorMap, TimeSpan.FromMinutes(1), 8);
        var killer = await AddMonsterAsync(gameContext, map, new Point(204, 204)).ConfigureAwait(false);
        var timeProvider = new ManualTimeProvider(Start);
        var navigator = new BotNavigator(bot, timeProvider);

        await DieAsync(bot, map, new Point(203, 203), killer).ConfigureAwait(false);
        await DieAsync(bot, map, new Point(202, 204), killer).ConfigureAwait(false);
        bot.SetCurrentMapSilently(CreateOpenMap(11));
        Assert.That(navigator.GetHuntingWarps(floorMap, 0).Select(w => w.Warp), Does.Contain(upperWarp), "two deaths are not enough");

        timeProvider.Advance(TimeSpan.FromMinutes(1));
        await DieAsync(bot, map, new Point(204, 202), killer).ConfigureAwait(false);
        bot.SetCurrentMapSilently(CreateOpenMap(11));
        Assert.That(navigator.GetHuntingWarps(floorMap, 0).ToList(), Is.EquivalentTo(new[] { (lowerWarp, (int)LowerFloorMonsterLevel) }));

        timeProvider.Advance(TimeSpan.FromMinutes(31));
        Assert.That(navigator.GetHuntingWarps(floorMap, 0).Select(w => w.Warp), Does.Contain(upperWarp), "the avoidance ends");
    }

    /// <summary>
    /// Deaths which are far apart don't make a zone dangerous, and neither do those by a player.
    /// </summary>
    [Test]
    public async ValueTask ZoneIsNotAvoidedAfterOtherDeathsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await CreateHunterAsync(gameContext).ConfigureAwait(false);
        var (floorMap, _, upperWarp) = AddTwoFloorMap(gameContext, 10);
        var map = new GameMap(floorMap, TimeSpan.FromMinutes(1), 8);
        var monster = await AddMonsterAsync(gameContext, map, new Point(204, 204)).ConfigureAwait(false);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await map.AddAsync(player).ConfigureAwait(false);
        var timeProvider = new ManualTimeProvider(Start);
        var navigator = new BotNavigator(bot, timeProvider);

        for (var i = 0; i < 3; i++)
        {
            await DieAsync(bot, map, new Point(203, 203), player).ConfigureAwait(false);
            await DieAsync(bot, map, new Point(203, 203), monster).ConfigureAwait(false);
            timeProvider.Advance(TimeSpan.FromMinutes(6));
            bot.SetCurrentMapSilently(CreateOpenMap(11));
            Assert.That(navigator.GetHuntingWarps(floorMap, 0).Select(w => w.Warp), Does.Contain(upperWarp));
        }
    }

    /// <summary>
    /// A bot doesn't walk back into a zone it keeps away from, neither to a monster it sees nor to a hunting ground.
    /// </summary>
    [Test]
    public async ValueTask AvoidedZoneIsNotWalkedBackIntoAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await CreateHunterAsync(gameContext).ConfigureAwait(false);
        var map = new GameMap(AddCorridorMap(gameContext, 12).Map, TimeSpan.FromMinutes(1), 8);
        var monster = await AddMonsterAsync(gameContext, map, new Point(115, 11)).ConfigureAwait(false);
        var navigator = new BotNavigator(bot, new ManualTimeProvider(Start));
        bot.SetCurrentMapSilently(map);
        bot.Position = new Point(108, 11);
        Assert.That(navigator.TryFindNearestMonsterGround(map, out _), Is.True);

        await DieRepeatedlyAsync(bot, map, new Point(150, 11), monster).ConfigureAwait(false);
        bot.Position = new Point(108, 11);

        Assert.That(navigator.TryFindNearestMonsterGround(map, out _), Is.False);
        await navigator.PickGroundAndTravelAsync(map, CancellationToken.None).ConfigureAwait(false);
        Assert.That(bot.HuntingSpot?.Position.X, Is.LessThan(30));
    }

    /// <summary>
    /// A bot which keeps away from its whole map leaves it, at worst for its home map, which costs nothing. On its
    /// home map it hunts on instead: without the zen for a warp, it would stand in town until the avoidance ends.
    /// </summary>
    /// <param name="isHomeMap">Whether the bot is on its home map.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask BotWithoutZenIsNotStrandedByTheAvoidanceAsync(bool isHomeMap)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await CreateHunterAsync(gameContext).ConfigureAwait(false);
        var (corridor, _, secondWarp) = AddCorridorMap(gameContext, 12);
        gameContext.Configuration.WarpList.Remove(secondWarp);
        corridor.ExitGates.First().IsSpawnGate = true;
        var home = isHomeMap ? corridor : AddCorridorMap(gameContext, 13).Map;
        home.ExitGates.First().IsSpawnGate = true;
        foreach (var warp in gameContext.Configuration.WarpList)
        {
            warp.Costs = 2000;
        }

        bot.SelectedCharacter!.CharacterClass = new HNMO.Persistence.BasicModel.CharacterClass { HomeMap = home };
        var map = new GameMap(corridor, TimeSpan.FromMinutes(1), 8);
        var monster = await AddMonsterAsync(gameContext, map, new Point(115, 11)).ConfigureAwait(false);
        var navigator = new BotNavigator(bot, new ManualTimeProvider(Start));

        await DieRepeatedlyAsync(bot, map, new Point(150, 11), monster).ConfigureAwait(false);
        bot.Position = new Point(11, 11);
        await navigator.PickGroundAndTravelAsync(map, CancellationToken.None).ConfigureAwait(false);

        Assert.That(bot.HuntingSpot, isHomeMap ? Is.Not.Null : Is.Null);
        bot.LastAttackUtc = DateTime.UtcNow.AddMinutes(-4);
        Assert.That(await navigator.TryEscapeOrWarpAsync().ConfigureAwait(false), Is.EqualTo(!isHomeMap));
        Assert.That(bot.SelectedCharacter.CurrentMap, isHomeMap ? Is.Not.Null : Is.SameAs(home));
    }

    /// <summary>
    /// Creates a bot which can safely fight the monsters of these tests.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The bot.</returns>
    internal static async ValueTask<OfflinePlayer> CreateHunterAsync(IGameContext gameContext)
    {
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        bot.IsAlive = true;
        bot.Attributes![Stats.Level] = 100;
        bot.Attributes[Stats.MaximumHealth] = 1000;
        bot.Attributes[Stats.CurrentHealth] = 1000;
        bot.Attributes.AddElement(new SimpleElement(200, AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
        bot.Attributes.AddElement(new SimpleElement(200, AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);
        bot.Attributes.AddElement(new SimpleElement(200, AggregateType.AddRaw), Stats.DefensePvm);
        return bot;
    }

    /// <summary>
    /// Adds a map with a lower floor around (10,10)-(15,15) and an upper floor around (200,200)-(205,205),
    /// each with its own warp entry and monsters, to the configuration.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="number">The map number.</param>
    /// <returns>The map with its two warp entries.</returns>
    internal static (GameMapDefinition Map, WarpInfo LowerWarp, WarpInfo UpperWarp) AddTwoFloorMap(IGameContext gameContext, byte number)
    {
        var walkable = new List<Point>();
        for (var x = 0; x < 6; x++)
        {
            for (var y = 0; y < 6; y++)
            {
                walkable.Add(new Point((byte)(10 + x), (byte)(10 + y)));
                walkable.Add(new Point((byte)(200 + x), (byte)(200 + y)));
            }
        }

        return AddMap(gameContext, number, walkable, new Point(13, 13), new Point(203, 203), new Point(200, 200));
    }

    /// <summary>
    /// Adds a map which is one corridor from (10,10) to (201,12), with a warp entry and monsters at each end.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="number">The map number.</param>
    /// <returns>The map with its two warp entries.</returns>
    internal static (GameMapDefinition Map, WarpInfo FirstWarp, WarpInfo SecondWarp) AddCorridorMap(IGameContext gameContext, byte number)
    {
        var walkable = new List<Point>();
        for (var x = 10; x <= 201; x++)
        {
            walkable.Add(new Point((byte)x, 10));
            walkable.Add(new Point((byte)x, 11));
            walkable.Add(new Point((byte)x, 12));
        }

        return AddMap(gameContext, number, walkable, new Point(15, 10), new Point(195, 10), new Point(200, 10));
    }

    /// <summary>
    /// Creates a map on which every coordinate can be walked, without monsters.
    /// </summary>
    /// <param name="number">The map number.</param>
    /// <returns>The map.</returns>
    internal static GameMap CreateOpenMap(byte number)
    {
        var definition = new HNMO.Persistence.BasicModel.GameMapDefinition
        {
            Id = Guid.NewGuid(),
            Number = number,
            TerrainData = new byte[ushort.MaxValue + 3],
        };

        return new GameMap(definition, TimeSpan.FromMinutes(1), 8);
    }

    private static async ValueTask<Monster> AddMonsterAsync(IGameContext gameContext, GameMap map, Point position)
    {
        var area = CreateSpawn(map.Definition, UpperFloorMonsterNumber, UpperFloorMonsterLevel, position);
        var monster = new Monster(area, area.MonsterDefinition!, map, NullDropGenerator.Instance, new Mock<INpcIntelligence>().Object, gameContext.PlugInManager, gameContext.PathFinderPool);
        monster.Initialize();
        monster.Attributes[Stats.CurrentHealth] = 1;
        await map.AddAsync(monster).ConfigureAwait(false);
        return monster;
    }

    private static async ValueTask DieRepeatedlyAsync(OfflinePlayer bot, GameMap map, Point position, IAttacker killer)
    {
        for (var i = 0; i < 3; i++)
        {
            await DieAsync(bot, map, position, killer).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Lets the bot die at the position, and stands it up again right there.
    /// </summary>
    private static async ValueTask DieAsync(OfflinePlayer bot, GameMap map, Point position, IAttacker killer)
    {
        bot.SetCurrentMapSilently(map);
        bot.SelectedCharacter!.CurrentMap = map.Definition;
        bot.Position = position;
        bot.RespawnDelay = TimeSpan.FromHours(1);
        await bot.ApplyPoisonDamageAsync(killer, 100000).ConfigureAwait(false);
        Assert.That(bot.IsAlive, Is.False);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        bot.IsAlive = true;
        bot.Attributes![Stats.CurrentHealth] = 1000;
    }

    private static async ValueTask<(OfflinePlayer Bot, Player Leader, GameMap BotMap)> CreateFollowerAsync(IGameContext gameContext, GameMapDefinition leaderMap)
    {
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        var leader = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var botMap = CreateOpenMap(7);
        bot.Attributes![Stats.Level] = 100;
        bot.SetCurrentMapSilently(botMap);
        bot.SelectedCharacter!.CurrentMap = botMap.Definition;
        leader.SetCurrentMapSilently(new GameMap(leaderMap, TimeSpan.FromMinutes(1), 8));
        leader.Position = new Point(203, 203);
        return (bot, leader, botMap);
    }

    private static async ValueTask AssertFollowerLeavesThePartyAsync(IGameContext gameContext, GameMapDefinition leaderMap)
    {
        var (bot, leader, botMap) = await CreateFollowerAsync(gameContext, leaderMap).ConfigureAwait(false);
        var party = gameContext.PartyManager.CreateParty();
        await party.AddAsync(leader).ConfigureAwait(false);
        await party.AddAsync(bot).ConfigureAwait(false);
        var timeProvider = new ManualTimeProvider(Start);
        var navigator = new BotNavigator(bot, timeProvider);

        Assert.That(await navigator.TryHandleCrossMapLeaderFollowAsync(botMap, leader).ConfigureAwait(false), Is.True);
        timeProvider.Advance(TimeSpan.FromSeconds(20));
        Assert.That(await navigator.TryHandleCrossMapLeaderFollowAsync(botMap, leader).ConfigureAwait(false), Is.True);

        Assert.That(bot.Party, Is.Null);
        Assert.That(bot.CurrentMap, Is.SameAs(botMap));
    }

    private static (GameMapDefinition Map, WarpInfo FirstWarp, WarpInfo SecondWarp) AddMap(IGameContext gameContext, byte number, IEnumerable<Point> walkable, Point weakMonster, Point strongMonster, Point secondGate)
    {
        var terrain = new byte[ushort.MaxValue + 4];
        Array.Fill(terrain, (byte)TerrainAttributeType.Blocked, 3, terrain.Length - 3);
        foreach (var point in walkable)
        {
            terrain[3 + (point.Y * 256) + point.X] = 0;
        }

        var map = new HNMO.Persistence.BasicModel.GameMapDefinition
        {
            Id = Guid.NewGuid(),
            Number = number,
            TerrainData = terrain,
        };
        map.MonsterSpawns.Add(CreateSpawn(map, LowerFloorMonsterNumber, LowerFloorMonsterLevel, weakMonster));
        map.MonsterSpawns.Add(CreateSpawn(map, UpperFloorMonsterNumber, UpperFloorMonsterLevel, strongMonster));
        gameContext.Configuration.Maps.Add(map);

        var firstWarp = CreateWarpInfo("First", CreateGate(map, new Point(10, 10)));
        var secondWarp = CreateWarpInfo("Second", CreateGate(map, secondGate));
        gameContext.Configuration.WarpList.Add(firstWarp);
        gameContext.Configuration.WarpList.Add(secondWarp);
        return (map, firstWarp, secondWarp);
    }

    private static MonsterSpawnArea CreateSpawn(GameMapDefinition map, short monsterNumber, byte level, Point point)
    {
        var monster = new MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = monsterNumber,
            ObjectKind = NpcObjectKind.Monster,
        };
        monster.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.Level, Value = level });
        monster.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1 });
        return new MonsterSpawnArea
        {
            MonsterDefinition = monster,
            GameMap = map,
            X1 = point.X,
            X2 = point.X,
            Y1 = point.Y,
            Y2 = point.Y,
            Quantity = 1,
            SpawnTrigger = SpawnTrigger.Automatic,
        };
    }

    private static ExitGate CreateGate(GameMapDefinition map, Point point)
    {
        var gate = new HNMO.Persistence.BasicModel.ExitGate
        {
            Id = Guid.NewGuid(),
            Map = map,
            X1 = point.X,
            Y1 = point.Y,
            X2 = (byte)(point.X + 1),
            Y2 = (byte)(point.Y + 1),
        };

        map.ExitGates.Add(gate);
        return gate;
    }

    private static WarpInfo CreateWarpInfo(string name, ExitGate gate)
    {
        return new HNMO.Persistence.BasicModel.WarpInfo
        {
            Id = Guid.NewGuid(),
            Name = name,
            Gate = gate,
        };
    }

    /// <summary>
    /// A time provider whose time only moves when a test moves it.
    /// </summary>
    internal sealed class ManualTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => this._utcNow;

        /// <summary>Moves the time forward.</summary>
        /// <param name="timeSpan">The time to add.</param>
        public void Advance(TimeSpan timeSpan) => this._utcNow += timeSpan;
    }

    [Guid("0C9D6E1B-5A73-4C52-9C0E-7E4F1B2A6D38")]
    [PlugIn]
    private sealed class ClosedMapPlugIn(GameMapDefinition map) : IWarpGateEnteringPlugIn
    {
        public ValueTask WarpGateEnteringAsync(Player player, ExitGate targetGate, CancelEventArgs eventArgs)
        {
            eventArgs.Cancel |= ReferenceEquals(targetGate.Map, map);
            return ValueTask.CompletedTask;
        }
    }

    [Guid("B7E1D3A6-2C48-4F0B-A5D9-6F3E8C7B1A25")]
    private sealed class MapChangeRecordingPlugIn(Player observedPlayer) : IPlayerStateChangedPlugIn
    {
        public int MapChangeCount { get; private set; }

        public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        {
            if (ReferenceEquals(player, observedPlayer)
                && previousState != PlayerState.ChangingMap
                && currentState == PlayerState.ChangingMap)
            {
                this.MapChangeCount++;
            }

            return ValueTask.CompletedTask;
        }
    }
}
