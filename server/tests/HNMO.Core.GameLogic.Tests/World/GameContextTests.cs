// <copyright file="GameContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.CharacterCreated;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests a running game.</summary>
[TestFixture]
internal class GameContextTests : GameContextTestBase
{
    /// <summary>A map is made once, also if several need it at the same time, and all wait for its monsters.</summary>
    [Test]
    public async Task MapIsMadeOnceAsync()
    {
        var gate = new TaskCompletionSource();
        var maps = new Maps { Work = _ => new(gate.Task) };
        await using var game = this.Create(maps);
        var definition = this.World.FirstMap.Definition;
        var requests = Enumerable.Range(0, 5).Select(_ => game.GetMapAsync(definition).AsTask()).ToList();
        Assert.That((requests.Exists(x => x.IsCompleted), game.Maps.Count), Is.EqualTo((false, 0)));
        gate.SetResult();
        var results = await Task.WhenAll(requests).WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(results.Distinct().Single(), Is.SameAs(game.Maps.Single()));
        Assert.That((maps.Count, results[0]!.Definition), Is.EqualTo((1, definition)));
    }

    /// <summary>Two maps with the same number can differ by their discriminator. A map which is switched off isn't there.</summary>
    [Test]
    public async Task DifferentMapsAsync()
    {
        var first = await this.Game.GetMapAsync(Map(5)).ConfigureAwait(false);
        var second = await this.Game.GetMapAsync(Map(5, 1)).ConfigureAwait(false);
        var off = Map(6);
        off.IsActive = false;
        Assert.That(await this.Game.GetMapAsync(off).ConfigureAwait(false), Is.Null);
        Assert.That((first, second), Is.Not.EqualTo((second, first)));
        Assert.That(await this.Game.GetMapAsync(Map(5)).ConfigureAwait(false), Is.SameAs(first));
        Assert.That(this.Game.Maps, Is.EquivalentTo(new[] { first, second }));
    }

