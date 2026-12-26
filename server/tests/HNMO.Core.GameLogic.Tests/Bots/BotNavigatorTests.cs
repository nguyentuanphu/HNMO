// <copyright file="BotNavigatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using System.Runtime.InteropServices;
using System.Threading;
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
        good.Quantity = 1;
        var unknown = this.AddArea(this.First, 100);
        unknown.MonsterDefinition!.Attributes.Remove(unknown.MonsterDefinition.Attributes.Single(x => x.AttributeDefinition == Stats.Level));
        this.AddArea(this.First, 100).SpawnTrigger = SpawnTrigger.Wandering;
        this.AddArea(this.First, 100).Quantity = 0;
        this.AddArea(this.First, 100).MonsterDefinition!.ObjectKind = NpcObjectKind.PassiveNpc;
        this.AddArea(this.First, 100).MonsterDefinition = null;
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        var spots = HuntingSpot.Find(bot, this.First.Definition);
        Assert.That(spots.Select(x => (x.Area, x.Level)), Is.EqualTo(new[] { (best, 105), (good, 95), (weak, 94) }), "A monster without a level isn't known to be weak enough.");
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
        if (who == "far")
        {
            // One step to the player would be near enough.
            bot.Attributes![Stats.IsFrozen] = 1;
            await this.PassUntilAsync(() => !bot.IsWalking, 5).ConfigureAwait(false);
        }

        var seen = bot.Position;
        var (player, _) = await this.EnterAsync(this.First, (byte)(seen.X + (who == "far" ? 17 : 16)), seen.Y).ConfigureAwait(false);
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
        var places = $"bot {seen} to {bot.Position}, player {player.Position}, spot {before?.Area.X1} to {bot.Navigator.Spot?.Area.X1}, origin {place} to {bot.HuntingOrigin}";
        Assert.That(bot.Navigator.Spot != before, Is.EqualTo(hasToYield), places);
        Assert.That(bot.HuntingOrigin != place, Is.EqualTo(hasToYield), places);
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

    /// <summary>A bot goes after whoever has attacked it within five minutes, if that one isn't more than 16 tiles away.</summary>
    /// <param name="distance">The distance.</param>
    /// <param name="seconds">The time since the attack.</param>
    /// <param name="isPursued">Whether the bot goes after the other one.</param>
    /// <returns>The task.</returns>
    [TestCase(16, 0, true)]
    [TestCase(17, 0, false)]
    [TestCase(5, 290, true)]
    [TestCase(5, 301, false)]
    public async Task PursuitAsync(int distance, int seconds, bool isPursued)
    {
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerKillPenaltyExemptionPlugIn>(new Exemption());
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        var (player, _) = await this.EnterAsync(this.First, (byte)(100 + distance), 100).ConfigureAwait(false);
        await this.PassAsync(4).ConfigureAwait(false);
        Assert.That(bot.Position, Is.EqualTo(new Point(100, 100)), "Nobody has attacked it yet.");
        this._world.Clock.Shift += TimeSpan.FromMinutes(1);
        await new BotSelfDefensePlugIn().AttackableGotHitAsync(bot, player, default).ConfigureAwait(false);
        this._world.Clock.Shift += TimeSpan.FromSeconds(seconds);
        await this.PassAsync(4).ConfigureAwait(false);
        Assert.That(bot.Position != new Point(100, 100), Is.EqualTo(isPursued));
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

    /// <summary>A second death counts within half an hour.</summary>
    /// <param name="milliseconds">How long after that time it comes.</param>
    /// <param name="isGoing">Whether the bot goes back again.</param>
    /// <returns>The task.</returns>
    [TestCase(0, false)]
    [TestCase(1, true)]
    public async Task KillMemoryAsync(int milliseconds, bool isGoing)
    {
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        bot.Navigator.OnKilledByPlayer(this.First.Definition, new(120, 120));
        this._world.Clock.Shift += TimeSpan.FromMinutes(30) + TimeSpan.FromMilliseconds(milliseconds);
        bot.Navigator.OnKilledByPlayer(this.First.Definition, new(130, 100));
        await this.PassAsync(5).ConfigureAwait(false);
        Assert.That(bot.HuntingOrigin, Is.EqualTo(isGoing ? new Point(130, 100) : new Point(100, 100)));
    }

    /// <summary>A bot tries for three minutes to come back to the place of its death.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RevengeTimeAsync()
    {
        this.AddArea(this.First, 50, 105, 100, 105, 100);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        bot.Attributes![Stats.IsFrozen] = 1;
        bot.Navigator.OnKilledByPlayer(this.First.Definition, new(160, 100));
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => bot.HuntingOrigin == new Point(160, 100), 1).ConfigureAwait(false);
        for (byte i = 1; i <= 6; i++)
        {
            // Without a step it would give up after half a minute.
            this._world.Clock.Shift += TimeSpan.FromSeconds(27);
            await bot.MoveAsync(new((byte)(100 + i), 100)).ConfigureAwait(false);
            await this.MeasureAsync(() => false, 0.6, false).ConfigureAwait(false);
            Assert.That(bot.HuntingOrigin, Is.EqualTo(new Point(160, 100)));
        }

        Assert.That(await this.MeasureAsync(() => bot.Navigator.Spot is not null, 20).ConfigureAwait(false), Is.InRange(11, 15));
    }

    /// <summary>It goes back to another map, too, but not to a forbidden one.</summary>
    /// <param name="isForbidden">Whether that map is forbidden.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task RevengeOnOtherMapAsync(bool isForbidden)
    {
        this.AddArea(this.First, 50, 105, 100, 105, 100);
        this.AddWarp(this.Second, 7);
        if (isForbidden)
        {
            this._settings.MapsForbiddenForBots.Add(this.Second.Definition);
        }

        var bot = await this.SpawnAsync().ConfigureAwait(false);
        bot.Navigator.OnKilledByPlayer(this.Second.Definition, new(130, 110));
        if (isForbidden)
        {
            await this.PassUntilAsync(() => bot.Navigator.Spot is not null, 6).ConfigureAwait(false);
            Assert.That((bot.CurrentMap, bot.Money), Is.EqualTo((this.First, 500)));
            return;
        }

        await this.PassUntilAsync(() => bot.CurrentMap == this.Second && MovementHandler.GetDistance(bot.Position, new(130, 110)) <= 3, 60).ConfigureAwait(false);
        Assert.That(bot.Money, Is.EqualTo(493));
    }

    /// <summary>Once back at a death site on another map, a bot stays on that map and picks a spot there.</summary>
    /// <returns>The task.</returns>
    [Test]
    public Task ArrivalAtDeathSiteResumesHuntingOnMapAsync()
    {
        return RunAsync().WaitAsync(TimeSpan.FromSeconds(45));

        async Task RunAsync()
        {
            this.AddArea(this.First, 80, 105, 100, 105, 100);
            var secondSpot = this.AddArea(this.Second, 50, 150, 150, 150, 150);
            this.AddWarp(this.First, 7);
            this.AddWarp(this.Second, 7);
            var bot = await this.SpawnAsync().ConfigureAwait(false);
            await this.PassUntilAsync(() => bot.Navigator.Spot is not null, 15).ConfigureAwait(false);
            bot.Navigator.OnKilledByPlayer(this.Second.Definition, new(130, 110));
            await this.PassUntilAsync(() => bot.CurrentMap == this.Second && MovementHandler.GetDistance(bot.Position, new(130, 110)) <= 3, 60).ConfigureAwait(false);
            await this.PassUntilAsync(() => bot.Navigator.Spot?.Area == secondSpot && MovementHandler.GetDistance(bot.Position, new(150, 150)) <= 3, 40).ConfigureAwait(false);
            await this.PassAsync(1).ConfigureAwait(false);
            this._world.Clock.Shift += TimeSpan.FromSeconds(90);
            await this.PassAsync(2).ConfigureAwait(false);
            Assert.That((bot.CurrentMap, bot.Navigator.Spot?.Area), Is.EqualTo((this.Second, secondSpot)));
        }
    }

    /// <summary>After the second death, a bot keeps 30 tiles away from the place.</summary>
    /// <param name="column">The column of the monsters.</param>
    /// <param name="isGood">Whether the bot hunts there.</param>
    /// <returns>The task.</returns>
    [TestCase(130, false)]
    [TestCase(131, true)]
    public async Task RetreatDistanceAsync(byte column, bool isGood)
    {
        this.AddArea(this.First, 50, column, 140, column, 140);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        bot.Navigator.OnKilledByPlayer(this.First.Definition, new(100, 140));
        bot.Navigator.OnKilledByPlayer(this.First.Definition, new(100, 140));
        await this.PassAsync(6).ConfigureAwait(false);
        Assert.That(bot.Navigator.Spot is not null, Is.EqualTo(isGood));
    }

    /// <summary>The first look comes after two to three and a half seconds, and then five times per second.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BeginningAsync()
    {
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        var delays = new List<double> { await this.BeginAsync().ConfigureAwait(false) };

        // It ends as soon as an early and a late one were there. That 60 tries aren't enough is practically impossible.
        for (var i = 0; i < 60 && (delays.Min() >= 2500 || delays.Max() <= 3000); i++)
        {
            Assert.That(await this._manager.RestartBotAsync(this._world, bot).ConfigureAwait(false), Is.True);
            bot = this._manager.Bots.Single();
            delays.Add(await this.BeginAsync().ConfigureAwait(false));
        }

        Assert.That(delays, Is.All.InRange(2000, 3499));
        Assert.That((delays.Min() < 2500, delays.Max() > 3000), Is.EqualTo((true, true)));
    }

    /// <summary>A map is chosen for three minutes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MapIntervalAsync()
    {
        this.AddArea(this.First, 50, 105, 100, 105, 100);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => bot.Navigator.Spot is not null, 1).ConfigureAwait(false);
        this.AddWarp(this.Second, 7);
        this.AddArea(this.Second, 90, 125, 125, 130, 130);
        this._world.Clock.Shift += TimeSpan.FromSeconds(170);
        Assert.That(await this.MeasureAsync(() => bot.CurrentMap == this.Second, 15).ConfigureAwait(false), Is.InRange(9, 11));
    }

    /// <summary>After it has given a spot to a player, the bot keeps the next one for 20 seconds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task YieldCooldownAsync()
    {
        this.AddArea(this.First, 50, 105, 100, 105, 100);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => bot.Navigator.Spot is not null, 1).ConfigureAwait(false);
        await this.MeasureAsync(() => MovementHandler.GetDistance(bot.Position, new(105, 100)) <= 3, 10).ConfigureAwait(false);
        await this.MeasureAsync(() => false, 1, false).ConfigureAwait(false);
        var first = bot.Navigator.Spot;
        var next = this.AddArea(this.First, 50, 105, 120, 105, 120);
        await this.EnterAsync(this.First, 106, 101).ConfigureAwait(false);
        await this.MeasureAsync(() => bot.Navigator.Spot != first, 2).ConfigureAwait(false);
        var total = await this.MeasureAsync(() => bot.Navigator.Spot?.Area == next, 12).ConfigureAwait(false);
        await this.EnterAsync(this.First, 106, 121).ConfigureAwait(false);
        total += await this.MeasureAsync(() => bot.Navigator.Spot?.Area != next, 25).ConfigureAwait(false);
        Assert.That(total, Is.InRange(19.5, 20.9));
    }

    /// <summary>It tries to reach a leader on another map every 20 seconds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FollowCooldownAsync()
    {
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        var (leader, _) = await this.EnterAsync(this.Second, 120, 100).ConfigureAwait(false);
        Assert.That(this._world.PartyManager.CreateParty(leader, bot), Is.Not.Null);
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => false, 1, false).ConfigureAwait(false);
        this.AddWarp(this.Second, 7);
        Assert.That(await this.MeasureAsync(() => bot.CurrentMap == this.Second, 25).ConfigureAwait(false), Is.InRange(18.5, 19.9));
    }

    /// <summary>It tries to travel every ten seconds, and gives up after the third time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TravelCooldownAsync()
    {
        this.AddGate(this.First, this.Second, 20);
        this.AddArea(this.Second, 90, 125, 125, 130, 130);
        this.AddArea(this.First, 30, 105, 105, 106, 106);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(await this.MeasureAsync(() => bot.Navigator.Spot is not null, 40).ConfigureAwait(false), Is.InRange(20, 22));
    }

    /// <summary>Without any spot, it looks again after ten seconds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SpotCooldownAsync()
    {
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => false, 1, false).ConfigureAwait(false);
        this.AddArea(this.First, 50, 105, 100, 105, 100);
        Assert.That(await this.MeasureAsync(() => bot.Navigator.Spot is not null, 15).ConfigureAwait(false), Is.InRange(8.5, 9.9));
    }

    /// <summary>It's there as soon as it's within three tiles.</summary>
    /// <param name="column">The column of the spot.</param>
    /// <param name="isMoving">Whether the bot has to walk.</param>
    /// <returns>The task.</returns>
    [TestCase(103, false)]
    [TestCase(104, true)]
    public async Task ArrivalAsync(int column, bool isMoving)
    {
        this.AddArea(this.First, 50, (byte)column, 100, (byte)column, 100);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => false, 4, false).ConfigureAwait(false);
        Assert.That(bot.HuntingOrigin, Is.EqualTo(new Point((byte)column, 100)));
        Assert.That(bot.Position != new Point(100, 100), Is.EqualTo(isMoving));
    }

    /// <summary>Who can't move for 30 seconds gives up the spot.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StuckAsync()
    {
        this.AddArea(this.First, 50, 130, 100, 130, 100);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        bot.Attributes![Stats.IsFrozen] = 1;
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => bot.Navigator.Spot is not null, 1).ConfigureAwait(false);
        Assert.That(await this.MeasureAsync(() => bot.Navigator.Spot is null, 40).ConfigureAwait(false), Is.InRange(29.5, 30.5));
        Assert.That(bot.Position, Is.EqualTo(new Point(100, 100)));
    }

    /// <summary>If something comes in its way, it looks for another way after eight seconds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewWayAsync()
    {
        this.AddArea(this.First, 50, 140, 100, 140, 100);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => bot.Navigator.Spot is not null, 1).ConfigureAwait(false);
        for (byte y = 80; y <= 120; y++)
        {
            this.First.Terrain.ApplyTerrainAttribute(120, y, 4, true);
        }

        var (last, still, pause) = (bot.Position, 0d, 0d);
        for (var i = 0; i < 300 && MovementHandler.GetDistance(bot.Position, new(140, 100)) > 3; i++)
        {
            await this.MeasureAsync(() => false, 0.2, false).ConfigureAwait(false);
            still = bot.Position == last ? still + 0.2 : 0;
            (last, pause) = (bot.Position, Math.Max(pause, still));
        }

        Assert.That(MovementHandler.GetDistance(bot.Position, new(140, 100)), Is.LessThanOrEqualTo(3));
        Assert.That(pause, Is.InRange(7.5, 8.5));
    }

    /// <summary>Whoever brings it to another map, it arrives there without a client, and looks for a spot there.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BroughtAwayAsync()
    {
        this._settings.MapsForbiddenForBots.Add(this.First.Definition);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(await bot.WarpToAsync(PlayerWorld.Gate(this.Second, 100, 100, 100, 100)).ConfigureAwait(false), Is.True);
        await this.MeasureAsync(() => bot.CurrentMap == this.Second, 1).ConfigureAwait(false);
        Assert.That(bot.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>It goes only as near to the leader as it has to.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NearLeaderAsync()
    {
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        var (leader, _) = await this.EnterAsync(this.First, 124, 100).ConfigureAwait(false);
        Assert.That(this._world.PartyManager.CreateParty(leader, bot), Is.Not.Null);
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => MovementHandler.GetDistance(bot.Position, leader.Position) <= 8, 15).ConfigureAwait(false);
        await this.MeasureAsync(() => false, 5, false).ConfigureAwait(false);
        Assert.That(MovementHandler.GetDistance(bot.Position, leader.Position), Is.EqualTo(8));
    }

    /// <summary>Without a positive hunting range, a bot still yields to players within two tiles (effective range one).</summary>
    /// <param name="isNullSettings">Whether settings are missing rather than zero.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public Task ZeroHuntingRangeUsesMinimumOneAsync(bool isNullSettings)
    {
        return RunAsync().WaitAsync(TimeSpan.FromSeconds(45));

        async Task RunAsync()
        {
            this.AddArea(this.First, 50, 105, 100, 105, 100);
            this.AddArea(this.First, 50, 105, 130, 105, 130);
            var bot = await this.SpawnAsync().ConfigureAwait(false);
            bot.MuHelperSettings = isNullSettings
                ? null
                : System.Reflection.DispatchProxy.Create<HNMO.GameLogic.MuHelper.IMuHelperSettings, HNMO.GameLogic.Tests.Offline.OfflineTestBase.Choice>();
            await this.PassUntilAsync(() => bot.Navigator.Spot is not null && MovementHandler.GetDistance(bot.Position, bot.HuntingOrigin) <= 3, 40).ConfigureAwait(false);
            await this.PassAsync(1).ConfigureAwait(false);
            var spot = bot.Navigator.Spot;
            var seen = bot.Position;
            await this.EnterAsync(this.First, (byte)(seen.X + 2), seen.Y).ConfigureAwait(false);
            await this.PassAsync(2).ConfigureAwait(false);
            Assert.That(bot.Navigator.Spot, Is.Not.EqualTo(spot));
        }
    }

    /// <summary>A gate which is several walks away is reached at the first attempt.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FarGateAsync()
    {
        this.AddGate(this.First, this.Second, 150);
        this.AddArea(this.Second, 90, 125, 125, 130, 130);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => bot.CurrentMap == this.Second, 60).ConfigureAwait(false);
    }

    /// <summary>After it has arrived on a map, it goes on at once, and has three new attempts for the next step.</summary>
    /// <param name="hasGate">Whether the first step is a gate and not a warp.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task NextStepAsync(bool hasGate)
    {
        var third = this.AddMap(2);
        if (hasGate)
        {
            this.AddGate(this.First, this.Second, 110);
        }
        else
        {
            this.AddWarp(this.Second, 7);
        }

        this.AddGate(this.Second, third, 20);
        this.AddArea(third, 90, 125, 125, 130, 130);
        this.AddArea(this.Second, 30, 125, 125, 130, 130);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => bot.CurrentMap == this.Second, 15).ConfigureAwait(false);
        Assert.That(await this.MeasureAsync(() => bot.Navigator.Spot is not null, 40).ConfigureAwait(false), Is.InRange(20, 22));
        Assert.That(bot.CurrentMap, Is.EqualTo(this.Second));
    }

    /// <summary>If it isn't let through three times, it gives up the map.</summary>
    /// <param name="hasGate">Whether there is a gate and no warp.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task RefusedAsync(bool hasGate)
    {
        var guard = new Guard { IsRefusing = true };
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IWarpGateEnteringPlugIn>(guard);
        if (hasGate)
        {
            this.AddGate(this.First, this.Second, 110);
        }
        else
        {
            this.AddWarp(this.Second, 7);
        }

        this.AddArea(this.Second, 90, 125, 125, 130, 130);
        this.AddArea(this.First, 30, 105, 105, 106, 106);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => bot.Navigator.Spot is not null, 40).ConfigureAwait(false);
        Assert.That((guard.Count, bot.CurrentMap), Is.EqualTo((3, this.First)));
    }

    /// <summary>The end of a bot waits for what it does.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EndAsync()
    {
        var guard = new Guard();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IWarpGateEnteringPlugIn>(guard);
        this.AddWarp(this.Second, 7);
        this.AddArea(this.Second, 90, 125, 125, 130, 130);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        guard.Release = new();
        this._world.Clock.Advance(3500);
        Assert.That(() => guard.Count, Is.EqualTo(1).After(5000, 5));
        var end = bot.Navigator.DisposeAsync().AsTask();
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(end.IsCompleted, Is.False);
        guard.Release.SetResult();
        await end.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }

    /// <summary>The more monsters a spot has, the likelier it's chosen, wherever it stands in the list.</summary>
    /// <param name="first">The number of monsters of the first one.</param>
    /// <param name="second">The number of monsters of the second one.</param>
    /// <returns>The task.</returns>
    [TestCase(1, 30000)]
    [TestCase(30000, 1)]
    public async Task DrawAsync(int first, int second)
    {
        var areas = new[] { this.AddArea(this.First, 50, 105, 100, 105, 100), this.AddArea(this.First, 50, 105, 112, 105, 112) };
        (areas[0].Quantity, areas[1].Quantity) = ((short)first, (short)second);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        await this.MeasureAsync(() => bot.Navigator.Spot is not null, 1).ConfigureAwait(false);
        Assert.That(bot.Navigator.Spot!.Area, Is.EqualTo(areas[first > second ? 0 : 1]));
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

    /// <summary>Lets the time pass until the first look of the bot.</summary>
    /// <returns>The milliseconds.</returns>
    private async Task<double> BeginAsync()
    {
        double Get() => Enumerable.Range(1900, 2700).FirstOrDefault(x => this._world.Clock.IsWaiting(x));
        Assert.That(Get, Is.GreaterThan(0).After(5000, 5));
        var result = Get();
        this._world.Clock.Advance(result);
        await Task.Yield();
        return result;
    }

    /// <summary>Lets the time pass from look to look of the bot, so that it's exact also on a busy machine.</summary>
    /// <param name="condition">What ends it.</param>
    /// <param name="seconds">The longest time.</param>
    /// <param name="hasToEnd">Whether the condition has to come.</param>
    /// <returns>The seconds.</returns>
    private async Task<double> MeasureAsync(Func<bool> condition, double seconds, bool hasToEnd = true)
    {
        for (var i = 0; ; i++)
        {
            Assert.That(() => this._world.Clock.IsWaiting(200), Is.True.After(5000, 1));
            await Task.Delay(1).ConfigureAwait(false);
            var isEnd = condition();
            if (isEnd || i >= Math.Round(seconds * 5))
            {
                Assert.That(isEnd, Is.EqualTo(hasToEnd));
                return i / 5d;
            }

            this._world.Clock.Advance(200);
        }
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

    /// <summary>Stands at all gates.</summary>
    [System.Runtime.InteropServices.Guid("B1D7E0A4-52C6-4F3B-9A18-6E0C7D2F4B95")]
    private sealed class Guard : IWarpGateEnteringPlugIn
    {
        private volatile int _count;

        public bool IsRefusing { get; init; }

        public TaskCompletionSource? Release { get; set; }

        public int Count => this._count;

        public async ValueTask WarpGateEnteringAsync(WarpGateEnteringArgs args)
        {
            Interlocked.Increment(ref this._count);
            args.Cancel = this.IsRefusing;
            if (this.Release is { } release)
            {
                await release.Task.ConfigureAwait(false);
            }
        }
    }

    [Guid("5B1C7F02-6E4D-4A39-8D71-C3A9E0B4F612")]
    private sealed class Exemption : IPlayerKillPenaltyExemptionPlugIn
    {
        public void CheckExemption(PlayerKillPenaltyExemptionArgs args) => args.IsExempted = true;
    }
}
