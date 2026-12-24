// <copyright file="BotNavigatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests where bots go. They begin at 100/100 of the first map with 500 Zen; behind column 50 nobody can go.</summary>
[TestFixture]
internal sealed class BotNavigatorTests
{
    private readonly List<Monster> _monsters = [];
    private readonly List<Player> _players = [];
    private PlayerWorld _world = null!;
    private BotManager _manager = null!;
    private BotConfiguration _settings = null!;

    private GameMap First => this._world.FirstMap;

    private GameMap Second => this._world.SecondMap;

    /// <summary>Makes a world where bots of level 100 are strong.</summary>
    [SetUp]
    public void SetUp()
    {
        this._monsters.Clear();
        this._players.Clear();
        this._manager = new();
        this._world = new();
        foreach (var (stat, value) in new[] { (Stats.MaximumHealth, 1000f), (Stats.MinimumPhysBaseDmg, 100f), (Stats.MaximumPhysBaseDmg, 100f), (Stats.AttackRatePvp, 100000f), (Stats.AttackDamageIncrease, 1f), (Stats.DamageReceiveDecrement, 1f) })
        {
            this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(value, ModelBuilder.Stored(stat)) { Id = Guid.NewGuid() });
        }

        this._world.StoredValues.Add((Stats.Level, 100));
        this._settings = new();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new BotFeaturePlugIn { Configuration = this._settings });
        var map = (Model.GameMapDefinition)this.First.Definition;
        map.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = map, X1 = 100, X2 = 101, Y1 = 100, Y2 = 101, IsSpawnGate = true });
    }

    /// <summary>All leave, and nothing goes on.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        await this._manager.StopAllAsync().ConfigureAwait(false);
        foreach (var monster in this._monsters)
        {
            monster.Dispose();
        }

        foreach (var player in this._players)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        this._world.Clock.Advance(10_000);
        Assert.That(() => this._world.Clock.RunningDelays, Is.Zero.After(5000, 5));
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>After a short time, a bot walks to the place where the monsters are.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WalkAsync()
    {
        var area = this.AddArea(this.First, 50, 130, 118, 134, 122);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.PassAsync(1.9).ConfigureAwait(false);
        Assert.That((bot.Navigator.Spot, bot.HuntingOrigin, bot.Position), Is.EqualTo(((HuntingSpot?)null, new Point(100, 100), new Point(100, 100))));
        await this.PassUntilAsync(() => bot.Navigator.Spot is not null, 5).ConfigureAwait(false);
        Assert.That(bot.Navigator.Spot, Is.EqualTo(new HuntingSpot(this.First.Definition, area, 50)));
        Assert.That(IsIn(bot.HuntingOrigin, 130, 118, 134, 122), Is.True);
        await this.PassUntilAsync(() => MovementHandler.GetDistance(bot.Position, bot.HuntingOrigin) <= 3, 60).ConfigureAwait(false);
        await this.PassUntilAsync(() => !bot.IsWalking, 10).ConfigureAwait(false);
        var position = bot.Position;
        await this.PassAsync(5).ConfigureAwait(false);
        Assert.That(bot.Position, Is.EqualTo(position), "It's there.");
    }

    /// <summary>Only monsters which are always there and not too strong count, and the best ones are preferred.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FindAsync()
    {
        this.AddArea(this.First, 106);
        var best = this.AddArea(this.First, 105);
        var good = this.AddArea(this.First, 95);
        var weak = this.AddArea(this.First, 94);
        this.AddArea(this.First, 100).SpawnTrigger = SpawnTrigger.Wandering;
        this.AddArea(this.First, 100).Quantity = 0;
        this.AddArea(this.First, 100).MonsterDefinition!.ObjectKind = NpcObjectKind.PassiveNpc;
        this.AddArea(this.First, 100).MonsterDefinition = null;
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        var spots = HuntingSpot.Find(bot, this.First.Definition);
        Assert.That(spots.Select(x => (x.Area, x.Level)), Is.EqualTo(new[] { (best, 105), (good, 95), (weak, 94) }));
        Assert.That(HuntingSpot.SelectBest(spots).Select(x => x.Area), Is.EqualTo(new[] { best, good }));
        Assert.That(HuntingSpot.SelectBest([]), Is.Empty);
    }

    /// <summary>Where others hunt already, fewer go.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OccupancyAsync()
    {
        var spot = new HuntingSpot(this.First.Definition, this.AddArea(this.First, 50), 50);
        var other = new HuntingSpot(this.First.Definition, this.AddArea(this.First, 50), 50);
        spot.Area.Quantity = 18;
        var occupancy = HuntingSpotOccupancy.For(this._world);
        Assert.That(HuntingSpotOccupancy.For(this._world), Is.SameAs(occupancy));
        var players = new List<Player>();
        for (var i = 0; i < 3; i++)
        {
            players.Add((await this.EnterAsync(this.First, 20, 20).ConfigureAwait(false)).Player);
            occupancy.Set(players[i], spot);
        }

        Assert.That((occupancy.CountOthers(spot, players[0]), occupancy.GetWeight(spot, players[0])), Is.EqualTo((2, 2d)));
        occupancy.Set(players[1], other);
        occupancy.Set(players[2], null);
        Assert.That((occupancy.CountOthers(spot, players[0]), occupancy.GetWeight(spot, players[0]), occupancy.CountOthers(spot, players[2])), Is.EqualTo((0, 18d, 1)));
        Assert.That(occupancy.CountOthers(other, players[0]), Is.EqualTo(1));
        occupancy.Set(players[0], null);
        occupancy.Set(players[1], null);
    }

    /// <summary>A bot tells where it hunts, until it leaves.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OccupancyOfBotAsync()
    {
        var spot = new HuntingSpot(this.First.Definition, this.AddArea(this.First, 50, 105, 100, 105, 100), 50);
        var (player, _) = await this.EnterAsync(this.First, 20, 20).ConfigureAwait(false);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.Navigator.Spot == spot, 6).ConfigureAwait(false);
        Assert.That(HuntingSpotOccupancy.For(this._world).CountOthers(spot, player), Is.EqualTo(1));
        await this._manager.StopAllAsync().ConfigureAwait(false);
        Assert.That(HuntingSpotOccupancy.For(this._world).CountOthers(spot, player), Is.Zero);
    }

    /// <summary>A bot goes to a better map, if it can.</summary>
    /// <param name="case">What's special.</param>
    /// <param name="isGoing">Whether it goes.</param>
    /// <param name="money">What it has left.</param>
    /// <returns>The task.</returns>
    [TestCase("usual", true, 380)]
    [TestCase("forbidden", false, 500)]
    [TestCase("expensive", false, 500)]
    [TestCase("level", false, 500)]
    [TestCase("similar", false, 500)]
    [TestCase("nowhere else", true, 380)]
    public async Task WarpAsync(string @case, bool isGoing, int money)
    {
        var warp = this.AddWarp(this.Second, 120);
        if (@case != "nowhere else")
        {
            this.AddArea(this.First, @case == "similar" ? 80 : 79, 105, 105, 106, 106);
        }

        var area = this.AddArea(this.Second, 90, 125, 125, 130, 130);
        switch (@case)
        {
            case "forbidden":
                this._settings.MapsForbiddenForBots.Add(this.Second.Definition);
                break;
            case "expensive":
                warp.Costs = 501;
                break;
            case "level":
                warp.LevelRequirement = 101;
                break;
            default:
                break;
        }

        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.Navigator.Spot is not null, 20).ConfigureAwait(false);
        Assert.That((bot.CurrentMap, bot.Money, bot.Navigator.Spot!.Area == area), Is.EqualTo((isGoing ? this.Second : this.First, money, isGoing)));
        Assert.That(bot.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        if (isGoing)
        {
            await this.PassUntilAsync(() => IsIn(bot.Position, 122, 122, 133, 133), 40).ConfigureAwait(false);
        }
    }

    /// <summary>Without a warp, it goes through a gate.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GateAsync()
    {
        this.AddGate(this.First, this.Second, 110);
        this.AddArea(this.Second, 90, 125, 125, 130, 130);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.CurrentMap == this.Second, 40).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.Navigator.Spot?.Map == this.Second.Definition, 10).ConfigureAwait(false);
        Assert.That(bot.Money, Is.EqualTo(500));
    }

    /// <summary>A map which can't be reached is given up after three attempts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnreachableMapAsync()
    {
        this.AddGate(this.First, this.Second, 20);
        this.AddArea(this.Second, 90, 125, 125, 130, 130);
        var near = this.AddArea(this.First, 30, 105, 105, 106, 106);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.PassAsync(22).ConfigureAwait(false);
        Assert.That(bot.Navigator.Spot, Is.Null);
        await this.PassUntilAsync(() => bot.Navigator.Spot?.Area == near, 30).ConfigureAwait(false);
        Assert.That(bot.CurrentMap, Is.EqualTo(this.First));
    }

    /// <summary>The way to a map is the shortest one, and a warp comes before a gate.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RoutesAsync()
    {
        var maps = new[] { this.First, this.Second }.Concat(Enumerable.Range(2, 5).Select(x => this.AddMap((short)x))).ToArray();
        this._world.StoredValues.Clear();
        this._world.StoredValues.Add((Stats.Level, 40));
        var direct = this.AddGate(maps[0], maps[1], 110);
        var warp = this.AddWarp(maps[2], 10);
        var cheap = this.AddWarp(maps[2], 5);
        this.AddGate(maps[0], maps[2], 111);
        this.AddGate(maps[1], maps[3], 110);
        this.AddGate(maps[3], maps[0], 110);
        this.AddGate(maps[3], maps[4], 110);
        this.AddGate(maps[2], maps[5], 110).LevelRequirement = 41;
        this.AddGate(maps[2], maps[6], 110).LevelRequirement = 40;
        var (player, _) = await this.EnterAsync(this.First, 100, 100).ConfigureAwait(false);
        player.TryRemoveMoney(-100);
        var steps = MapRoutes.FindFirstSteps(player, _ => true);
        Assert.That(steps.ToDictionary(x => x.Key.Number, x => x.Value), Is.EquivalentTo(new Dictionary<short, MapStep>
        {
            [1] = new(null, direct), [2] = new(cheap, null), [3] = new(null, direct), [4] = new(null, direct), [6] = new(cheap, null),
        }));
        cheap.Costs = 101;
        Assert.That(MapRoutes.FindFirstSteps(player, _ => true)[maps[2].Definition], Is.EqualTo(new MapStep(warp, null)));
        cheap.Costs = 100;
        warp.Costs = 101;
        Assert.That(MapRoutes.FindFirstSteps(player, _ => true)[maps[2].Definition], Is.EqualTo(new MapStep(cheap, null)));
        Assert.That(MapRoutes.FindFirstSteps(player, x => x != maps[1].Definition).Keys.Select(x => x.Number), Is.EquivalentTo(new[] { 2, 6 }));
    }

    /// <summary>Bots leave a spot to a player.</summary>
    /// <param name="who">Who comes.</param>
    /// <param name="hasToYield">Whether the bot leaves.</param>
    /// <returns>The task.</returns>
    [TestCase("player", true)]
    [TestCase("far", false)]
    [TestCase("bot", false)]
    [TestCase("friend", false)]
    [TestCase("switched off", false)]
    public async Task YieldAsync(string who, bool hasToYield)
    {
        this._settings.ForbidBossAndGoldenTargets = who != "switched off";
        this.AddArea(this.First, 50, 105, 100, 105, 100);
        this.AddArea(this.First, 50, 105, 130, 105, 130);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.Navigator.Spot is not null && MovementHandler.GetDistance(bot.Position, bot.HuntingOrigin) <= 3, 40).ConfigureAwait(false);
        await this.PassAsync(1).ConfigureAwait(false);
        var before = bot.Navigator.Spot;
        var place = bot.HuntingOrigin;
        var (player, _) = await this.EnterAsync(this.First, (byte)(place.X + (who == "far" ? 9 : 8)), place.Y).ConfigureAwait(false);
        if (who == "bot")
        {
            player.Account!.IsBot = true;
        }
        else if (who == "friend")
        {
            // The bot is the leader, so it doesn't follow.
            Assert.That(this._world.PartyManager.CreateParty(bot, player), Is.Not.Null);
        }
        else
        {
            Assert.That(player.Account!.IsBot, Is.False);
        }

        await this.PassAsync(2).ConfigureAwait(false);
        Assert.That(bot.Navigator.Spot != before, Is.EqualTo(hasToYield));
        Assert.That(bot.HuntingOrigin != place, Is.EqualTo(hasToYield));
    }

    /// <summary>Where a player is already, a bot doesn't go.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OccupiedByPlayerAsync()
    {
        this.AddArea(this.First, 50, 105, 100, 105, 100);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        var (player, _) = await this.EnterAsync(this.First, 106, 101).ConfigureAwait(false);
        await this.PassAsync(10).ConfigureAwait(false);
        Assert.That(bot.Navigator.Spot, Is.Null);
        await player.DisconnectAsync().ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.Navigator.Spot is not null, 15).ConfigureAwait(false);
    }

    /// <summary>After three minutes without a monster, it goes elsewhere.</summary>
    /// <param name="monster">The column of the monster; 0 for none.</param>
    /// <returns>The task.</returns>
    [TestCase(113)]
    [TestCase(114)]
    [TestCase(0)]
    public async Task BarrenAsync(int monster)
    {
        var hasMonster = monster == 113;
        var area = this.AddArea(this.First, 50, 105, 100, 105, 100);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        if (monster > 0)
        {
            area.MonsterDefinition!.Attributes.Single(x => x.AttributeDefinition == Stats.MaximumHealth).Value = 10_000;
            await this.AddMonsterAsync(area, (byte)monster).ConfigureAwait(false);
        }

        await this.PassUntilAsync(() => bot.Navigator.Spot is not null, 6).ConfigureAwait(false);
        await this.PassAsync(5).ConfigureAwait(false);
        this._world.Clock.Shift += TimeSpan.FromSeconds(170);
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(bot.Navigator.Spot, Is.Not.Null);
        this._world.Clock.Shift += TimeSpan.FromSeconds(10);
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(bot.Navigator.Spot is not null, Is.EqualTo(hasMonster));
        if (!hasMonster)
        {
            this._world.Clock.Shift += TimeSpan.FromMinutes(9);
            await this.PassAsync(12).ConfigureAwait(false);
            Assert.That(bot.Navigator.Spot, Is.Null);
            await this.PassUntilAsync(() => bot.Navigator.Spot is not null, 70).ConfigureAwait(false);
        }
    }

    /// <summary>A spot without a way is given up at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoWayAsync()
    {
        this.AddArea(this.First, 50, 20, 100, 21, 101);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.PassAsync(6).ConfigureAwait(false);
        Assert.That((bot.Navigator.Spot, bot.Position), Is.EqualTo(((HuntingSpot?)null, new Point(100, 100))));
        this.AddArea(this.First, 41, 105, 100, 105, 100);
        await this.PassUntilAsync(() => bot.Navigator.Spot is { Level: 41 }, 15).ConfigureAwait(false);
    }

    /// <summary>Nobody hunts in a safe zone.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SafezoneAsync()
    {
        this.AddArea(this.First, 50, 0, 100, 9, 101);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.PassAsync(15).ConfigureAwait(false);
        Assert.That((bot.Navigator.Spot, bot.HuntingOrigin), Is.EqualTo(((HuntingSpot?)null, new Point(100, 100))));
    }

    /// <summary>After its death, it goes back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeathAsync()
    {
        this.AddArea(this.First, 50, 125, 125, 125, 125);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.PassUntilAsync(() => MovementHandler.GetDistance(bot.Position, new(125, 125)) <= 3, 40).ConfigureAwait(false);
        await this.PassAsync(2).ConfigureAwait(false);
        await bot.KillInstantlyAsync().ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.IsAlive && MovementHandler.GetDistance(bot.Position, new(100, 100)) <= 1, 15).ConfigureAwait(false);
        await this.PassUntilAsync(() => MovementHandler.GetDistance(bot.Position, new(125, 125)) <= 3, 60).ConfigureAwait(false);
    }

    /// <summary>A member of a party goes where the leader is.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FollowAsync()
    {
        this.AddArea(this.First, 50, 105, 100, 105, 100);
        this.AddWarp(this.Second, 7);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        var (leader, _) = await this.EnterAsync(this.First, 120, 100).ConfigureAwait(false);
        var party = this._world.PartyManager.CreateParty(leader, bot);
        Assert.That(party, Is.Not.Null);
        await this.PassUntilAsync(() => MovementHandler.GetDistance(bot.Position, leader.Position) <= 8, 30).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.HuntingOrigin == leader.Position, 10).ConfigureAwait(false);
        Assert.That(bot.Navigator.Spot, Is.Null);
        Assert.That(await leader.WarpToAsync(PlayerWorld.Gate(this.Second, 140, 140, 140, 140)).ConfigureAwait(false), Is.True);
        await leader.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.CurrentMap == this.Second, 25).ConfigureAwait(false);
        await this.PassUntilAsync(() => MovementHandler.GetDistance(bot.Position, leader.Position) <= 8, 60).ConfigureAwait(false);
        Assert.That(bot.Money, Is.EqualTo(493));
        this.AddArea(this.Second, 50, 170, 140, 170, 140);
        Assert.That(party!.Remove(bot), Is.True);
        await this.PassUntilAsync(() => bot.Navigator.Spot is not null, 20).ConfigureAwait(false);
    }

    /// <summary>A leader on a forbidden map isn't followed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ForbiddenLeaderAsync()
    {
        this._settings.MapsForbiddenForBots.Add(this.Second.Definition);
        this.AddWarp(this.Second, 7);
        this.AddArea(this.First, 50, 105, 100, 105, 100);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        var (leader, _) = await this.EnterAsync(this.Second, 120, 100).ConfigureAwait(false);
        var party = this._world.PartyManager.CreateParty(leader, bot);
        Assert.That(party, Is.Not.Null);
        await this.PassUntilAsync(() => bot.Navigator.Spot is not null, 6).ConfigureAwait(false);
        Assert.That((bot.CurrentMap, bot.Money), Is.EqualTo((this.First, 500)));
    }

    /// <summary>It strikes back at a player who attacks it, but it never becomes an outlaw.</summary>
    /// <param name="hasPlugIn">Whether the plug-in is there.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SelfDefenseAsync(bool hasPlugIn)
    {
        if (hasPlugIn)
        {
            this._world.PlugInManager.RegisterPlugIn<IAttackableGotHitPlugIn, BotSelfDefensePlugIn>();
        }

        var bot = await this.SpawnAsync().ConfigureAwait(false);
        var (player, _) = await this.EnterAsync(this.First, 104, 100).ConfigureAwait(false);
        var (other, _) = await this.EnterAsync(this.First, 101, 101).ConfigureAwait(false);
        bot.Attributes![Stats.CurrentHealth] = 1000;
        await this.PassAsync(3).ConfigureAwait(false);
        await new HitAction().HitAsync(bot, other, 120, Direction.West).ConfigureAwait(false);
        Assert.That((player.Attributes![Stats.CurrentHealth], other.Attributes![Stats.CurrentHealth]), Is.EqualTo((50f, 50f)));
        player.Attributes[Stats.CurrentHealth] = 1000;
        await player.MoveAsync(new(101, 100)).ConfigureAwait(false);
        await new HitAction().HitAsync(player, bot, 120, Direction.West).ConfigureAwait(false);
        Assert.That(bot.Attributes[Stats.CurrentHealth], Is.LessThan(1000));
        await player.MoveAsync(new(104, 100)).ConfigureAwait(false);
        await this.PassAsync(8).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentHealth] < 1000, Is.EqualTo(hasPlugIn));
        Assert.That((other.Attributes[Stats.CurrentHealth], bot.SelectedCharacter!.State), Is.EqualTo((50f, HeroState.New)));
        this._world.Clock.Shift += TimeSpan.FromMinutes(4);
        var health = player.Attributes[Stats.CurrentHealth];
        await this.PassAsync(3).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentHealth], Is.GreaterThanOrEqualTo(health), "It's over.");
    }

    /// <summary>It goes back to where a player has killed it, but after the second time it keeps away.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RevengeAsync()
    {
        this._world.PlugInManager.RegisterPlugIn<IAttackableGotKilledPlugIn, BotRevengePlugIn>();
        this.AddArea(this.First, 50, 160, 100, 160, 100);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        var (player, _) = await this.EnterAsync(this.First, 120, 121).ConfigureAwait(false);
        await bot.MoveAsync(new(120, 120)).ConfigureAwait(false);
        await this.KillAsync(bot, player).ConfigureAwait(false);
        await player.DisconnectAsync().ConfigureAwait(false);

        // It sets off at once, so it may have made some steps already.
        await this.PassUntilAsync(() => bot.IsAlive && MovementHandler.GetDistance(bot.Position, new(100, 100)) <= 10, 15).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.HuntingOrigin == new Point(120, 120), 3).ConfigureAwait(false);
        Assert.That(bot.Navigator.Spot, Is.Null);
        await this.PassUntilAsync(() => MovementHandler.GetDistance(bot.Position, new(120, 120)) <= 3, 30).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.Navigator.Spot is not null, 15).ConfigureAwait(false);

        var (second, _) = await this.EnterAsync(this.First, 131, 100).ConfigureAwait(false);
        await bot.MoveAsync(new(130, 100)).ConfigureAwait(false);
        await this.KillAsync(bot, second).ConfigureAwait(false);
        await second.DisconnectAsync().ConfigureAwait(false);
        await this.PassAsync(20).ConfigureAwait(false);
        Assert.That((bot.IsAlive, bot.Navigator.Spot, bot.HuntingOrigin == new Point(130, 100)), Is.EqualTo((true, (HuntingSpot?)null, false)));
        this._world.Clock.Shift += TimeSpan.FromMinutes(10);
        await this.PassUntilAsync(() => bot.Navigator.Spot is not null, 15).ConfigureAwait(false);
    }

    private static bool IsIn(Point point, byte x1, byte y1, byte x2, byte y2) => point.X >= x1 && point.X <= x2 && point.Y >= y1 && point.Y <= y2;

    private Model.MonsterSpawnArea AddArea(GameMap map, int level, byte x1 = 20, byte y1 = 20, byte x2 = 21, byte y2 = 21)
    {
        var kind = MonsterAttributeTests.CreateDefinition((Stats.Level, level), (Stats.MaximumHealth, 1000));
        (kind.MoveDelay, kind.AttackDelay, kind.RespawnDelay) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        var result = new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = map.Definition, MonsterDefinition = kind, X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Quantity = 5 };
        map.Definition.MonsterSpawns.Add(result);
        return result;
    }

    private async Task AddMonsterAsync(MonsterSpawnArea area, byte x)
    {
        var place = new Model.MonsterSpawnArea { X1 = x, X2 = x, Y1 = area.Y1, Y2 = area.Y1 };
        var monster = new Monster(place, area.MonsterDefinition!, this.First, this._world.Realm, clock: this._world.Clock);
        this._monsters.Add(monster);
        await monster.SpawnAsync().ConfigureAwait(false);
    }

    private async Task KillAsync(BotPlayer bot, Player killer)
    {
        for (var i = 0; i < 500 && bot.IsAlive; i++)
        {
            bot.Attributes![Stats.CurrentHealth] = 1;
            await new HitAction().HitAsync(killer, bot, 120, Direction.West).ConfigureAwait(false);
        }

        Assert.That(bot.IsAlive, Is.False);
    }

    private GameMap AddMap(short number)
    {
        var result = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = number, TerrainData = new byte[3 + (256 * 256)], ExpMultiplier = 1 });
        this._world.AddMap(result);
        return result;
    }

    private Model.WarpInfo AddWarp(GameMap map, int costs)
    {
        var result = new Model.WarpInfo { Id = Guid.NewGuid(), Costs = costs, LevelRequirement = 40, Gate = PlayerWorld.Gate(map, 110, 110, 111, 111) };
        this._world.Configuration.WarpList.Add(result);
        return result;
    }

    private Model.EnterGate AddGate(GameMap from, GameMap to, byte place)
    {
        var result = new Model.EnterGate { Id = Guid.NewGuid(), X1 = place, Y1 = place, X2 = place, Y2 = place, TargetGate = PlayerWorld.Gate(to, 120, 120, 120, 120) };
        from.Definition.EnterGates.Add(result);
        return result;
    }

    private async Task<(Player Player, PlayerViews Views)> EnterAsync(GameMap map, byte x, byte y)
    {
        var character = this._world.Character(x, y);
        character.CurrentMap = map.Definition;
        character.Name = "Human" + this._players.Count;
        var result = await this._world.EnterAsync(character).ConfigureAwait(false);
        this._players.Add(result.Player);
        return result;
    }

    private async Task<BotPlayer> SpawnAsync()
    {
        using (var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration))
        {
            var account = context.CreateNew<Account>();
            (account.LoginName, account.PasswordHash, account.IsBot) = ("bot0001", "-", true);
            var character = this._world.Character();
            (character.Name, character.Inventory!.Money) = ("Robot", 500);
            account.Characters.Add(character);
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(await this._manager.SpawnBotAsync(this._world, "bot0001").ConfigureAwait(false), Is.True);
        return this._manager.Bots.Single();
    }

    private async Task PassAsync(double seconds)
    {
        for (var i = 0; i < seconds * 10; i++)
        {
            this._world.Clock.Advance(100);
            await Task.Delay(2).ConfigureAwait(false);
        }
    }

    private async Task PassUntilAsync(Func<bool> condition, int seconds)
    {
        for (var i = 0; i < seconds * 10 && !condition(); i++)
        {
            this._world.Clock.Advance(100);
            await Task.Delay(2).ConfigureAwait(false);
        }

        Assert.That(condition(), Is.True, string.Join(", ", this._manager.Bots.Select(x => $"{x.Position} alive {x.IsAlive} spot {x.Navigator.Spot is not null} origin {x.HuntingOrigin}")));
    }
}
