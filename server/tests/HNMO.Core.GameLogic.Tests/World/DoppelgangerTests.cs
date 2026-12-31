// <copyright file="DoppelgangerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the Doppelganger event. Its way has six areas of ten columns each, and the players stand in the third one.</summary>
[TestFixture]
internal class DoppelgangerTests : MiniGameRunTestBase
{
    private const short Walker = 534;
    private const short Attacker = 533;
    private const short IceWalker = 531;
    private const short Larva = 532;
    private const short ChestLeaver = 529;
    private const short InterimChest = 541;
    private const short FinalChest = 542;
    private const double GameTime = 10 * Minute;

    private DoppelgangerEventDefinition _event = null!;
    private TestRandom _random = null!;
    private Model.ItemDefinition _jewel = null!;

    /// <summary>Makes the settings, and a game whose chances the test decides.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpEventAsync()
    {
        this._jewel = new() { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel", Width = 1, Height = 1, Durability = 1, DropsFromMonsters = true };
        this.World.Configuration.Items.Add(this._jewel);
        this.World.Configuration.ItemDropDuration = TimeSpan.FromMinutes(1);
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.DamageReceiveDecrement)) { Id = Guid.NewGuid() });
        this._event = (DoppelgangerEventDefinition)new DoppelgangerFeaturePlugIn().CreateDefaultConfig();
        this._event.Paths.Add(new() { MapNumber = this.EventMap.Number });
        for (byte i = 0; i < 6; i++)
        {
            this._event.Paths[0].Areas.Add(new() { X1 = (byte)(9 + (i * 10)), Y1 = 49, X2 = (byte)(19 + (i * 10)), Y2 = 54 });
        }

        this._event.HerdMonsters.Add(Monster(Walker));
        (this._event.IceWalkerMinimumPosition, this._event.IceWalkerMaximumPosition) = (1, 4);
        (this._event.InterimRewardChest, this._event.FinalRewardChest) = (this.Chest(InterimChest, 1), this.Chest(FinalChest, 5));
        this._event.InterimChestMonsters.Add(Monster(ChestLeaver));
        this._event.Larva = Monster(Larva);
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, DoppelgangerFeaturePlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, DoppelgangerRewardChestPlugIn>();
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this._random = new();
        this.Game = new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock) { MiniGameRandomizer = this._random, DropRates = this.World };
        this.Game.FeaturePlugIns.GetPlugIn<DoppelgangerFeaturePlugIn>()!.Configuration = this._event;
    }

    /// <summary>RSS-13 and RSS-14: the strength depends on the highest level and the number of players. Beyond the last settings those count.</summary>
    [TestCase(120, 1, 2.5f, 15f, 3f, 3.75f)]
    [TestCase(580, 5, 7f, 180f, 21.6f, 27f)]
    [TestCase(150, 1, 2.5f, 15f, 3f, 3.75f)]
    [TestCase(151, 1, 3f, 20f, 4f, 5f)]
    [TestCase(0, 0, 1.5f, 5f, 1f, 1.25f)]
    [TestCase(1000, 9, 9f, 240f, 28.8f, 36f)]
    [TestCase(50, 2, 1.5f, 7.5f, 1.2f, 1.5f)]
    [TestCase(400, 3, 5f, 80f, 11.2f, 14f)]
    public void Strength(int level, int players, float levelFactor, float health, float damage, float defense)
        => Assert.That(DoppelgangerStrength.Find(this._event.MonsterScalings.Reverse(), level, players), Is.EqualTo(new DoppelgangerStrength(levelFactor, health, damage, defense)));

    /// <summary>Without settings the monsters stay as they are.</summary>
    [Test]
    public void StrengthWithoutSettings()
    {
        Assert.That(DoppelgangerStrength.Find([], 100, 1), Is.EqualTo(new DoppelgangerStrength(1, 1, 1, 1)));
        Assert.That(DoppelgangerStrength.Find([new() { LevelMultipliers = { 3 } }], 100, 1), Is.EqualTo(new DoppelgangerStrength(3, 1, 1, 1)));
        Assert.That(DoppelgangerStrength.Find([new() { HealthMultipliers = [1, 2, 3, 4, 5, 6, 7] }], 100, 7).Health, Is.EqualTo(5), "Nobody counts more than five players.");
        Assert.That(new DoppelgangerStrength(2, 3, 4, 5).Raise(2), Is.EqualTo(new DoppelgangerStrength(2, 6, 8, 10)));
    }

    /// <summary>RSS-15: the size of a herd by the default settings.</summary>
    [TestCase(0, 1, 1)]
    [TestCase(2.99, 1, 1)]
    [TestCase(3, 1, 2)]
    [TestCase(6, 1, 3)]
    [TestCase(6.5, 4, 6)]
    [TestCase(0, 5, 5)]
    [TestCase(0, 0, 1)]
    public void HerdSize(double minutes, int players, int expected)
        => Assert.That(DoppelgangerGame.GetHerdSize(this._event.HerdSizes, TimeSpan.FromMinutes(minutes), players), Is.EqualTo(expected));

    /// <summary>The default settings have all numbers which are known.</summary>
    [Test]
    public void DefaultSettings()
    {
        var settings = (DoppelgangerEventDefinition)new DoppelgangerFeaturePlugIn().CreateDefaultConfig();
        Assert.That((settings.PlayInfoInterval, settings.HerdInterval, settings.MaximumGoalCount, settings.AttackFirstChance), Is.EqualTo((TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), 3, 0.7)));
        Assert.That((settings.IceWalkerSpawnTime, settings.IceWalkerMissionDuration, settings.IceWalkerMinimumPosition, settings.IceWalkerMaximumPosition, settings.IceWalkerMissionFailedMultiplier), Is.EqualTo((TimeSpan.FromSeconds(355), TimeSpan.FromMinutes(1), 3, 18, 2f)));
        Assert.That((settings.InterimChestCount, settings.InterimChestDuration, settings.LarvaChance), Is.EqualTo((3, TimeSpan.FromMinutes(1), 0.6)));
        Assert.That(DoppelgangerGame.GetHerdSize([], TimeSpan.Zero, 5), Is.Zero);
        Assert.That(settings.MonsterScalings.Select(x => x.MaximumPlayerLevel), Is.EqualTo(Enumerable.Range(1, 16).Select(x => x * 50)));
        Assert.That(settings.MonsterScalings[2].HealthMultipliers, Is.EqualTo(new[] { 15f, 22.5f, 30f, 37.5f, 45f }));
        Assert.That(settings.MonsterScalings[2].LevelMultipliers, Is.EqualTo(new[] { 2.5f, 2.5f, 2.5f, 2.5f, 2.5f }));
    }

    /// <summary>The default settings have references to the monsters which are there. A bare object has none.</summary>
    [Test]
    public void DefaultMonsters()
    {
        var settings = DoppelgangerDefaults.Create(Enumerable.Range(529, 14).Where(x => x != 538).Select(x => Monster((short)x)));
        Assert.That(Numbers(settings.HerdMonsters), Is.EqualTo(new[] { 533, 534, 535, 536, 537, 539 }));
        Assert.That((Numbers(settings.AlwaysAttackingMonsters).Single(), Numbers(settings.InterimChestMonsters)), Is.EqualTo((533, new[] { 529, 530 })).Using<(int, int[])>((x, y) => x.Item1 == y.Item1 && x.Item2.SequenceEqual(y.Item2)));
        Assert.That(settings.AdditionalSpawns.Select(x => (x.SpawnTime.TotalMinutes, Numbers(x.Monsters).Single())), Is.EqualTo(new[] { (1d, 530), (4d, 530), (7d, 529) }), "538 is missing.");
        Assert.That(new[] { settings.IceWalker, settings.Larva, settings.InterimRewardChest, settings.FinalRewardChest }.Select(x => (int)x!.Number), Is.EqualTo(new[] { 531, 532, 541, 542 }));

        var bare = new DoppelgangerEventDefinition();
        Assert.That((bare.HerdMonsters.Count, bare.HerdSizes.Count, bare.MonsterScalings.Count, bare.IceWalker, bare.MaximumGoalCount), Is.EqualTo((0, 0, 0, (MonsterDefinition?)null, 3)));

        static int[] Numbers(IEnumerable<MonsterDefinition> kinds) => [.. kinds.Select(x => (int)x.Number)];
    }

    /// <summary>The lower bounds of an area don't belong to it. Monsters go to the middle, or to the first tile where they can stand.</summary>
    [Test]
    public void Area()
    {
        var area = this._event.Paths[0].Areas[0];
        Assert.That(new Point[] { new(9, 50), new(10, 49), new(10, 50), new(19, 54), new(20, 54), new(19, 55) }.Select(area.Contains), Is.EqualTo(new[] { false, false, true, true, false, false }));
        Assert.That(this.Target(area), Is.EqualTo(new Point(14, 51)));
        this.Block(14, 51);
        Assert.That(this.Target(area), Is.EqualTo(new Point(10, 50)));
        this.Block(10, 50);
        Assert.That(this.Target(area), Is.EqualTo(new Point(10, 51)));
        Assert.That(this.Target(new() { X1 = 9, Y1 = 49, X2 = 18, Y2 = 52 }), Is.EqualTo(new Point(13, 50)), "The middle is the one of the bounds.");
        this.Block(13, 51);
        this.Block(14, 52);
        Assert.That(this.Target(new() { X1 = 13, Y1 = 51, X2 = 14, Y2 = 52 }), Is.Null);
    }

    /// <summary>There is no countdown. The first herd comes at once, as strong as the players need it, and the next one after three seconds.</summary>
    [Test]
    public async Task StartAsync()
    {
        this._event.HerdMonsters[0] = Monster(Walker, (Stats.Level, 10), (Stats.MinimumPhysBaseDmg, 20), (Stats.MaximumPhysBaseDmg, 30), (Stats.DefenseBase, 40));
        var (game, all) = await this.JoinAllAsync(2).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 2).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel first 0")).ConfigureAwait(false);
        Assert.That(TakeDoppel(all[0].Views).Order(), Is.EqualTo(new[] { "doppel first 0", "doppel goal 0/3", "doppel info 600 P1@2 P2@2", "doppel Playing" }));
        var monster = Monsters(game, Walker)[0];
        Assert.That(
            new[] { Stats.Level, Stats.MaximumHealth, Stats.MinimumPhysBaseDmg, Stats.MaximumPhysBaseDmg, Stats.DefenseBase }.Select(x => monster.Attributes[x]),
            Is.EqualTo(new[] { 15f, 750f, 24f, 36f, 60f }));
        Assert.That((monster.CurrentHealth, monster.Position.X is > 9 and < 20, monster.Position.Y is > 49 and < 55), Is.EqualTo((750, true, true)));

        await this.PassAsync(1000).ConfigureAwait(false);
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
        Assert.That(Numbers(game), Has.Length.EqualTo(2));
        await all[1].Player.MoveAsync(new(45, 52)).ConfigureAwait(false);
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.UntilWaitingAsync(3000).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
        Assert.That(Numbers(game), Has.Length.EqualTo(4));
        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel info 597 P1@2 P2@3")).ConfigureAwait(false);

        // Outside of the way it's the first place.
        await all[1].Player.MoveAsync(new(45, 80)).ConfigureAwait(false);
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel info 596 P1@2 P2@0")).ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>The master level counts, too, and it's the highest one which decides.</summary>
    [Test]
    public async Task HighestLevelAsync()
    {
        var (game, all) = await this.JoinAllAsync(2).ConfigureAwait(false);
        all[1].Player.Attributes!.AddElement(new AttributeSystem.SimpleElement(400, AttributeSystem.AggregateType.AddRaw), Stats.Level);
        all[1].Player.Attributes!.AddElement(new AttributeSystem.SimpleElement(180, AttributeSystem.AggregateType.AddRaw), Stats.MasterLevel);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 2).ConfigureAwait(false);
        Assert.That(Monsters(game, Walker)[0].Attributes[Stats.MaximumHealth], Is.EqualTo(9000));
    }

    /// <summary>A monster goes from area to area. In the last one it disappears without a death. With the third one the game is lost.</summary>
    [Test]
    public async Task WalkToTheCircleAsync()
    {
        var kind = Monster(Walker);
        (kind.MoveDelay, kind.AttackDelay) = (TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1));
        this._event.HerdMonsters[0] = kind;
        this._event.HerdInterval = TimeSpan.FromSeconds(5);
        this._random.Chance = 0.7;
        var (game, all) = await this.JoinAllAsync(1).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 1).ConfigureAwait(false);
        var first = Monsters(game, Walker)[0];
        for (var i = 0; i < 600 && game.GoalCount == 0; i++)
        {
            this.World.Clock.Advance(100);
            await Task.Delay(3).ConfigureAwait(false);
        }

        await this.UntilAsync(() => game.Map.GetObject(first.Id) != first).ConfigureAwait(false);
        Assert.That((game.GoalCount, first.Position.X > 59), Is.EqualTo((1, true)));
        Assert.That(all[0].Views.Lines, Has.None.Contains(" dead by "));
        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel goal 1/3")).ConfigureAwait(false);
        var positions = all[0].Views.Lines.Where(x => x.StartsWith("doppel first", StringComparison.Ordinal)).ToList();
        Assert.That(positions.Take(5), Is.EqualTo(new[] { "doppel first 0", "doppel first 1", "doppel first 2", "doppel first 3", "doppel first 4" }));

        for (var i = 0; i < 600 && game.State == MiniGameState.Playing; i++)
        {
            this.World.Clock.Advance(100);
            await Task.Delay(3).ConfigureAwait(false);
        }

        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel MonstersReachedMagicCircle")).ConfigureAwait(false);
        Assert.That((game.State, Numbers(game).Length), Is.EqualTo((MiniGameState.Ended, 0)));
        Assert.That(TakeDoppel(all[0].Views).Where(x => !x.Contains("info", StringComparison.Ordinal)).TakeLast(3), Is.EqualTo(new[] { "doppel goal 3/3", "doppel MonstersReachedMagicCircle", "doppel Ended" }));
        Assert.That(Chests(game), Is.Empty);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Whoever attacks first looks for the nearest player. The others only hit back. Nobody follows a player.</summary>
    [Test]
    public async Task BehaviourAsync()
    {
        var (game, all) = await this.JoinAllAsync(2).ConfigureAwait(false);
        var kind = Monster(Attacker);
        (kind.AttackRange, kind.AttackDelay, kind.MoveDelay) = (3, TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        var (near, far) = (all[0].Player, all[1].Player);
        await near.MoveAsync(new(32, 52)).ConfigureAwait(false);
        await far.MoveAsync(new(28, 52)).ConfigureAwait(false);
        using var angry = await this.MakeAsync(kind, new(30, 52), game).ConfigureAwait(false);
        var arrivals = 0;
        var areas = this._event.Paths[0].Areas.ToList();
        var first = new DoppelgangerIntelligence(angry, areas, true, true, Arrive);
        await near.MoveAsync(new(31, 52)).ConfigureAwait(false);
        Assert.That(await first.ActAsync().ConfigureAwait(false), Is.EqualTo(TimeSpan.FromHours(1)));
        Assert.That((angry.IsWalking, first.Position, angry.Rotation), Is.EqualTo((false, 2, new Point(30, 52).GetDirectionTo(near.Position))));

        // Calm ones go on, until somebody hits them.
        var calm = new DoppelgangerIntelligence(angry, areas, false, true, Arrive);
        await calm.ActAsync().ConfigureAwait(false);
        Assert.That((angry.IsWalking, angry.WalkingSteps[0].To.X), Is.EqualTo((true, 44)), "It goes to the middle of the next area.");

        // It doesn't attack while it walks.
        var rotation = angry.Rotation;
        calm.RegisterHit(far);
        await calm.ActAsync().ConfigureAwait(false);
        Assert.That((angry.IsWalking, angry.Rotation), Is.EqualTo((true, rotation)));
        await angry.MoveAsync(new(30, 52)).ConfigureAwait(false);
        calm.RegisterHit(far);
        await calm.ActAsync().ConfigureAwait(false);
        Assert.That((angry.IsWalking, angry.Rotation), Is.EqualTo((false, new Point(30, 52).GetDirectionTo(far.Position))));
        await far.MoveAsync(new(26, 52)).ConfigureAwait(false);
        await calm.ActAsync().ConfigureAwait(false);
        Assert.That(angry.IsWalking, Is.True);
        await angry.MoveAsync(new(30, 52)).ConfigureAwait(false);
        await far.MoveAsync(new(28, 52)).ConfigureAwait(false);
        await calm.ActAsync().ConfigureAwait(false);
        Assert.That(angry.IsWalking, Is.True, "Whoever was out of reach is forgotten.");
        await angry.MoveAsync(new(28, 52)).ConfigureAwait(false);
        calm.RegisterHit(far);
        calm.Forget();
        await calm.ActAsync().ConfigureAwait(false);
        Assert.That(angry.IsWalking, Is.True);

        // The next area can be far away, but there are at most 16 steps at once.
        await angry.MoveAsync(new(30, 95)).ConfigureAwait(false);
        await calm.ActAsync().ConfigureAwait(false);
        Assert.That(angry.WalkingSteps, Has.Length.EqualTo(16));
        Assert.That(angry.WalkingSteps[^1].To.Y, Is.EqualTo(94));

        // The position never goes back, and one which doesn't walk stays.
        await angry.MoveAsync(new(12, 52)).ConfigureAwait(false);
        await calm.ActAsync().ConfigureAwait(false);
        Assert.That((calm.Position, angry.WalkingSteps[^1].To.X), Is.EqualTo((2, 13)));
        await angry.MoveAsync(new(12, 52)).ConfigureAwait(false);
        await new DoppelgangerIntelligence(angry, areas, true, false, Arrive).ActAsync().ConfigureAwait(false);
        Assert.That((angry.IsWalking, arrivals), Is.EqualTo((false, 0)));
        await angry.MoveAsync(new(60, 54)).ConfigureAwait(false);
        await calm.TrackAsync().ConfigureAwait(false);
        Assert.That((calm.Position, arrivals), Is.EqualTo((5, 1)));

        ValueTask Arrive()
        {
            arrivals++;
            return default;
        }
    }

    /// <summary>Stunned or asleep it does nothing, and frozen it doesn't walk. A wall protects from it.</summary>
    [Test]
    public async Task ObstaclesAsync()
    {
        var (game, all) = await this.JoinAllAsync(1).ConfigureAwait(false);
        var kind = Monster(Attacker);
        kind.AttackRange = 4;
        using var monster = await this.MakeAsync(kind, new(30, 52), game).ConfigureAwait(false);
        var intelligence = new DoppelgangerIntelligence(monster, this._event.Paths[0].Areas.ToList(), true, true, () => default);
        await all[0].Player.MoveAsync(new(60, 100)).ConfigureAwait(false);
        foreach (var (attribute, walks) in new[] { (Stats.IsStunned, false), (Stats.IsAsleep, false), (Stats.IsFrozen, false), (Stats.IsPoisoned, true) })
        {
            var element = new AttributeSystem.SimpleElement(1, AttributeSystem.AggregateType.AddRaw);
            monster.Attributes.AddElement(element, attribute);
            await intelligence.ActAsync().ConfigureAwait(false);
            Assert.That(monster.IsWalking, Is.EqualTo(walks), attribute.Designation);
            monster.Attributes.RemoveElement(element, attribute);
            await monster.MoveAsync(new(30, 52)).ConfigureAwait(false);
        }

        await all[0].Player.MoveAsync(new(33, 52)).ConfigureAwait(false);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(monster.IsWalking, Is.False);
        for (byte y = 40; y < 65; y++)
        {
            game.Map.Terrain.ApplyTerrainAttribute(32, y, (byte)TerrainAttributeType.Blocked, true);
        }

        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(monster.IsWalking, Is.False, "There is no way, either.");
        for (byte y = 60; y < 65; y++)
        {
            game.Map.Terrain.ApplyTerrainAttribute(32, y, (byte)TerrainAttributeType.Blocked, false);
        }

        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(monster.IsWalking, Is.True);
    }

    /// <summary>Which monsters of a herd attack first.</summary>
    [TestCase(Walker, 0.699, true)]
    [TestCase(Walker, 0.7, false)]
    [TestCase(Walker, 0.71, false)]
    [TestCase(Attacker, 0.99, true)]
    public async Task AttackFirstAsync(short number, double chance, bool isAngry)
    {
        var kind = Monster(number);
        (kind.AttackRange, kind.AttackDelay) = (200, TimeSpan.FromMilliseconds(700));
        this._event.HerdMonsters[0] = kind;
        this._event.HerdInterval = TimeSpan.FromHours(1);
        if (number == Attacker)
        {
            this._event.AlwaysAttackingMonsters.Add(Monster(Attacker));
        }

        this._random.Chance = chance;
        var (game, _) = await this.JoinAllAsync(1).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 1).ConfigureAwait(false);
        var monster = Monsters(game, number)[0];
        await this.PassAsync(700).ConfigureAwait(false);
        await this.UntilWaitingAsync(700).ConfigureAwait(false);
        Assert.That(monster.IsWalking, Is.Not.EqualTo(isAngry), "It acts after the time between two attacks, however slowly it walks.");
    }

    /// <summary>SMS-13: an ice walker for each player. If one is left after a minute, the next monsters are twice as strong, but not the others.</summary>
    [Test]
    public async Task IceWalkersEscapeAsync()
    {
        this._event.IceWalker = Monster(IceWalker);
        this._random.Draw = (min, max) => max - 1;
        var (game, all) = await this.JoinAllAsync(2).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.PassAsync(355_000).ConfigureAwait(false);
        await this.UntilAsync(() => Monsters(game, IceWalker).Length == 2).ConfigureAwait(false);
        await this.UntilAsync(() => all[1].Views.Lines.Contains("doppel ice 4")).ConfigureAwait(false);
        Assert.That(all[1].Views.TakeLog(), Does.Contain("GoldenCenter: " + PlayerMessage.DoppelgangerIceWalkerAppeared));
        Assert.That(Monsters(game, IceWalker).Select(x => (x.Position.X is > 49 and < 60, x.Attributes[Stats.MaximumHealth])), Has.All.EqualTo((true, 750f)));
        await KillAsync(Monsters(game, IceWalker)[0], all[0].Player).ConfigureAwait(false);

        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.UntilAsync(() => all[1].Views.Lines.Contains("doppel countdown")).ConfigureAwait(false);
        await this.UntilWaitingAsync(3000).ConfigureAwait(false);
        var before = Monsters(game, Walker);
        Assert.That(before.Select(x => x.Attributes[Stats.MaximumHealth]), Has.All.EqualTo(750));
        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.UntilAsync(() => all[1].Views.Lines.Contains("doppel no ice")).ConfigureAwait(false);
        await this.UntilAsync(() => all[1].Views.Lines.Contains("GoldenCenter: " + PlayerMessage.DoppelgangerIceWalkerEscaped)).ConfigureAwait(false);
        Assert.That(game.Map.GetObjects().OfType<Monster>().Count(x => x.IsAlive && x.Definition.Number == IceWalker), Is.Zero);
        await this.UntilWaitingAsync(3000).ConfigureAwait(false);
        var known = Monsters(game, Walker);
        await this.PassAsync(3000).ConfigureAwait(false);
        await this.UntilWaitingAsync(3000).ConfigureAwait(false);
        Assert.That(Monsters(game, Walker).Except(known).Select(x => (x.Attributes[Stats.MaximumHealth], x.Attributes[Stats.Level])), Is.Not.Empty.And.All.EqualTo((1500f, 0f)));
        Assert.That(before.Select(x => x.Attributes[Stats.MaximumHealth]), Has.All.EqualTo(750));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>All ice walkers are dead before the time is over.</summary>
    [Test]
    public async Task IceWalkersKilledAsync()
    {
        this._event.IceWalker = Monster(IceWalker);
        var (game, all) = await this.JoinAllAsync(2).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.PassAsync(355_000).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel ice 1")).ConfigureAwait(false);
        var walkers = Monsters(game, IceWalker);
        await KillAsync(walkers[0], all[0].Player).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(all[0].Views.Lines, Does.Not.Contain("doppel no ice"));
        await KillAsync(walkers[1], all[0].Player).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel no ice")).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("GoldenCenter: " + PlayerMessage.DoppelgangerIceWalkerKilled)).ConfigureAwait(false);
        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.UntilWaitingAsync(3000).ConfigureAwait(false);
        await this.PassAsync(3000).ConfigureAwait(false);
        await this.UntilWaitingAsync(3000).ConfigureAwait(false);
        Assert.That(all[0].Views.Lines, Does.Not.Contain("doppel countdown").And.Not.Contain("GoldenCenter: " + PlayerMessage.DoppelgangerIceWalkerEscaped));
        Assert.That(Monsters(game, Walker).Select(x => x.Attributes[Stats.MaximumHealth]), Has.All.EqualTo(750));
    }

    /// <summary>The additional monsters come once, one of each kind, whatever the number of players.</summary>
    [Test]
    public async Task AdditionalSpawnsAsync()
    {
        this._event.AdditionalSpawns.Add(new() { SpawnTime = TimeSpan.FromMinutes(1), Monsters = { Monster(530), Monster(538) } });
        this._event.AdditionalSpawns.Add(new() { SpawnTime = TimeSpan.FromMinutes(4), Monsters = { Monster(530) } });
        var (game, _) = await this.JoinAllAsync(2).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilAsync(() => Monsters(game, 538).Length == 1).ConfigureAwait(false);
        Assert.That((Monsters(game, 530).Length, Monsters(game, 530)[0].Position.X is > 9 and < 20), Is.EqualTo((1, true)));
        await this.PassAsync(3 * Minute).ConfigureAwait(false);
        await this.UntilAsync(() => Monsters(game, 530).Length == 2).ConfigureAwait(false);
        Assert.That(Monsters(game, 538), Has.Length.EqualTo(1));
    }

    /// <summary>One of the three chests can be opened from four tiles away. Then the others are gone. The item belongs to the player.</summary>
    [Test]
    public async Task InterimChestAsync()
    {
        this._random.Chance = 0.61;
        var (game, all) = await this.LeaveChestsAsync(1).ConfigureAwait(false);
        var (player, views) = all[0];
        var chests = Chests(game);
        Assert.That(chests.Select(x => (int)x.Definition.Number), Is.EqualTo(new[] { (int)InterimChest, InterimChest, InterimChest }));
        await chests[0].TakeHitAsync(new(new(100_000, 0, 0)), player).ConfigureAwait(false);
        Assert.That(chests[0].IsAlive, Is.True);
        await player.MoveAsync(new((byte)(chests[0].Position.X + 5), chests[0].Position.Y)).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, chests[0]).ConfigureAwait(false);
        Assert.That(Chests(game), Has.Length.EqualTo(3));
        await player.MoveAsync(new((byte)(chests[0].Position.X + 4), chests[0].Position.Y)).ConfigureAwait(false);
        views.TakeLog();
        await new TalkNpcAction().TalkToNpcAsync(player, chests[0]).ConfigureAwait(false);
        Assert.That((Chests(game).Single(), player.PlayerState.CurrentState), Is.EqualTo((chests[0], PlayerState.EnteredWorld)));
        await this.UntilAsync(() => views.Lines.Any(x => x.Contains(" dead by ", StringComparison.Ordinal))).ConfigureAwait(false);
        Assert.That((this.World.Logger.Errors.Count(), Monsters(game, Larva).Length), Is.EqualTo((0, 0)));
        var drop = game.Map.GetObjects().OfType<DroppedItem>().Single();
        Assert.That((drop.Item.Definition, drop.Position.EuclideanDistanceTo(chests[0].Position) < 2, Monsters(game, Larva).Length), Is.EqualTo(((ItemDefinition)this._jewel, true, 0)));
        Assert.That(await game.TryOpenChestAsync(player, chests[0]).ConfigureAwait(false), Is.False);
        Assert.That(await game.TryOpenChestAsync(player, chests[1]).ConfigureAwait(false), Is.False);
        await this.PassAsync(2000).ConfigureAwait(false);
        await this.UntilAsync(() => Chests(game).Length == 0).ConfigureAwait(false);
        await this.PassAsync(58_000).ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Instead of items there can be larvae, one for each player of the beginning.</summary>
    [Test]
    public async Task LarvaeAsync()
    {
        this._random.Chance = 0.599;
        var (game, all) = await this.LeaveChestsAsync(2).ConfigureAwait(false);
        await all[1].Player.DisconnectAsync().ConfigureAwait(false);
        var chest = Chests(game)[1];
        await all[0].Player.MoveAsync(chest.Position).ConfigureAwait(false);
        this._event.Larva!.AttackDelay = TimeSpan.FromMilliseconds(700);
        this._event.Larva.AttackRange = 6;
        Assert.That(await game.TryOpenChestAsync(all[0].Player, chest).ConfigureAwait(false), Is.True);
        var places = Monsters(game, Larva).Select(x => x.Position).ToList();
        Assert.That(places.Select(x => x.EuclideanDistanceTo(chest.Position)), Has.All.LessThan(3));
        await this.PassAsync(700).ConfigureAwait(false);
        await this.UntilWaitingAsync(700).ConfigureAwait(false);
        Assert.That(Monsters(game, Larva).All(x => !x.IsWalking && x.Rotation == x.Position.GetDirectionTo(all[0].Player.Position)), Is.True, "They stand, and attack whoever is near.");
        await all[0].Player.MoveAsync(new(100, 100)).ConfigureAwait(false);
        await this.PassAsync(700).ConfigureAwait(false);
        await this.UntilWaitingAsync(700).ConfigureAwait(false);
        Assert.That(Monsters(game, Larva).Select(x => x.Position), Is.EqualTo(places), "They follow nobody.");
        Assert.That((Monsters(game, Larva).Length, game.Map.GetObjects().OfType<DroppedItem>().Count()), Is.EqualTo((2, 0)));
        Assert.That(Monsters(game, Larva).Select(x => x.Attributes[Stats.MaximumHealth]), Has.All.EqualTo(750));
    }

    /// <summary>Chests which nobody opens disappear after a minute.</summary>
    [Test]
    public async Task ForgottenChestsAsync()
    {
        var (game, all) = await this.LeaveChestsAsync(1).ConfigureAwait(false);
        var chest = Chests(game)[0];
        await this.UntilWaitingAsync(60_000).ConfigureAwait(false);
        this.World.Clock.Advance(59_999);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(Chests(game), Has.Length.EqualTo(3));
        this.World.Clock.Advance(1);
        await this.UntilAsync(() => Chests(game).Length == 0).ConfigureAwait(false);
        await all[0].Player.MoveAsync(chest.Position).ConfigureAwait(false);
        Assert.That(await game.TryOpenChestAsync(all[0].Player, chest).ConfigureAwait(false), Is.False);
    }

    /// <summary>At the end there is one more chest with five draws. It's for the party of whoever opens it, and never has larvae.</summary>
    [Test]
    public async Task SuccessAsync()
    {
        this._random.Chance = 0;
        var (game, all) = await this.JoinAllAsync(2).ConfigureAwait(false);
        Assert.That(this.Game.PartyManager.CreateParty(all[0].Player, all[1].Player), Is.Not.Null);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.PassAsync(GameTime).ConfigureAwait(false);
        await this.UntilAsync(() => Chests(game).Length == 1).ConfigureAwait(false);
        foreach (var (_, views) in all)
        {
            await this.UntilAsync(() => views.Lines.Contains("doppel Success")).ConfigureAwait(false);
            Assert.That(TakeDoppel(views).TakeLast(2), Is.EqualTo(new[] { "doppel Success", "doppel Ended" }));
        }

        var chest = Chests(game).Single();
        Assert.That((chest.Definition.Number, chest.Position.EuclideanDistanceTo(all[0].Player.Position) < 3, Numbers(game).Length), Is.EqualTo((FinalChest, true, 1)));
        await all[1].Player.MoveAsync(chest.Position).ConfigureAwait(false);
        Assert.That(await game.TryOpenChestAsync(all[1].Player, chest).ConfigureAwait(false), Is.True);
        Assert.That(await game.TryOpenChestAsync(all[0].Player, chest).ConfigureAwait(false), Is.False);
        var drops = game.Map.GetObjects().OfType<DroppedItem>().ToList();
        Assert.That((drops.Count, drops.TrueForAll(x => x.Owners!.Count == 2)), Is.EqualTo((5, true)));
        await this.PassAsync(2000).ConfigureAwait(false);
        await this.UntilAsync(() => Chests(game).Length == 0).ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Whoever dies or leaves has failed, and is told so once. The others go on.</summary>
    [Test]
    public async Task FailAsync()
    {
        var (game, all) = await this.JoinAllAsync(3).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await all[0].Player.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), Monsters(game, Walker).FirstOrDefault() ?? (ICombatant)all[2].Player).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel Failed")).ConfigureAwait(false);
        await all[1].Player.WarpToAsync(this.World.SecondMap.Definition.ExitGates.Single()).ConfigureAwait(false);
        await this.UntilAsync(() => all[1].Views.Lines.Contains("doppel Failed")).ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.UntilAsync(() => all[2].Views.Lines.Contains("doppel info 599 P3@2")).ConfigureAwait(false);
        this.World.Clock.Advance(GameTime - 1000);
        await this.UntilAsync(() => all[2].Views.Lines.Contains("doppel Success")).ConfigureAwait(false);
        await this.UntilAsync(() => Chests(game).Length == 1).ConfigureAwait(false);
        Assert.That(Chests(game)[0].Position.EuclideanDistanceTo(all[2].Player.Position), Is.LessThan(3));
        Assert.That(all.Take(2).Select(x => x.Views.Lines.Count(y => y is "doppel Failed" or "doppel Success" or "doppel Ended")), Is.EqualTo(new[] { 1, 1 }));
    }

    /// <summary>Whoever comes back sees again how it stands. But it has failed: it isn't shown on the way, and there is neither a result nor the end for it.</summary>
    [Test]
    public async Task RejoinAsync()
    {
        var (game, all) = await this.JoinAllAsync(2).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        var character = all[1].Player.SelectedCharacter!;
        await all[1].Player.DisconnectAsync().ConfigureAwait(false);
        var views = new PlayerViews();
        var player = new Player(this.Game, views);
        views.Player = player;
        this.Game.TryAddPlayer(player);
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await player.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "login" };
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMiniGame, Is.SameAs(game));
        await this.UntilAsync(() => views.Lines.Contains("doppel goal 0/3")).ConfigureAwait(false);
        Assert.That(views.Lines, Does.Contain("doppel Playing"));
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel info 599 P1@2")).ConfigureAwait(false);
        this.World.Clock.Advance(GameTime - 1000);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel Ended")).ConfigureAwait(false);
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        Assert.That(player.CurrentMiniGame, Is.SameAs(game));
        Assert.That(views.Lines, Does.Not.Contain("doppel Success").And.Not.Contain("doppel Ended").And.Not.Contain("doppel Failed"));
    }

    /// <summary>The rates of the map, the events and the server count for the contents of a chest. Its money isn't dropped.</summary>
    /// <param name="rate">The rate of the server.</param>
    /// <param name="chance">What the random source gives.</param>
    /// <param name="expected">The number of items.</param>
    [TestCase(1, 0.61, 1)]
    [TestCase(1.15, 0.7, 1)] // Guaranteed (Chance = 1) chest drops come exactly once at every rate.
    [TestCase(1.35, 0.61, 1)] // Guaranteed (Chance = 1) chest drops come exactly once at every rate.
    [TestCase(0.35, 0.7, 1)]
    [TestCase(0.35, 0.71, 1)] // Item 11: rate < 1 never removes guaranteed (Chance = 1) chest drops.
    public async Task RatesAsync(double rate, double chance, int expected)
    {
        // The larger one of the event and the happy hour counts, so the whole is twice the rate of the server.
        this.World.Rates = rate is 1 ? new() : new() { MapItems = 0.5, BonusItems = 4, HappyHourItems = 3, ServerItems = rate };
        this._random.Chance = chance;
        var kind = (Model.MonsterDefinition)this._event.InterimRewardChest!;
        kind.NumberOfMaximumItemDrops = 2;
        kind.DropItemGroups.Add(new Model.DropItemGroup { Id = Guid.NewGuid(), Chance = 1, ItemType = SpecialItemType.Money });
        var (game, all) = await this.LeaveChestsAsync(1).ConfigureAwait(false);
        var chest = Chests(game)[0];
        await all[0].Player.MoveAsync(chest.Position).ConfigureAwait(false);
        Assert.That(await game.TryOpenChestAsync(all[0].Player, chest).ConfigureAwait(false), Is.True);
        Assert.That((game.Map.GetObjects().OfType<DroppedItem>().Count(), game.Map.GetObjects().OfType<DroppedMoney>().Count()), Is.EqualTo((expected, 0)));
    }

    /// <summary>What is switched off doesn't appear. The game goes on.</summary>
    [Test]
    public async Task SwitchedOffAsync()
    {
        (this._event.IceWalker, this._event.FinalRewardChest!.IsActive) = (Monster(IceWalker), false);
        this._event.IceWalker.IsActive = false;
        var (game, all) = await this.JoinAllAsync(1).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        this.World.Clock.Advance(GameTime);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel Ended")).ConfigureAwait(false);
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        Assert.That((Chests(game).Length, all[0].Views.Lines.Count(x => x.StartsWith("doppel ice", StringComparison.Ordinal))), Is.EqualTo((0, 0)));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Where two areas overlap, a player has the lower place.</summary>
    [Test]
    public async Task OverlappingAreasAsync()
    {
        this._event.Paths[0].Areas[1].X2 = 45;
        var (game, all) = await this.JoinAllAsync(1).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("doppel info 600 P1@1")).ConfigureAwait(false);
    }

    /// <summary>Without a way there are no monsters, and it's logged.</summary>
    [Test]
    public async Task WithoutPathAsync()
    {
        this._event.Paths.Clear();
        var (game, _) = await this.JoinAllAsync(1).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.UntilAsync(() => this.World.Logger.Errors.Any()).ConfigureAwait(false);
        Assert.That(Numbers(game), Is.Empty);
    }

    private static Model.MonsterDefinition Monster(short number, params (AttributeSystem.AttributeDefinition Attribute, float Value)[] values)
    {
        var result = Npc(number, values);
        (result.ObjectKind, result.MoveDelay, result.AttackDelay) = (NpcObjectKind.Monster, TimeSpan.FromHours(2), TimeSpan.FromHours(2));
        return result;
    }

    private static Monster[] Monsters(DoppelgangerGame game, short number) => [.. game.Map.GetObjects().OfType<Monster>().Where(x => x.Definition.Number == number)];

    private static DoppelgangerChest[] Chests(DoppelgangerGame game) => [.. game.Map.GetObjects().OfType<DoppelgangerChest>()];

    private static string[] TakeDoppel(PlayerViews views) => [.. views.TakeLog().Where(x => x.StartsWith("doppel", StringComparison.Ordinal))];

    private Point? Target(DoppelgangerPathArea area) => area.GetTarget(new GameMapTerrain(this.EventMap.TerrainData));

    private void Block(int x, int y) => this.EventMap.TerrainData![3 + (y * 256) + x] = (byte)TerrainAttributeType.Blocked;

    private async Task<Monster> MakeAsync(MonsterDefinition kind, Point place, DoppelgangerGame game)
    {
        var area = new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = kind, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y };
        var result = new Monster(area, kind, game.Map, RealmKind.SeasonSix, null, this.World.Clock);
        await result.SpawnAsync().ConfigureAwait(false);
        return result;
    }

    private Model.MonsterDefinition Chest(short number, int count)
    {
        var result = Npc(number);
        (result.ObjectKind, result.NumberOfMaximumItemDrops) = (NpcObjectKind.PassiveNpc, count);
        result.DropItemGroups.Add(new Model.DropItemGroup { Id = Guid.NewGuid(), Chance = 0.9, PossibleItems = { this._jewel } });
        if (count == 1)
        {
            result.DropItemGroups.Single().Chance = 1;
        }

        return result;
    }

    private async Task BeginAsync(DoppelgangerGame game)
    {
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilWaitingAsync(GameTime).ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
    }

    private async Task<(DoppelgangerGame Game, List<(Player Player, PlayerViews Views)> Players)> LeaveChestsAsync(int count)
    {
        this._event.HerdMonsters.Clear();
        this._event.AdditionalSpawns.Add(new() { SpawnTime = TimeSpan.FromMinutes(1), Monsters = { this._event.InterimChestMonsters[0] } });
        var (game, all) = await this.JoinAllAsync(count).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilAsync(() => Monsters(game, ChestLeaver).Length == 1).ConfigureAwait(false);
        await KillAsync(Monsters(game, ChestLeaver)[0], all[0].Player).ConfigureAwait(false);
        await this.UntilAsync(() => Chests(game).Length == 3).ConfigureAwait(false);
        return (game, all);
    }

    private async Task<(DoppelgangerGame Game, List<(Player Player, PlayerViews Views)> Players)> JoinAllAsync(int count)
    {
        var definition = this.Define(MiniGameType.Doppelganger, x =>
        {
            (x.MapCreationPolicy, x.GameDuration) = (MiniGameMapCreationPolicy.Shared, TimeSpan.FromMinutes(10));
            (x.Entrance!.X1, x.Entrance.X2, x.Entrance.Y1, x.Entrance.Y2) = (35, 35, 52, 52);
        });
        var players = new List<(Player, PlayerViews)>();
        HostedMiniGame? game = null;
        for (var i = 1; i <= count; i++)
        {
            (var player, var views, game) = await this.JoinAsync(definition, $"P{i}").ConfigureAwait(false);
            players.Add((player, views));
        }

        return ((DoppelgangerGame)game!, players);
    }

    private sealed class TestRandom : RandomSourceBase
    {
        public Func<int, int, int> Draw { get; set; } = (min, _) => min;

        public double Chance { get; set; } = 0.5;

        public override int NextInt(int min, int max) => this.Draw(min, max);

        public override double NextDouble() => this.Chance;
    }
}