    /// <summary>If a map can't be made, that's logged, and the next one tries again.</summary>
    [Test]
    public async Task MapFailsAsync()
    {
        var maps = new Maps { Work = _ => throw new InvalidOperationException("Test") };
        await using var game = this.Create(maps);
        Assert.That(await game.GetMapAsync(Map(5)).ConfigureAwait(false), Is.Null);
        Assert.That((this.World.Logger.Errors.Single()?.Message, game.Maps.Count), Is.EqualTo(("Test", 0)));
        maps.Work = _ => default;
        Assert.That(await game.GetMapAsync(Map(5)).ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>At the start the log names what new characters can't get. Plug-ins which are switched off or find their kind say nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingKindsForNewCharactersAsync()
    {
        var plugIns = this.World.PlugInManager;
        plugIns.RegisterPlugInAtPlugInPoint<ICharacterCreatedPlugIn>(new AddLanceForSummoner());
        plugIns.RegisterPlugInAtPlugInPoint<ICharacterCreatedPlugIn>(new AddForceForDarkLord());
        plugIns.RegisterPlugInAtPlugInPoint<ICharacterCreatedPlugIn>(new AddManaRaysForMagicGladiator());
        plugIns.RegisterPlugInAtPlugInPoint<ICharacterCreatedPlugIn>(new AddSmallAxeForDarkKnight());
        plugIns.RegisterPlugInAtPlugInPoint<ICharacterCreatedPlugIn>(new AddShortBowForFairyElf());
        plugIns.DeactivatePlugIn<AddManaRaysForMagicGladiator>();
        this.World.Configuration.Skills.Add(new Model.Skill { Id = Guid.NewGuid(), Number = 60 });
        this.World.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 1, Number = 0 });
        this.World.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 4, Number = 1 });
        this.World.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 5, Number = 1 });
        this.World.Logger.Messages.Clear();
        await using var game = this.Create();
        Assert.That(this.World.Logger.Messages, Is.EquivalentTo(new[]
        {
            "AddLanceForSummoner: the configuration has no skill 45, new characters don't get it.",
            "AddShortBowForFairyElf: the configuration has no item 4/0, new characters don't get it.",
        }));
    }

    /// <summary>After the end there are neither new maps nor new players, and monsters of a map which was made meanwhile end too.</summary>
    [Test]
    public async Task EndsWhileMapIsMadeAsync()
    {
        var gate = new TaskCompletionSource();
        Monster? monster = null;
        var maps = new Maps
        {
            Work = async map =>
            {
                monster = new(new Model.MonsterSpawnArea { X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }, Npc(1), map, RealmKind.SeasonSix, clock: this.World.Clock);
                await monster.SpawnAsync().ConfigureAwait(false);
                await gate.Task.ConfigureAwait(false);
            },
        };
        var game = this.Create(maps);
        var request = game.GetMapAsync(Map(5)).AsTask();
        var end = game.DisposeAsync().AsTask();
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That((monster!.IsAlive, end.IsCompleted), Is.EqualTo((true, false)));
        gate.SetResult();
        await end.WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(monster.IsAlive, Is.False);
        Assert.That(await request.WaitAsync(Limit).ConfigureAwait(false), Is.Null);
        Assert.That(await game.GetMapAsync(Map(6)).ConfigureAwait(false), Is.Null);
        Assert.That(game.TryAddPlayer(new Player(game, new PlayerViews())), Is.False);
    }

    /// <summary>Everybody comes who is always there, as what it is.</summary>
    [Test]
    public async Task MonstersComeAsync()
    {
        var definition = Map(5);
        void Add(NpcObjectKind kind, short quantity = 1, SpawnTrigger trigger = SpawnTrigger.Automatic, bool isActive = true, string? intelligence = null)
        {
            var npc = Npc((short)definition.MonsterSpawns.Count);
            (npc.ObjectKind, npc.IsActive, npc.IntelligenceTypeName) = (kind, isActive, intelligence);
            definition.MonsterSpawns.Add(new Model.MonsterSpawnArea
            {
                Id = Guid.NewGuid(), MonsterDefinition = npc, X1 = 60, Y1 = 60, X2 = 90, Y2 = 90, Quantity = quantity, SpawnTrigger = trigger, Direction = Direction.North,
            });
        }

        Add(NpcObjectKind.Monster, 3);
        Add(NpcObjectKind.PassiveNpc);
        Add(NpcObjectKind.Guard);
        Add(NpcObjectKind.Trap);
        Add(NpcObjectKind.Gate);
        Add(NpcObjectKind.Statue);
        Add(NpcObjectKind.Destructible);
        Add(NpcObjectKind.Monster, isActive: false);
        Add(NpcObjectKind.Monster, trigger: SpawnTrigger.OnceAtEventStart);
        Add(NpcObjectKind.Monster, quantity: 0);
        definition.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), Quantity = 1 });
        var map = await this.Game.GetMapAsync(definition).ConfigureAwait(false);
        var npcs = map!.GetObjects().OfType<NonPlayerCharacter>().OrderBy(x => x.Definition.Number).ToList();
        Assert.That(npcs.Select(x => (x.Definition.Number, x.GetType())), Is.EqualTo(new (short, Type)[]
        {
            (0, typeof(Monster)), (0, typeof(Monster)), (0, typeof(Monster)), (1, typeof(NonPlayerCharacter)), (2, typeof(Monster)), (3, typeof(Trap)),
            (4, typeof(Destructible)), (5, typeof(Destructible)), (6, typeof(Destructible)),
        }));
        Assert.That(npcs.Select(x => (x.Position.X is >= 60 and <= 90, x.Rotation, x.CurrentMap == map)), Is.All.EqualTo((true, Direction.North, true)));
        Assert.That(npcs.OfType<AttackableNpcBase>().Select(x => x is { IsAlive: true, Rewards: not null, Drops: not null }), Is.All.True);
        Assert.That(this.World.Logger.Errors, Is.Empty);
        await this.Game.DisposeAsync().ConfigureAwait(false);
        Assert.That(npcs.OfType<AttackableNpcBase>().Select(x => x.IsAlive), Is.All.False);
    }

    /// <summary>Each kind uses the clock of the game and the random source of its map maker, and stands anywhere in its area.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="delays">The number of times which run for it from the begin.</param>
    /// <param name="draws">Whether its place is drawn.</param>
    [TestCase(NpcObjectKind.Monster, 1, true)]
    [TestCase(NpcObjectKind.Trap, 1, false)]
    [TestCase(NpcObjectKind.PassiveNpc, 0, true)]
    [TestCase(NpcObjectKind.Destructible, 0, true)]
    public async Task ClockAndRandomAsync(NpcObjectKind kind, int delays, bool draws)
    {
        const string FirstDelayOfTrap = "int 0..1000";
        var random = new RecordingRandomSource(1);
        await using var game = this.Create();
        var maps = new MapInitializer(game, random: random);
        var definition = Map(5);
        var npc = Npc(1);
        npc.ObjectKind = kind;
        definition.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npc, X1 = 60, X2 = 90, Y1 = 60, Y2 = 90, Quantity = 1 });
        var map = maps.CreateMap(definition);
        await maps.InitializeAsync(map).ConfigureAwait(false);
        Assert.That((this.World.Clock.RunningDelays, random.Draws.Any(x => x != FirstDelayOfTrap)), Is.EqualTo((delays, draws)));
        if (map.GetObjects().Single() is AttackableNpcBase attackable)
        {
            var before = this.World.Clock.RunningDelays;
            await attackable.TakeHitAsync(new(new HitInfo(5000, 0, DamageAttributes.Undefined)), TestCombatant.Player()).ConfigureAwait(false);
            Assert.That(() => (attackable.IsAlive, this.World.Clock.RunningDelays >= Math.Max(1, before)), Is.EqualTo((false, true)).After(2000, 5));
        }

        map.GetObjects().OfType<IDisposable>().ToList().ForEach(x => x.Dispose());
    }

    /// <summary>The map maker is told whether everybody who hurt a monster gets a part of the experience.</summary>
    /// <param name="isShared">Whether that's so.</param>
    [Test]
    public async Task SharedExperienceAsync([Values] bool isShared)
    {
        await using var game = this.Create();
        var (first, second) = (await this.EnterAsync().ConfigureAwait(false), await this.EnterAsync().ConfigureAwait(false));
        var maps = new MapInitializer(this.Game, isShared);
        var definition = Map(5);
        definition.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = Npc(1, (Stats.Level, 50)), X1 = 60, X2 = 60, Y1 = 60, Y2 = 60, Quantity = 1 });
        var map = maps.CreateMap(definition);
        await maps.InitializeAsync(map).ConfigureAwait(false);
        var monster = map.GetObjects().OfType<Monster>().Single();
        this.World.Configuration.ExperienceRate = 1;
        first.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.ExperienceRate);
        second.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.ExperienceRate);
        await monster.TakeHitAsync(new(new HitInfo(60, 0, DamageAttributes.Undefined)), first).ConfigureAwait(false);
        await monster.TakeHitAsync(new(new HitInfo(60, 0, DamageAttributes.Undefined)), second).ConfigureAwait(false);
        Assert.That(() => second.SelectedCharacter!.Experience, Is.GreaterThan(0).After(2000, 5));
        Assert.That(first.SelectedCharacter!.Experience > 0, Is.EqualTo(isShared));
        monster.Dispose();
    }

    /// <summary>A soccer ball only comes for a match.</summary>
    /// <param name="type">The kind of ground; <c>null</c> without one.</param>
    /// <param name="isField">Whether it's a map for soccer.</param>
    [TestCase(null, false)]
    [TestCase(BattleType.Normal, false)]
    [TestCase(BattleType.Soccer, true)]
    public async Task SoccerAsync(BattleType? type, bool isField)
    {
        var definition = Map(5);
        definition.BattleZone = type is { } known ? new Model.BattleZoneDefinition { Id = Guid.NewGuid(), Type = known } : null;
        foreach (var kind in new[] { NpcObjectKind.SoccerBall, NpcObjectKind.Monster })
        {
            var npc = Npc((short)kind);
            npc.ObjectKind = kind;
            definition.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npc, X1 = 60, X2 = 60, Y1 = 60, Y2 = 60, Quantity = 1 });
        }

        var map = await this.Game.GetMapAsync(definition).ConfigureAwait(false);
        Assert.That((map!.GetObjects().Count, map is SoccerGameMap), Is.EqualTo((1, isField)));
    }

    /// <summary>One monster which can't be made doesn't stop the others.</summary>
    [Test]
    public async Task OneMonsterFailsAsync()
    {
        var definition = Map(5);
        foreach (var npc in new[] { new BrokenDefinition { Id = Guid.NewGuid(), Number = 1, ObjectKind = NpcObjectKind.Monster }, Npc(2) })
        {
            definition.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npc, X1 = 60, X2 = 60, Y1 = 60, Y2 = 60, Quantity = 1 });
        }

        var map = await this.Game.GetMapAsync(definition).ConfigureAwait(false);
        Assert.That(map!.GetObjects().Count, Is.EqualTo(1));
        Assert.That(this.World.Logger.Errors.Count, Is.EqualTo(1));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>An event doesn't count a monster which has no health, because it never comes.</summary>
    /// <param name="hasHealth">Whether it has health.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task MonsterOfEventAsync(bool hasHealth)
    {
        var npc = Npc(2);
        npc.ObjectKind = NpcObjectKind.Monster;
        if (!hasHealth)
        {
            npc.Attributes.Clear();
        }

        var map = await this.Game.GetMapAsync(Map(5)).ConfigureAwait(false);
        var prepared = 0;
        await this.Game.MapInitializer.InitializeMonsterAsync(map!, new Model.MonsterSpawnArea { MonsterDefinition = npc, X1 = 60, X2 = 60, Y1 = 60, Y2 = 60, Quantity = 1 }, null!, null, _ => prepared++).ConfigureAwait(false);
        Assert.That((map!.GetObjects().Count, prepared, this.World.Logger.Errors.Count), Is.EqualTo(hasHealth ? (1, 1, 0) : (0, 0, 1)));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>A guard hunts outlaws. The stored behaviour decides, or else the kind. An unknown one is logged.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="intelligence">The stored behaviour.</param>
    /// <param name="attacksOutlawOnly">Whether it's a guard.</param>
    /// <param name="logs">The number of log entries.</param>
    [TestCase(NpcObjectKind.Monster, null, false, 0)]
    [TestCase(NpcObjectKind.Guard, null, true, 0)]
    [TestCase(NpcObjectKind.Guard, "", true, 0)]
    [TestCase(NpcObjectKind.Monster, "HNMO.GameLogic.NPC.GuardIntelligence", true, 0)]
    [TestCase(NpcObjectKind.Monster, "HNMO.GameLogic.NPC.GuardIntelligence, HNMO.GameLogic", true, 0)]
    [TestCase(NpcObjectKind.Guard, "HNMO.GameLogic.NPC.BasicMonsterIntelligence", false, 0)]
    [TestCase(NpcObjectKind.Guard, "Something", true, 1)]
    [TestCase(NpcObjectKind.Monster, "Something", false, 1)]
    [TestCase(NpcObjectKind.Trap, null, false, 0)]
    [TestCase(NpcObjectKind.Trap, "Something", false, 1)]
    [TestCase(NpcObjectKind.Trap, "HNMO.GameLogic.NPC.AreaTrapIntelligence", false, 0)]
    [TestCase(NpcObjectKind.Trap, "HNMO.GameLogic.NPC.RandomAttackInRangeTrapIntelligence", false, 0)]
    [TestCase(NpcObjectKind.Trap, "HNMO.GameLogic.NPC.AttackAreaWhenPressedTrapIntelligence", false, 0)]
    [TestCase(NpcObjectKind.Trap, "HNMO.GameLogic.NPC.AttackSingleWhenPressedTrapIntelligence", false, 0)]
    [TestCase(NpcObjectKind.Trap, "HNMO.GameLogic.NPC.AttackAreaTargetInDirectionTrapIntelligence", false, 0)]
    public async Task BehaviourAsync(NpcObjectKind kind, string? intelligence, bool attacksOutlawOnly, int logs)
    {
        var definition = Map(5);
        var npc = Npc(1, (Stats.AttackRatePvm, 1000), (Stats.MinimumPhysBaseDmg, 5), (Stats.MaximumPhysBaseDmg, 5));
        (npc.ObjectKind, npc.IntelligenceTypeName, npc.ViewRange, npc.AttackRange) = (kind, intelligence, 5, 3);
        (npc.MoveDelay, npc.AttackDelay) = (TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(1000));
        definition.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npc, X1 = 60, X2 = 60, Y1 = 60, Y2 = 60, Direction = new Point(60, 60).GetDirectionTo(new Point(61, 60)), Quantity = 1 });
        var map = await this.Game.GetMapAsync(definition).ConfigureAwait(false);
        var target = new TestTarget((byte)(intelligence?.Contains("WhenPressed", StringComparison.Ordinal) is true ? 60 : 61), 60) { CurrentMap = map };
        await map!.AddAsync(target).ConfigureAwait(false);
        await this.PassAsync(4000).ConfigureAwait(false);
        Assert.That((target.Hits.IsEmpty, this.World.Logger.Errors.Count), Is.EqualTo((attacksOutlawOnly, logs)));
        target.IsOutlaw = true;
        await this.PassAsync(4000).ConfigureAwait(false);
        Assert.That(target.Hits, Is.Not.Empty);
    }

    /// <summary>Each stored behaviour of a trap is another one.</summary>
    /// <param name="intelligence">The stored behaviour.</param>
    /// <param name="before">Whether the target in front of the trap, and the one behind it, are hit while nobody stands on it.</param>
    /// <param name="after">The same when somebody stands on it, and whether that one is hit.</param>
    [TestCase(null, "True True", "True True True")]
    [TestCase("RandomAttackInRangeTrapIntelligence", "True False", "True False False")]
    [TestCase("AttackAreaWhenPressedTrapIntelligence", "False False", "True True True")]
    [TestCase("AttackSingleWhenPressedTrapIntelligence", "False False", "False False True")]
    [TestCase("AttackAreaTargetInDirectionTrapIntelligence", "True False", "True False False")]
    public async Task TrapBehaviourAsync(string? intelligence, string before, string after)
    {
        var definition = Map(5);
        var npc = Npc(1, (Stats.AttackRatePvm, 1000), (Stats.MinimumPhysBaseDmg, 5), (Stats.MaximumPhysBaseDmg, 5));
        (npc.ObjectKind, npc.IntelligenceTypeName, npc.ViewRange, npc.AttackRange) = (NpcObjectKind.Trap, intelligence is null ? null : "HNMO.GameLogic.NPC." + intelligence, 5, 3);
        npc.AttackDelay = TimeSpan.FromMilliseconds(1000);
        definition.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npc, X1 = 60, X2 = 60, Y1 = 60, Y2 = 60, Direction = new Point(60, 60).GetDirectionTo(new Point(61, 60)), Quantity = 1 });
        var map = await this.Game.GetMapAsync(definition).ConfigureAwait(false);
        var targets = new List<TestTarget> { new(61, 60) { CurrentMap = map }, new(58, 60) { CurrentMap = map } };
        foreach (var target in targets)
        {
            await map!.AddAsync(target).ConfigureAwait(false);
        }

        Assert.That(await GetHitsAsync().ConfigureAwait(false), Is.EqualTo(before));
        targets.Add(new(60, 60) { CurrentMap = map });
        await map!.AddAsync(targets[^1]).ConfigureAwait(false);
        Assert.That(await GetHitsAsync().ConfigureAwait(false), Is.EqualTo(after));

        async Task<string> GetHitsAsync()
        {
            targets.ForEach(x => x.Hits.Clear());
            await this.PassAsync(4000).ConfigureAwait(false);
            return string.Join(' ', targets.Select(x => !x.Hits.IsEmpty));
        }
    }

    /// <summary>Plug-ins hear of everything which comes and goes.</summary>
    [Test]
    public async Task MapPlugInsAsync()
    {
        var plugIn = new MapPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectRemovedFromMapPlugIn>(plugIn);
        var map = await this.Game.GetMapAsync(Map(5)).ConfigureAwait(false);
        var target = new TestTarget(61, 60) { CurrentMap = map };
        await map!.AddAsync(target).ConfigureAwait(false);
        await map.RemoveAsync(target).ConfigureAwait(false);
        Assert.That(plugIn.Log, Is.EqualTo(new (string, GameMap, ILocateable)[] { ("+", map, target), ("-", map, target) }));
    }

    /// <summary>Players are found by their names as long as they are in the game.</summary>
    [Test]
    public async Task PlayersAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        Assert.That(this.Game.TryAddPlayer(player), Is.False);
        Assert.That((this.Game.PlayerCount, (await this.Game.GetPlayersAsync().ConfigureAwait(false)).Single()), Is.EqualTo((1, player)));
        Assert.That(new[] { "Tester", "TESTER", "Test", "login" }.Select(this.Game.GetPlayerByCharacterName), Is.EqualTo(new[] { player, player, null, null }));
        Assert.That(new[] { "login", "LOGIN", "Tester" }.Select(this.Game.GetPlayerByLoginName), Is.EqualTo(new[] { player, player, null }));
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That((this.Game.GetPlayerByCharacterName("Tester"), this.Game.GetPlayerByLoginName("login")), Is.EqualTo(((Player?)null, player)));
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(() => (this.Game.PlayerCount, this.Game.GetPlayerByLoginName("login")), Is.EqualTo((0, (Player?)null)).After(2000, 5));
        Assert.That((this.Game.TryAddPlayer(player), this.Game.PlayerCount), Is.EqualTo((false, 0)));
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>At the end all players leave.</summary>
    [Test]
    public async Task EndDisconnectsPlayersAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        await this.Game.DisposeAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That((player.CurrentMap, player.SelectedCharacter), Is.EqualTo(((GameMap?)null, (Model.Character?)null)));
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Everybody recovers in the stored interval, or every three seconds, until it's stopped. It can go on later.</summary>
    /// <param name="stored">The stored interval.</param>
    /// <param name="expected">The expected one.</param>
    [TestCase(0, 3000)]
    [TestCase(500, 500)]
    public async Task RecoveryAsync(int stored, int expected)
    {
        this.World.Configuration.RecoveryInterval = stored;
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1000, Tests.Bridge.ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(70, Tests.Bridge.ModelBuilder.Stored(Stats.HealthRecoveryAbsolute)) { Id = Guid.NewGuid() });
        var player = await this.EnterAsync().ConfigureAwait(false);
        float Health() => player.Attributes![Stats.CurrentHealth];
        await this.PassAsync(expected).ConfigureAwait(false);
        Assert.That(Health(), Is.EqualTo(50));
        this.Game.ResumePeriodicTasks();
        this.Game.ResumePeriodicTasks();
        await this.PassAsync(expected - 1, 1).ConfigureAwait(false);
        Assert.That(Health(), Is.EqualTo(50));
        await this.PassAsync(1, 1).ConfigureAwait(false);
        Assert.That(Health, Is.EqualTo(50 + (70 * expected * 2 / 7000f)).Within(0.01).After(2000, 5));
        this.Game.StopPeriodicTasks();
        var health = Health();
        await this.PassAsync(expected * 2).ConfigureAwait(false);
        Assert.That(Health(), Is.EqualTo(health));
        this.Game.ResumePeriodicTasks();
        await this.PassAsync(expected).ConfigureAwait(false);
        Assert.That(Health, Is.GreaterThan(health).After(2000, 5));
    }

    /// <summary>Each second, the shield comes closer to its recovery, and both players hear when a self-defense ends.</summary>
    [Test]
    public async Task EachSecondAsync()
    {
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(60, Tests.Bridge.ModelBuilder.Stored(Stats.MaximumShield)) { Id = Guid.NewGuid() });
        var player = await this.EnterAsync().ConfigureAwait(false);
        var other = await this.EnterAsync().ConfigureAwait(false);
        this.Game.ResumePeriodicTasks();
        this.Game.SelfDefense.OnHit(new(CombatantKind.Player, other), new(CombatantKind.Player, player), new(new(), new()), 1, 0, false);
        Assert.That(this.Game.SelfDefense.CanArrangeDuel(player, other), Is.False);
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.PassAsync(1000).ConfigureAwait(false);
        Assert.That(() => player.Attributes![Stats.ShieldRecoveryHiatus], Is.GreaterThan(0).After(2000, 5));
        var views = new[] { (PlayerViews)player.ViewPlugIns, (PlayerViews)other.ViewPlugIns };
        views[0].TakeLog();
        views[1].TakeLog();
        await this.PassAsync(61_000, 61).ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(views.Select(x => x.TakeLog().Count(line => line.StartsWith("BlueNormal", StringComparison.Ordinal))), Is.EqualTo(new[] { 1, 1 }));
        Assert.That(this.Game.SelfDefense.RemoveExpired(), Is.Empty);
        Assert.That((this.Game.PartyManager.CreateParty(player, other) is not null, player.Attributes![Stats.NearbyPartyMemberCount]), Is.EqualTo((true, 0f)));
        await this.PassAsync(1000).ConfigureAwait(false);
        Assert.That(() => player.Attributes![Stats.NearbyPartyMemberCount], Is.EqualTo(1).After(2000, 5));
    }

    /// <summary>The periodic tasks are called every second, an error stops nothing, and nothing comes after the end.</summary>
    [Test]
    public async Task PeriodicTasksAsync()
    {
        var plugIn = new TaskPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugIn);
        this.Game.ResumePeriodicTasks();
        for (var i = 1; i <= 3; i++)
        {
            await this.PassAsync(999, 1).ConfigureAwait(false);
            Assert.That(plugIn.Calls, Has.Count.EqualTo(i - 1));
            await this.PassAsync(1, 1).ConfigureAwait(false);
            Assert.That(() => plugIn.Calls.Count, Is.EqualTo(i).After(2000, 5));
            await this.PassAsync(0, 1).ConfigureAwait(false);
            plugIn.Work = () => throw new InvalidOperationException("Test");
        }

        Assert.That(plugIn.Calls, Is.All.SameAs(this.Game));
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game.ResumePeriodicTasks();
        await this.PassAsync(3000).ConfigureAwait(false);
        Assert.That(plugIn.Calls, Has.Count.EqualTo(3));
    }

    /// <summary>The time which a task needs belongs to its interval.</summary>
    [Test]
    public async Task SlowPeriodicTaskAsync()
    {
        var plugIn = new TaskPlugIn();
        plugIn.Work = () =>
        {
            if (plugIn.Calls.Count == 1)
            {
                this.World.Clock.Advance(400);
            }

            return default;
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugIn);
        this.Game.ResumePeriodicTasks();
        await this.PassAsync(1000, 1).ConfigureAwait(false);
        Assert.That(() => plugIn.Calls.Count, Is.EqualTo(1).After(2000, 5));
        await this.PassAsync(599, 1).ConfigureAwait(false);
        Assert.That(plugIn.Calls, Has.Count.EqualTo(1));
        await this.PassAsync(1, 1).ConfigureAwait(false);
        Assert.That(() => plugIn.Calls.Count, Is.EqualTo(2).After(2000, 5));
    }

    /// <summary>After a stop and a new begin, a task which still runs isn't called a second time meanwhile.</summary>
    [Test]
    public async Task NeverTwiceAtTheSameTimeAsync()
    {
        var gate = new TaskCompletionSource();
        var plugIn = new TaskPlugIn { Work = () => new(gate.Task) };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugIn);
        this.Game.ResumePeriodicTasks();
        await this.PassAsync(1000).ConfigureAwait(false);
        this.Game.StopPeriodicTasks();
        this.Game.ResumePeriodicTasks();
        await this.PassAsync(3000).ConfigureAwait(false);
        Assert.That(plugIn.Calls, Has.Count.EqualTo(1));
        gate.SetResult();
        await this.PassAsync(1000).ConfigureAwait(false);
        Assert.That(() => plugIn.Calls.Count, Is.GreaterThan(1).After(2000, 5));
    }

    /// <summary>The rules for levels follow the configuration.</summary>
    [Test]
    public void LevelsFollowTheConfiguration()
    {
        var before = this.Game.Leveling;
        Assert.That(this.Game.Leveling, Is.SameAs(before));
        (this.World.Configuration.MaximumLevel, this.World.Configuration.MaximumMasterLevel) = (350, 0);
        (this.World.Configuration.MinimumMonsterLevelForMasterExperience, this.World.Configuration.PreventExperienceOverflow) = (255, true);
        Assert.That(this.Game.Leveling.Rules, Is.EqualTo(new LevelingRules(350, 0, 255, null, true)));
        this.Game.EffectiveMaximumLevel = 300;
        Assert.That(this.Game.Leveling.Rules.EffectiveMaximumLevel, Is.EqualTo(300));
        this.Game.EffectiveMaximumLevel = 380;
        Assert.That(this.Game.Leveling.Rules.EffectiveMaximumLevel, Is.EqualTo(350));
    }

    /// <summary>The rates follow the configuration, and the rules for outlaws the realm.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="points">The points of the first kill.</param>
    [TestCase(RealmKind.SeasonSix, 10_800)]
    [TestCase(RealmKind.SeasonNine, 21_600)]
    [TestCase(RealmKind.Arena, 10_800)]
    [TestCase(RealmKind.Classic, 10_800)]
    public async Task RealmAsync(RealmKind realm, int points)
    {
        await using var game = this.Create(realm: realm);
        (this.World.Configuration.ExperienceRate, this.World.Configuration.MasterExperienceRate) = (3, 2);
        Assert.That((game.Realm, game.ExperienceRates), Is.EqualTo((realm, new ServerExperienceRates(3, 2))));
        Assert.That(game.OutlawRules.AddUnprovokedKill(new(DataModel.Entities.HeroState.Normal, 0, 0)).RemainingSeconds, Is.EqualTo(points));
    }

    /// <summary>The drops are the same until somebody says that the configuration has changed.</summary>
    [Test]
    public void Drops()
    {
        var before = this.Game.DropCatalog;
        Assert.That(this.Game.DropCatalog, Is.SameAs(before));
        this.Game.RefreshDrops();
        Assert.That(this.Game.DropCatalog, Is.Not.SameAs(before));
    }

    /// <summary>The list of servers counts bots, unless the host leaves them out. Who hasn't logged in yet doesn't count.</summary>
    [Test]
    public async Task ShownPlayersAsync()
    {
        await this.EnterAsync("Human").ConfigureAwait(false);
        foreach (var name in new[] { "Bot1", "Bot2" })
        {
            (await this.EnterAsync(name).ConfigureAwait(false)).Account!.IsBot = true;
        }

        Assert.That(this.Game.TryAddPlayer(new(this.Game, new PlayerViews())), Is.True);
        Assert.That((this.Game.PlayerCount, this.Game.WaitingForLoginCount, this.Game.LoggedInPlayerCount, this.Game.HumanLoggedInPlayerCount, this.Game.LoadIndicatorPlayerCount), Is.EqualTo((4, 1, 3, 1, 3)));
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new HNMO.GameLogic.Bots.BotFeaturePlugIn { Configuration = new() { IncludeBotsInLoadIndicators = false } });
        Assert.That(this.Game.LoadIndicatorPlayerCount, Is.EqualTo(1));

        // A server which doesn't count its players shows nobody.
        IGameServerContext other = this.World;
        Assert.That((other.WaitingForLoginCount, other.LoadIndicatorPlayerCount), Is.EqualTo((0, 0)));
    }

    /// <summary>A feature is found by its type as long as it's switched on.</summary>
    [Test]
    public void Features()
    {
        Assert.That(this.Game.FeaturePlugIns.GetPlugIn<TestFeature>(), Is.Null);
        var feature = new TestFeature();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(feature);
        Assert.That((this.Game.FeaturePlugIns.GetPlugIn<TestFeature>(), this.Game.FeaturePlugIns.GetPlugIn<OtherFeature>()), Is.EqualTo((feature, (OtherFeature?)null)));
        this.World.PlugInManager.DeactivatePlugIn<TestFeature>();
        Assert.That(this.Game.FeaturePlugIns.GetPlugIn<TestFeature>(), Is.Null);
    }

    [System.Runtime.InteropServices.Guid("0B9C6A5E-52B1-4C43-9B0B-1A6F0D9E7C11")]
    private sealed class MapPlugIn : IObjectAddedToMapPlugIn, IObjectRemovedFromMapPlugIn
    {
        public List<(string What, GameMap Map, ILocateable Item)> Log { get; } = [];

        public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
        {
            this.Log.Add(("+", map, addedObject));
            return default;
        }

        public ValueTask ObjectRemovedFromMapAsync(GameMap map, ILocateable removedObject)
        {
            this.Log.Add(("-", map, removedObject));
            return default;
        }
    }

    [System.Runtime.InteropServices.Guid("0B9C6A5E-52B1-4C43-9B0B-1A6F0D9E7C12")]
    private sealed class TaskPlugIn : IPeriodicTaskPlugIn
    {
        public List<GameContext> Calls { get; } = [];

        public Func<ValueTask> Work { get; set; } = () => default;

        public ValueTask ExecuteTaskAsync(GameContext gameContext)
        {
            this.Calls.Add(gameContext);
            return this.Work();
        }

        public void ForceStart()
        {
        }
    }

    [System.Runtime.InteropServices.Guid("0B9C6A5E-52B1-4C43-9B0B-1A6F0D9E7C13")]
    private sealed class TestFeature : IFeaturePlugIn;

    [System.Runtime.InteropServices.Guid("0B9C6A5E-52B1-4C43-9B0B-1A6F0D9E7C14")]
    private sealed class OtherFeature : IFeaturePlugIn;

    /// <summary>A stored monster whose values can't be read.</summary>
    private sealed class BrokenDefinition : Model.MonsterDefinition
    {
        public override ICollection<MonsterAttribute> Attributes => throw new InvalidOperationException("Test");
    }
}
