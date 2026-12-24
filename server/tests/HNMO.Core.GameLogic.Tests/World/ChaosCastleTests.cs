// <copyright file="ChaosCastleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the chaos castle.</summary>
[TestFixture]
internal class ChaosCastleTests : MiniGameRunTestBase
{
    private const int Calm = 50;
    private const int Blast = 51;
    private static readonly Point Middle = new(33, 91);
    private TestRandom _random = null!;

    /// <summary>Makes the jewels, and a game whose chances the test decides.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpCastleAsync()
    {
        foreach (var number in new short[] { 13, 14 })
        {
            this.World.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = number, Name = "Jewel", Width = 1, Height = 1, Durability = 1 });
        }

        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this._random = new();
        this.Game = new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock) { MiniGameRandomizer = this._random };
    }

    /// <summary>The floor is a safe zone until the game begins. So long, the cash shop can be opened there.</summary>
    [Test]
    public async Task CashShopAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<GameLogic.PlugIns.IFeaturePlugIn, GameLogic.CashShop.CashShopFeaturePlugIn>();
        this.World.Configuration.CashShopConfiguration = new Model.CashShopConfiguration { Id = Guid.NewGuid() };
        this.EventMap.TerrainData![3 + (12 * 256) + 10] = (byte)TerrainAttributeType.Safezone;
        var definition = this.DefineCastle();
        definition.ChangeEvents.Single().TerrainChanges.Add(new Model.MiniGameTerrainChange { TerrainAttribute = TerrainAttributeType.Safezone, StartX = 10, EndX = 10, StartY = 12, EndY = 12 });
        var (player, views, game) = await this.JoinAsync(definition, "P1").ConfigureAwait(false);
        await this.JoinAsync(definition, "P2").ConfigureAwait(false);
        var actions = new PlayerActions.CashShop.CashShopActions();
        views.TakeLog();
        await actions.OpenAsync(player).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Member("shop open True"));
        await this.BeginAsync(game).ConfigureAwait(false);
        views.TakeLog();
        await actions.OpenAsync(player).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Member("shop open False"));
    }

    /// <summary>The floor gets smaller after 60, 70 and 80 of a hundred. This is the vector with five players and 98 places.</summary>
    [Test]
    public async Task ProgressAsync()
    {
        this.SpawnMany(98);
        var definition = this.DefineCastle(hasStages: true);
        var (player, views, game) = await this.JoinAsync(definition, "P1").ConfigureAwait(false);
        for (var i = 2; i <= 5; i++)
        {
            await this.JoinAsync(definition, $"P{i}").ConfigureAwait(false);
        }

        await this.BeginAsync(game).ConfigureAwait(false);
        Assert.That(States(views), Is.EqualTo(new[] { "chaos Started 1200 5/100" }));
        var monsters = Monsters(game);
        Assert.That(monsters, Has.Count.EqualTo(95));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(States(views), Is.EqualTo(new[] { "chaos Running 1199 100/100" }));

        await KillManyAsync(monsters.Take(59), player).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(States(views), Is.EqualTo(new[] { "chaos Running 1198 41/100" }));
        await KillAsync(monsters[59], player).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(States(views), Is.EqualTo(new[] { "chaos RunningShrinkingStageOne 1197 40/100" }));
        await KillManyAsync(monsters.Skip(60).Take(10), player).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(States(views), Is.EqualTo(new[] { "chaos RunningShrinkingStageTwo 1196 30/100" }));
        await KillManyAsync(monsters.Skip(70).Take(10), player).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(States(views), Is.EqualTo(new[] { "chaos RunningShrinkingStageThree 1195 20/100" }));
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>When the floor goes, whoever stands there dies, and the monsters come closer to the middle.</summary>
    [TestCase(23, 91, 25, 91)]
    [TestCase(24, 91, 25, 91)]
    [TestCase(33, 76, 33, 77)]
    [TestCase(33, 75, 33, 77)]
    [TestCase(23, 75, 25, 77)]
    [TestCase(44, 108, 42, 106)]
    [TestCase(30, 91, 30, 91)]
    public async Task LoseGroundAsync(int x, int y, int expectedX, int expectedY)
    {
        this.SpawnMany(2);
        var definition = this.DefineCastle();
        definition.ChangeEvents.Add(ChangeEvent(1, 1, (23, 75, 44, 76), (43, 77, 44, 108), (23, 107, 42, 108), (23, 77, 24, 106)));
        var (player, views, game) = await this.JoinAsync(definition, "Falling").ConfigureAwait(false);
        var (other, _, _) = await this.JoinAsync(definition, "Standing").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await player.MoveAsync(new(23, 80)).ConfigureAwait(false);
        await other.MoveAsync(new(25, 80)).ConfigureAwait(false);
        var monsters = Monsters(game);
        await monsters[1].MoveAsync(new((byte)x, (byte)y)).ConfigureAwait(false);
        await KillAsync(monsters[0], other).ConfigureAwait(false);
        await this.UntilAsync(() => !player.IsAlive).ConfigureAwait(false);
        Assert.That((other.IsAlive, monsters[1].IsAlive, monsters[1].Position), Is.EqualTo((true, true, new Point((byte)expectedX, (byte)expectedY))));
        Assert.That(player.LastDeath!.Killer, Is.SameAs(player));
        Assert.That(views.TakeLog(), Does.Contain("me dead by nobody"));
        Assert.That(((ScoredMiniGame)game).GetPoints(other), Is.EqualTo(2));
    }

    /// <summary>More than five tiles away there is no way back to the ground.</summary>
    [TestCase(5, 91 - 13 + 5)]
    [TestCase(6, 78)]
    public async Task TooFarAsync(int distance, int expectedY)
    {
        this.SpawnMany(2);
        var definition = this.DefineCastle();
        definition.ChangeEvents.Add(ChangeEvent(1, 1, (0, 0, 255, (byte)(78 + distance - 1))));
        var (player, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        await this.JoinAsync(definition, "Two").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        var monsters = Monsters(game);
        await monsters[1].MoveAsync(new(33, 78)).ConfigureAwait(false);
        await KillAsync(monsters[0], player).ConfigureAwait(false);
        Assert.That(monsters[1].Position, Is.EqualTo(new Point(33, (byte)expectedY)));
    }

    /// <summary>A killed monster explodes in 49 of 100 cases, and pushes who is near.</summary>
    [TestCase(Calm, 1, 0, 0, 34, 91)]
    [TestCase(Blast, 1, 1, 0, 37, 95)]
    [TestCase(Blast, 1, 1, 1, 38, 96)]
    [TestCase(Blast, 2, 0, 0, 37, 89)]
    [TestCase(Blast, 2, 2, 0, 37, 95)]
    [TestCase(Blast, 2, -2, 1, 38, 86)]
    [TestCase(Blast, 3, 0, 0, 36, 91)]
    [TestCase(Blast, 3, 1, 1, 37, 93)]
    [TestCase(Blast, 3, 2, 1, 37, 94)]
    [TestCase(Blast, 4, 0, 1, 37, 91)]
    public async Task ExplodeAsync(int chance, int x, int y, int extra, int expectedX, int expectedY)
    {
        var (player, game, monsters) = await this.BeginFightAsync().ConfigureAwait(false);
        await player.MoveAsync(new((byte)(Middle.X + x), (byte)(Middle.Y + y))).ConfigureAwait(false);
        this._random.Explosion = chance;
        this._random.Distance = (min, max) => Math.Min(min + extra, max - 1);
        this._random.Half = extra;
        await KillAsync(monsters[0], player).ConfigureAwait(false);
        Assert.That((player.Position, player.IsAlive), Is.EqualTo((new Point((byte)expectedX, (byte)expectedY), true)));
        Assert.That(((ScoredMiniGame)game).GetPoints(player), Is.EqualTo(2));
    }

    /// <summary>The longest distance of each bracket can be drawn, but nothing beyond it.</summary>
    [TestCase(0, 3, 4)]
    [TestCase(1, 3, 4)]
    [TestCase(2, 2, 3)]
    [TestCase(3, 0, 1)]
    public async Task BlastDistanceAsync(int distance, int shortest, int longest)
    {
        var (player, _, monsters) = await this.BeginFightAsync().ConfigureAwait(false);
        await player.MoveAsync(new((byte)(Middle.X + distance), Middle.Y)).ConfigureAwait(false);
        this._random.Explosion = Blast;
        this._random.Ranges.Clear();
        await KillAsync(monsters[0], player).ConfigureAwait(false);

        // A random side is drawn, too, because both are in the same row.
        Assert.That(this._random.Ranges.Distinct(), Is.EquivalentTo(new[] { (0, 100), (0, 2), (shortest, longest + 1) }.Distinct()));
    }

    /// <summary>Walls don't hold anybody back. Whoever lands in one dies at once.</summary>
    [Test]
    public async Task BlastAgainstWallAsync()
    {
        var (player, game, monsters) = await this.BeginFightAsync().ConfigureAwait(false);
        game.Map.Terrain.ApplyTerrainAttribute(37, 95, (byte)TerrainAttributeType.Blocked, true);
        await player.MoveAsync(new(34, 92)).ConfigureAwait(false);
        this._random.Explosion = Blast;
        await KillAsync(monsters[0], player).ConfigureAwait(false);
        Assert.That((player.Position, player.IsAlive), Is.EqualTo((new Point(37, 95), false)));
    }

    /// <summary>Whoever is just teleporting isn't pushed, but it dies if there is no floor.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task BlastWhileTeleportingAsync(bool hasGround)
    {
        var (player, game, monsters) = await this.BeginFightAsync().ConfigureAwait(false);
        await player.MoveAsync(new(34, 92)).ConfigureAwait(false);
        game.Map.Terrain.ApplyTerrainAttribute(34, 92, (byte)TerrainAttributeType.NoGround, !hasGround);
        typeof(Player).GetProperty(nameof(Player.IsTeleporting))!.SetValue(player, true);
        this._random.Explosion = Blast;
        await KillAsync(monsters[0], player).ConfigureAwait(false);
        Assert.That((player.Position, player.IsAlive), Is.EqualTo((new Point(34, 92), hasGround)));
    }

    /// <summary>Whoever is pushed over the edge dies at once. That's no kill of another player.</summary>
    [Test]
    public async Task BlastOverTheEdgeAsync()
    {
        var (player, game, monsters) = await this.BeginFightAsync().ConfigureAwait(false);
        game.Map.Terrain.ApplyTerrainAttribute(37, 95, (byte)TerrainAttributeType.NoGround, true);
        await player.MoveAsync(new(34, 92)).ConfigureAwait(false);
        this._random.Explosion = Blast;
        await KillAsync(monsters[0], player).ConfigureAwait(false);
        Assert.That((player.Position, player.IsAlive, ((ScoredMiniGame)game).GetPoints(player)), Is.EqualTo((new Point(37, 95), false, 2)));
    }

    /// <summary>Only a few monsters have a jewel. The others leave nothing.</summary>
    [TestCase(1, 0, 2)]
    [TestCase(2, 1, 1)]
    [TestCase(3, 1, 2)]
    [TestCase(4, 1, 2)]
    [TestCase(5, 2, 1)]
    [TestCase(6, 2, 2)]
    [TestCase(7, 2, 3)]
    public async Task JewelsAsync(int level, int bless, int soul)
    {
        this.SpawnMany(8);
        var definition = this.DefineCastle((byte)level);
        var (player, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        await this.JoinAsync(definition, "Two").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);

        // The same number is drawn twice, and the first and the last can be drawn.
        Assert.That(this._random.Ranges.Distinct(), Is.EqualTo(new[] { (1, 9) }));
        await KillManyAsync(Monsters(game), player).ConfigureAwait(false);
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.UntilAsync(() => game.Map.GetObjects().OfType<DroppedItem>().Count() == bless + soul).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        var drops = game.Map.GetObjects().OfType<DroppedItem>().Select(x => x.Item.Definition!).ToList();
        Assert.That((drops.Count(x => x is { Group: 14, Number: 13 }), drops.Count(x => x is { Group: 14, Number: 14 }), drops.Count), Is.EqualTo((bless, soul, bless + soul)));
        Assert.That(game.Map.GetObjects().OfType<DroppedMoney>(), Is.Empty);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Twelve monsters and three players are 27 points. The best survivor wins.</summary>
    [Test]
    public async Task WinnerAsync()
    {
        this.SpawnMany(14);
        var definition = this.DefineCastle();
        definition.Rewards.Add(new Model.MiniGameReward { Id = Guid.NewGuid(), RewardType = MiniGameRewardType.Experience, RewardAmount = 500, RequiredSuccess = MiniGameSuccessFlags.Winner });
        var (winner, views, game) = await this.JoinAsync(definition, "Winner").ConfigureAwait(false);
        var (second, secondViews, _) = await this.JoinAsync(definition, "Second").ConfigureAwait(false);
        var victims = new List<Player>();
        for (var i = 1; i <= 3; i++)
        {
            victims.Add((await this.JoinAsync(definition, $"Victim{i}").ConfigureAwait(false)).Player);
        }

        await this.BeginAsync(game).ConfigureAwait(false);
        var monsters = Monsters(game);
        await KillManyAsync(monsters.Take(12), winner).ConfigureAwait(false);
        await KillAsync(monsters[12], second).ConfigureAwait(false);
        foreach (var victim in victims)
        {
            await victim.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), winner).ConfigureAwait(false);
        }

        await this.UntilAsync(() => ((ScoredMiniGame)game).GetPoints(winner) == 27).ConfigureAwait(false);
        Assert.That((((ScoredMiniGame)game).GetPoints(second), winner.SelectedCharacter!.State, winner.SelectedCharacter.PlayerKillCount), Is.EqualTo((2, HeroState.New, 0)));
        game.FinishEvent();
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        Assert.That(game.Winner, Is.SameAs(winner));
        Assert.That(States(views).Last(), Is.EqualTo("chaos result True Winner 12 3 500"));
        Assert.That(States(secondViews).Last(), Is.EqualTo("chaos result False Second 1 0 500"));
    }

    /// <summary>It's over when nobody else is there, but not before the last monster is dead.</summary>
    [Test]
    public async Task LastOneAsync()
    {
        this.SpawnMany(1);
        var definition = this.DefineCastle();
        var (player, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        var (other, _, _) = await this.JoinAsync(definition, "Two").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.LeaveAsync(other).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
        await KillAsync(Monsters(game).Single(), player).ConfigureAwait(false);
        this.World.Clock.Advance(1000);
        await this.UntilAsync(() => game.Winner == player).ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Ended));
    }

    /// <summary>When the last player leaves, it's over at once, and nothing is counted any more.</summary>
    [Test]
    public async Task NobodyLeftAsync()
    {
        this.SpawnMany(1);
        var definition = this.DefineCastle();
        definition.ChangeEvents.Add(ChangeEvent(1, 10, (0, 0, 1, 1)));
        var (player, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        var (other, _, _) = await this.JoinAsync(definition, "Two").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.LeaveAsync(other).ConfigureAwait(false);
        Assert.That((game.MissingKills, game.State), Is.EqualTo((9, MiniGameState.Playing)));
        await this.LeaveAsync(player).ConfigureAwait(false);
        Assert.That(game.MissingKills, Is.Not.EqualTo(8));
        await this.UntilAsync(() => game.State is MiniGameState.Ended or MiniGameState.Disposed).ConfigureAwait(false);
    }

    /// <summary>A jewel which is switched off isn't left.</summary>
    [Test]
    public async Task InactiveJewelAsync()
    {
        this.World.Configuration.Items.Single(x => x is { Group: 14, Number: 14 }).IsActive = false;
        this.SpawnMany(8);
        var definition = this.DefineCastle(7);
        var (player, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        await this.JoinAsync(definition, "Two").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await KillManyAsync(Monsters(game), player).ConfigureAwait(false);
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.UntilAsync(() => game.Map.GetObjects().OfType<DroppedItem>().Count() == 2).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(game.Map.GetObjects().OfType<DroppedItem>().Select(x => (int)x.Item.Definition!.Number), Is.EqualTo(new[] { 13, 13 }));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Two players go on without monsters.</summary>
    [Test]
    public async Task TwoWithoutMonstersAsync()
    {
        var definition = this.DefineCastle();
        var (_, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        await this.JoinAsync(definition, "Two").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
    }

    /// <summary>Whoever dies or leaves counts once. Whoever has lost the connection can come back and doesn't count.</summary>
    [TestCase("death", 1)]
    [TestCase("warp", 1)]
    [TestCase("connection", 0)]
    public async Task CountPlayersAsync(string how, int expected)
    {
        this.SpawnMany(1);
        var definition = this.DefineCastle();
        definition.ChangeEvents.Add(ChangeEvent(1, 10, (0, 0, 1, 1)));
        var (_, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        var (other, views, _) = await this.JoinAsync(definition, "Two").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        var before = game.MissingKills;
        views.TakeLog();
        if (how == "death")
        {
            await other.KillInstantlyAsync().ConfigureAwait(false);
            await this.UntilAsync(() => game.MissingKills == before - 1).ConfigureAwait(false);
            await this.LeaveAsync(other).ConfigureAwait(false);
        }
        else if (how == "warp")
        {
            await this.LeaveAsync(other).ConfigureAwait(false);
            Assert.That(States(views), Is.EqualTo(new[] { "chaos Ended 1200 2/100" }));
        }
        else
        {
            await other.DisconnectAsync().ConfigureAwait(false);
        }

        Assert.That(before - game.MissingKills, Is.EqualTo(expected));
    }

    /// <summary>Everybody is an enemy here, also in a party. In other events nobody is.</summary>
    [TestCase(MiniGameType.ChaosCastle, true)]
    [TestCase(MiniGameType.DevilSquare, false)]
    public async Task EnemiesAsync(MiniGameType type, bool areEnemies)
    {
        var definition = this.DefineCastle();
        definition.Type = type;
        var (one, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        var (two, _, _) = await this.JoinAsync(definition, "Two").ConfigureAwait(false);
        var outside = await this.EnterAsync("Outside").ConfigureAwait(false);
        Assert.That(BotPvpRules.IsLegalPvpTarget(one, two), Is.False, "It hasn't begun yet.");
        await this.BeginAsync(game).ConfigureAwait(false);
        Assert.That((game.AllowPlayerKilling, SkillRules.Instance.IsHostile(one, two)), Is.EqualTo((areEnemies, areEnemies)));
        Assert.That((BotPvpRules.IsLegalPvpTarget(one, two), BotPvpRules.IsLegalPvpTarget(one, outside), BotPvpRules.IsLegalPvpTarget(one, one)), Is.EqualTo((areEnemies, false, false)));
        Assert.That(this.Game.PartyManager.CreateParty(one, two), Is.Not.Null);
        Assert.That((SkillRules.Instance.IsHostile(one, two), SkillRules.Instance.IsHostile(one, one)), Is.EqualTo((areEnemies, false)));
        Assert.That((SkillRules.Instance.IsHostile(outside, one), new SkillRules(false).IsHostile(one, two)), Is.EqualTo((false, areEnemies)));
    }

    /// <summary>Players of this event can fight, also if they can't on the rest of the server.</summary>
    [TestCase(MiniGameType.ChaosCastle, true)]
    [TestCase(MiniGameType.DevilSquare, false)]
    public async Task FightsWithoutPvpAsync(MiniGameType type, bool expected)
    {
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = new ServerGame(this.World, 0, RealmKind.SeasonSix) { PvpEnabled = false };
        var definition = this.DefineCastle();
        definition.Type = type;
        var (one, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        var (two, views, _) = await this.JoinAsync(definition, "Two").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        game.Map.Terrain.SafezoneMap[one.Position.X, one.Position.Y] = false;
        await two.MoveAsync(one.Position).ConfigureAwait(false);
        views.TakeLog();
        await new PlayerActions.HitAction().HitAsync(one, two, 0, Direction.South).ConfigureAwait(false);
        Assert.That(views.TakeLog().Any(x => x.Contains("hit", StringComparison.Ordinal)), Is.EqualTo(expected));
    }

    /// <summary>An event can open a safezone. Then players can be hurt there.</summary>
    [Test]
    public async Task OpenSafezoneAsync()
    {
        this.EventMap.TerrainData![3 + (12 * 256) + 10] = (byte)TerrainAttributeType.Safezone;
        var definition = this.DefineCastle();
        definition.ChangeEvents.Single().TerrainChanges.Add(new Model.MiniGameTerrainChange { TerrainAttribute = TerrainAttributeType.Safezone, StartX = 10, EndX = 10, StartY = 12, EndY = 12 });
        var (player, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        await this.JoinAsync(definition, "Two").ConfigureAwait(false);
        Assert.That(player.IsInSafezone, Is.True);
        await this.BeginAsync(game).ConfigureAwait(false);
        Assert.That(player.IsInSafezone, Is.False);
    }

    /// <summary>Nothing protects from it, and it's only possible once.</summary>
    [Test]
    public async Task KillInstantlyAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var before = player.LastDeath;
        await player.KillInstantlyAsync().ConfigureAwait(false);
        var death = player.LastDeath;
        await player.KillInstantlyAsync().ConfigureAwait(false);
        Assert.That((before, player.IsAlive, player.Attributes![Stats.CurrentHealth]), Is.EqualTo(((DeathInformation?)null, false, 0f)));
        Assert.That(player.LastDeath, Is.Not.Null.And.SameAs(death));
        await this.UntilAsync(() => player.PlayerState.CurrentState == PlayerState.Dead).ConfigureAwait(false);
        this.World.Clock.Advance(Player.ReturnDelay.TotalMilliseconds);
        await this.UntilAsync(() => player.IsAlive).ConfigureAwait(false);
        var offline = new Player(this.Game, new PlayerViews());
        await offline.KillInstantlyAsync().ConfigureAwait(false);
    }

    private static string[] States(PlayerViews views) => [.. views.TakeLog().Where(x => x.StartsWith("chaos", StringComparison.Ordinal))];

    private static List<Monster> Monsters(MiniGameContext game) => [.. game.Map.GetObjects().OfType<Monster>().Where(x => x.IsAlive)];

    private static async Task KillManyAsync(IEnumerable<Monster> monsters, Player player)
    {
        foreach (var monster in monsters)
        {
            await KillAsync(monster, player).ConfigureAwait(false);
        }
    }

    private static Model.MiniGameChangeEvent ChangeEvent(int index, short kills, params (byte StartX, byte StartY, byte EndX, byte EndY)[] areas)
    {
        var result = new Model.MiniGameChangeEvent { Id = Guid.NewGuid(), Index = index, Target = KillTarget.AnyObject, NumberOfKills = kills };
        foreach (var (startX, startY, endX, endY) in areas)
        {
            result.TerrainChanges.Add(new Model.MiniGameTerrainChange { TerrainAttribute = TerrainAttributeType.NoGround, SetTerrainAttribute = true, StartX = startX, StartY = startY, EndX = endX, EndY = endY });
        }

        return result;
    }

    private async Task<(Player Player, HostedMiniGame Game, List<Monster> Monsters)> BeginFightAsync()
    {
        this.SpawnMany(3);
        var definition = this.DefineCastle();
        var (player, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        await this.JoinAsync(definition, "Two").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        var monsters = Monsters(game);
        await monsters[0].MoveAsync(Middle).ConfigureAwait(false);
        return (player, game, monsters);
    }

    private async Task LeaveAsync(Player player) => await player.WarpToAsync(this.World.SecondMap.Definition.ExitGates.First(x => x.IsSpawnGate)).ConfigureAwait(false);

    private async Task TickAsync()
    {
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
        this.World.Clock.Advance(1000);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
    }

    private void SpawnMany(int count)
    {
        for (var i = 0; i < count; i++)
        {
            this.Spawn(160, SpawnTrigger.OnceAtEventStart);
        }
    }

    private Model.MiniGameDefinition DefineCastle(byte level = 1, bool hasStages = false)
    {
        var result = this.Define(MiniGameType.ChaosCastle, x => (x.GameLevel, x.MapCreationPolicy) = (level, MiniGameMapCreationPolicy.Shared));
        result.ChangeEvents.Add(new Model.MiniGameChangeEvent { Id = Guid.NewGuid(), Index = 0, Target = KillTarget.AnyObject });
        if (hasStages)
        {
            result.ChangeEvents.Add(ChangeEvent(1, 60, (23, 75, 44, 76)));
            result.ChangeEvents.Add(ChangeEvent(2, 10, (25, 77, 42, 78)));
            result.ChangeEvents.Add(ChangeEvent(3, 10, (27, 79, 40, 80)));
        }

        return result;
    }

    /// <summary>The test decides what comes. The numbers of the monsters with jewels come one after the other, each twice.</summary>
    private sealed class TestRandom : RandomSourceBase
    {
        private int _calls;

        public int Explosion { get; set; } = Calm;

        /// <summary>Both a side and the shortest push are drawn from two numbers.</summary>
        public int Half { get; set; }

        public Func<int, int, int> Distance { get; set; } = (min, _) => min;

        public List<(int Min, int Max)> Ranges { get; } = [];

        public override int NextInt(int min, int max)
        {
            this.Ranges.Add((min, max));
            return (min, max) switch
            {
                (0, 100) => this.Explosion,
                (0, 2) => this.Half,
                (1, _) => (this._calls++ / 2 * 7 % (max - min)) + min,
                _ => this.Distance(min, max),
            };
        }

        public override double NextDouble() => throw new NotSupportedException();
    }
}
