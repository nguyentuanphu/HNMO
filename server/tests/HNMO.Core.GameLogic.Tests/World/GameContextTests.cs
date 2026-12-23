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
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests a running game.</summary>
[TestFixture]
internal class GameContextTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private PlayerWorld _world = null!;
    private GameContext _game = null!;

    /// <summary>Makes a game.</summary>
    [SetUp]
    public void SetUp()
    {
        this._world = new();
        this._world.Configuration.MaximumLevel = 400;
        this._world.Configuration.MaximumMasterLevel = 200;
        this._game = this.Create();
    }

    /// <summary>Ends it.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync() => await this._game.DisposeAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);

    /// <summary>A map is made once, also if several need it at the same time, and all wait for its monsters.</summary>
    [Test]
    public async Task MapIsMadeOnceAsync()
    {
        var gate = new TaskCompletionSource();
        var maps = new Maps { Work = _ => new(gate.Task) };
        await using var game = this.Create(maps);
        var definition = this._world.FirstMap.Definition;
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
        var first = await this._game.GetMapAsync(Map(5)).ConfigureAwait(false);
        var second = await this._game.GetMapAsync(Map(5, 1)).ConfigureAwait(false);
        var off = Map(6);
        off.IsActive = false;
        Assert.That(await this._game.GetMapAsync(off).ConfigureAwait(false), Is.Null);
        Assert.That((first, second), Is.Not.EqualTo((second, first)));
        Assert.That(await this._game.GetMapAsync(Map(5)).ConfigureAwait(false), Is.SameAs(first));
        Assert.That(this._game.Maps, Is.EquivalentTo(new[] { first, second }));
    }

    /// <summary>If a map can't be made, that's logged, and the next one tries again.</summary>
    [Test]
    public async Task MapFailsAsync()
    {
        var maps = new Maps { Work = _ => throw new InvalidOperationException("Test") };
        await using var game = this.Create(maps);
        Assert.That(await game.GetMapAsync(Map(5)).ConfigureAwait(false), Is.Null);
        Assert.That((this._world.Logger.Errors.Single()?.Message, game.Maps.Count), Is.EqualTo(("Test", 0)));
        maps.Work = _ => default;
        Assert.That(await game.GetMapAsync(Map(5)).ConfigureAwait(false), Is.Not.Null);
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
                monster = new(new Model.MonsterSpawnArea { X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }, Npc(1), map, RealmKind.SeasonSix, clock: this._world.Clock);
                await monster.SpawnAsync().ConfigureAwait(false);
                await gate.Task.ConfigureAwait(false);
            },
        };
        var game = this.Create(maps);
        var request = game.GetMapAsync(Map(5)).AsTask();
        await game.DisposeAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(monster!.IsAlive, Is.True);
        gate.SetResult();
        Assert.That(await request.WaitAsync(Limit).ConfigureAwait(false), Is.Null);
        Assert.That(() => monster.IsAlive, Is.False.After(2000, 5));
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
        var map = await this._game.GetMapAsync(definition).ConfigureAwait(false);
        var npcs = map!.GetObjects().OfType<NonPlayerCharacter>().OrderBy(x => x.Definition.Number).ToList();
        Assert.That(npcs.Select(x => (x.Definition.Number, x.GetType())), Is.EqualTo(new (short, Type)[]
        {
            (0, typeof(Monster)), (0, typeof(Monster)), (0, typeof(Monster)), (1, typeof(NonPlayerCharacter)), (2, typeof(Monster)), (3, typeof(Trap)),
            (4, typeof(Destructible)), (5, typeof(Destructible)), (6, typeof(Destructible)),
        }));
        Assert.That(npcs.Select(x => (x.Position.X is >= 60 and <= 90, x.Rotation, x.CurrentMap == map)), Is.All.EqualTo((true, Direction.North, true)));
        Assert.That(npcs.OfType<AttackableNpcBase>().Select(x => x is { IsAlive: true, Rewards: not null, Drops: not null }), Is.All.True);
        Assert.That(this._world.Logger.Errors, Is.Empty);
        await this._game.DisposeAsync().ConfigureAwait(false);
        Assert.That(npcs.OfType<AttackableNpcBase>().Select(x => x.IsAlive), Is.All.False);
    }

    /// <summary>One who can't come doesn't stop the others.</summary>
    [Test]
    public async Task OneMonsterFailsAsync()
    {
        var definition = Map(5);
        foreach (var kind in new[] { NpcObjectKind.SoccerBall, NpcObjectKind.Monster })
        {
            var npc = Npc((short)kind);
            npc.ObjectKind = kind;
            definition.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npc, X1 = 60, X2 = 60, Y1 = 60, Y2 = 60, Quantity = 1 });
        }

        var map = await this._game.GetMapAsync(definition).ConfigureAwait(false);
        Assert.That((map!.GetObjects().Count, this._world.Logger.Errors.Single()), Is.EqualTo((1, (Exception?)this._world.Logger.Errors[0])));
        Assert.That(this._world.Logger.Errors[0], Is.InstanceOf<NotSupportedException>());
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
    public async Task BehaviourAsync(NpcObjectKind kind, string? intelligence, bool attacksOutlawOnly, int logs)
    {
        var definition = Map(5);
        var npc = Npc(1, (Stats.AttackRatePvm, 1000), (Stats.MinimumPhysBaseDmg, 5), (Stats.MaximumPhysBaseDmg, 5));
        (npc.ObjectKind, npc.IntelligenceTypeName, npc.ViewRange, npc.AttackRange) = (kind, intelligence, 5, 3);
        (npc.MoveDelay, npc.AttackDelay) = (TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(1000));
        definition.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npc, X1 = 60, X2 = 60, Y1 = 60, Y2 = 60, Quantity = 1 });
        var map = await this._game.GetMapAsync(definition).ConfigureAwait(false);
        var target = new TestTarget(61, 60) { CurrentMap = map };
        await map!.AddAsync(target).ConfigureAwait(false);
        await this.PassAsync(4000).ConfigureAwait(false);
        Assert.That((target.Hits.IsEmpty, this._world.Logger.Errors.Count), Is.EqualTo((attacksOutlawOnly, logs)));
        target.IsOutlaw = true;
        await this.PassAsync(4000).ConfigureAwait(false);
        Assert.That(target.Hits, Is.Not.Empty);
    }

    /// <summary>Plug-ins hear of everything which comes and goes.</summary>
    [Test]
    public async Task MapPlugInsAsync()
    {
        var plugIn = new MapPlugIn();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectRemovedFromMapPlugIn>(plugIn);
        var map = await this._game.GetMapAsync(Map(5)).ConfigureAwait(false);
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
        Assert.That(this._game.TryAddPlayer(player), Is.False);
        Assert.That((this._game.PlayerCount, (await this._game.GetPlayersAsync().ConfigureAwait(false)).Single()), Is.EqualTo((1, player)));
        Assert.That(new[] { "Tester", "TESTER", "Test", "login" }.Select(this._game.GetPlayerByCharacterName), Is.EqualTo(new[] { player, player, null, null }));
        Assert.That(new[] { "login", "LOGIN", "Tester" }.Select(this._game.GetPlayerByLoginName), Is.EqualTo(new[] { player, null, null }));
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That((this._game.GetPlayerByCharacterName("Tester"), this._game.GetPlayerByLoginName("login")), Is.EqualTo(((Player?)null, player)));
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(() => (this._game.PlayerCount, this._game.GetPlayerByLoginName("login")), Is.EqualTo((0, (Player?)null)).After(2000, 5));
        Assert.That((this._game.TryAddPlayer(player), this._game.PlayerCount), Is.EqualTo((false, 0)));
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>At the end all players leave.</summary>
    [Test]
    public async Task EndDisconnectsPlayersAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        await this._game.DisposeAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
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
        this._world.Configuration.RecoveryInterval = stored;
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1000, Tests.Bridge.ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(70, Tests.Bridge.ModelBuilder.Stored(Stats.HealthRecoveryAbsolute)) { Id = Guid.NewGuid() });
        var player = await this.EnterAsync().ConfigureAwait(false);
        float Health() => player.Attributes![Stats.CurrentHealth];
        await this.PassAsync(expected).ConfigureAwait(false);
        Assert.That(Health(), Is.EqualTo(50));
        this._game.ResumePeriodicTasks();
        this._game.ResumePeriodicTasks();
        await this.PassAsync(expected - 1, 1).ConfigureAwait(false);
        Assert.That(Health(), Is.EqualTo(50));
        await this.PassAsync(1, 1).ConfigureAwait(false);
        Assert.That(Health, Is.EqualTo(50 + (70 * expected * 2 / 7000f)).Within(0.01).After(2000, 5));
        this._game.StopPeriodicTasks();
        var health = Health();
        await this.PassAsync(expected * 2).ConfigureAwait(false);
        Assert.That(Health(), Is.EqualTo(health));
        this._game.ResumePeriodicTasks();
        await this.PassAsync(expected).ConfigureAwait(false);
        Assert.That(Health, Is.GreaterThan(health).After(2000, 5));
    }

    /// <summary>Each second, the shield comes closer to its recovery, and both players hear when a self-defense ends.</summary>
    [Test]
    public async Task EachSecondAsync()
    {
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(60, Tests.Bridge.ModelBuilder.Stored(Stats.MaximumShield)) { Id = Guid.NewGuid() });
        var player = await this.EnterAsync().ConfigureAwait(false);
        var other = await this.EnterAsync().ConfigureAwait(false);
        this._game.ResumePeriodicTasks();
        this._game.SelfDefense.OnHit(new(CombatantKind.Player, other), new(CombatantKind.Player, player), new(new(), new()), 1, 0, false);
        Assert.That(this._game.SelfDefense.CanArrangeDuel(player, other), Is.False);
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.PassAsync(1000).ConfigureAwait(false);
        Assert.That(() => player.Attributes![Stats.ShieldRecoveryHiatus], Is.GreaterThan(0).After(2000, 5));
        await this.PassAsync(1000, 60).ConfigureAwait(false);
        Assert.That(() => this._game.SelfDefense.RemoveExpired(), Is.Empty.After(200));
    }

    /// <summary>The periodic tasks are called every second, an error stops nothing, and nothing comes after the end.</summary>
    [Test]
    public async Task PeriodicTasksAsync()
    {
        var plugIn = new TaskPlugIn();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugIn);
        this._game.ResumePeriodicTasks();
        for (var i = 1; i <= 3; i++)
        {
            await this.PassAsync(999, 1).ConfigureAwait(false);
            Assert.That(plugIn.Calls, Has.Count.EqualTo(i - 1));
            await this.PassAsync(1, 1).ConfigureAwait(false);
            Assert.That(() => plugIn.Calls.Count, Is.EqualTo(i).After(2000, 5));
            await this.PassAsync(0, 1).ConfigureAwait(false);
            plugIn.Work = () => throw new InvalidOperationException("Test");
        }

        Assert.That(plugIn.Calls, Is.All.SameAs(this._game));
        await this._game.DisposeAsync().ConfigureAwait(false);
        this._game.ResumePeriodicTasks();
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
                this._world.Clock.Advance(400);
            }

            return default;
        };
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugIn);
        this._game.ResumePeriodicTasks();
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
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugIn);
        this._game.ResumePeriodicTasks();
        await this.PassAsync(1000).ConfigureAwait(false);
        this._game.StopPeriodicTasks();
        this._game.ResumePeriodicTasks();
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
        var before = this._game.Leveling;
        Assert.That(this._game.Leveling, Is.SameAs(before));
        (this._world.Configuration.MaximumLevel, this._world.Configuration.MaximumMasterLevel) = (350, 0);
        (this._world.Configuration.MinimumMonsterLevelForMasterExperience, this._world.Configuration.PreventExperienceOverflow) = (255, true);
        Assert.That(this._game.Leveling.Rules, Is.EqualTo(new LevelingRules(350, 0, 255, null, true)));
        this._game.EffectiveMaximumLevel = 300;
        Assert.That(this._game.Leveling.Rules.EffectiveMaximumLevel, Is.EqualTo(300));
        this._game.EffectiveMaximumLevel = 380;
        Assert.That(this._game.Leveling.Rules.EffectiveMaximumLevel, Is.EqualTo(350));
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
        (this._world.Configuration.ExperienceRate, this._world.Configuration.MasterExperienceRate) = (3, 2);
        Assert.That((game.Realm, game.ExperienceRates), Is.EqualTo((realm, new ServerExperienceRates(3, 2))));
        Assert.That(game.OutlawRules.AddUnprovokedKill(new(DataModel.Entities.HeroState.Normal, 0, 0)).RemainingSeconds, Is.EqualTo(points));
    }

    /// <summary>The drops are the same until somebody says that the configuration has changed.</summary>
    [Test]
    public void Drops()
    {
        var before = this._game.DropCatalog;
        Assert.That(this._game.DropCatalog, Is.SameAs(before));
        this._game.RefreshDrops();
        Assert.That(this._game.DropCatalog, Is.Not.SameAs(before));
    }

    /// <summary>A feature is found by its type as long as it's switched on.</summary>
    [Test]
    public void Features()
    {
        Assert.That(this._game.FeaturePlugIns.GetPlugIn<TestFeature>(), Is.Null);
        var feature = new TestFeature();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(feature);
        Assert.That((this._game.FeaturePlugIns.GetPlugIn<TestFeature>(), this._game.FeaturePlugIns.GetPlugIn<OtherFeature>()), Is.EqualTo((feature, (OtherFeature?)null)));
        this._world.PlugInManager.DeactivatePlugIn<TestFeature>();
        Assert.That(this._game.FeaturePlugIns.GetPlugIn<TestFeature>(), Is.Null);
    }

    private static Model.MonsterDefinition Npc(short number, params (AttributeDefinition Attribute, float Value)[] values)
    {
        var result = (Model.MonsterDefinition)MonsterAttributeTests.CreateDefinition([(Stats.MaximumHealth, 100), .. values]);
        (result.Number, result.MoveDelay, result.AttackDelay, result.RespawnDelay) = (number, TimeSpan.FromHours(1), TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        return result;
    }

    private static Model.GameMapDefinition Map(short number, int discriminator = 0) => new()
    {
        Id = Guid.NewGuid(), Number = number, Discriminator = discriminator, TerrainData = new byte[3 + (256 * 256)], ExpMultiplier = 1,
    };

    private GameContext Create(IMapInitializer? maps = null, RealmKind realm = RealmKind.SeasonSix)
        => maps is null
            ? new(this._world.Configuration, this._world.PersistenceContextProvider, this._world.PlugInManager, this._world, realm, this._world.Clock)
            : new(this._world.Configuration, this._world.PersistenceContextProvider, this._world.PlugInManager, this._world, realm, this._world.Clock) { MapInitializer = maps };

    private async Task<Player> EnterAsync()
    {
        var views = new PlayerViews();
        var player = new Player(this._game, views);
        views.Player = player;
        Assert.That(this._game.TryAddPlayer(player), Is.True);
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await player.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "login" };
        Assert.That(await player.EnterWorldAsync(this._world.Character()).ConfigureAwait(false), Is.True);
        return player;
    }

    private async Task PassAsync(int milliseconds, int steps = 10)
    {
        for (var i = 0; i < steps; i++)
        {
            this._world.Clock.Advance(milliseconds / (double)steps);
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private sealed class Maps : IMapInitializer
    {
        private int _count;

        public int Count => this._count;

        public Func<GameMap, ValueTask> Work { get; set; } = _ => default;

        public GameMap CreateMap(GameMapDefinition definition)
        {
            Interlocked.Increment(ref this._count);
            return new(definition);
        }

        public ValueTask InitializeAsync(GameMap map) => this.Work(map);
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
}
