// <copyright file="Group3InvasionPlugInsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests covering Group 3 invasion plug-ins: Rabbit, Snowman, and Find the GM.</summary>
[TestFixture]
internal sealed class Group3InvasionPlugInsTests : GameContextTestBase
{
    private string _tempDir = null!;

    /// <summary>Sets up town maps, temporary state storage, and test cleanup.</summary>
    [SetUp]
    public void SetUpInvasions()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-group3-inv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;

        var first = (Model.GameMapDefinition)this.World.FirstMap.Definition;
        first.Name = "Lorencia";
        this.World.Configuration.Maps.Add(first);
        foreach (var (number, name) in new (short, string)[] { (2, "Devias"), (3, "Noria") })
        {
            var map = Map(number);
            map.Name = name;
            this.World.Configuration.Maps.Add(map);
        }
    }

    /// <summary>Removes temporary test files and checks no unexpected errors were logged.</summary>
    [TearDown]
    public void CleanUp()
    {
        PlugInResources.Culture = null;
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }

        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Verifies GUIDs, default-off marker, schedule interface, and bilingual display resources.</summary>
    /// <param name="type">Invasion plug-in type.</param>
    /// <param name="expectedGuid">Expected immutable plug-in GUID.</param>
    [TestCase(typeof(RabbitInvasionPlugIn), "87D2F4C1-3A65-4E8B-9C14-2B7E50A9D3F1")]
    [TestCase(typeof(SnowmanInvasionPlugIn), "9E3B61C4-12D7-4F8A-8B53-41C7D0E29A15")]
    [TestCase(typeof(FindTheGmInvasionPlugIn), "F18C42A9-65E1-4B3D-A790-8E2D61C4F902")]
    public void ContractsAndLocalizationAreComplete(Type type, string expectedGuid)
    {
        Assert.That(type.GUID, Is.EqualTo(Guid.Parse(expectedGuid)));
        Assert.That(type.IsAssignableTo(typeof(IDisabledByDefault)), Is.True);
        Assert.That(type.IsAssignableTo(typeof(IInvasionScheduleSpawns)), Is.True);

        var plugIn = (IInvasionScheduleSpawns)Activator.CreateInstance(type)!;
        Assert.That(plugIn.ScheduleSpawns.Timetable, Is.Not.Empty);

        var attr = type.GetCustomAttribute<System.ComponentModel.DataAnnotations.DisplayAttribute>();
        Assert.That(attr, Is.Not.Null);
        PlugInResources.Culture = CultureInfo.InvariantCulture;
        var enName = attr!.GetName();
        PlugInResources.Culture = CultureInfo.GetCultureInfo("vi");
        var viName = attr.GetName();
        Assert.That(enName, Is.Not.Empty);
        Assert.That(viName, Is.Not.Empty.And.Not.EqualTo(enName));
    }

    /// <summary>Rabbit Invasion spawns on a single map, announces boss deaths, and stays inactive without active monsters.</summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task RabbitInvasionSpawnsAnnouncesAndRespectsInactiveClassicMonstersAsync()
    {
        var strange = Npc(418);
        (strange.ObjectKind, strange.Designation) = (NpcObjectKind.Monster, "Strange Rabbit");
        var hideous = Npc(420);
        (hideous.ObjectKind, hideous.Designation) = (NpcObjectKind.Monster, "Hideous Rabbit");
        this.World.Configuration.Monsters.Add(strange);
        this.World.Configuration.Monsters.Add(hideous);

        var plugIn = new RabbitInvasionPlugIn(new FixedMapRandom(0));
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotKilledPlugIn>(plugIn);

        var defaults = (PeriodicInvasionConfiguration)plugIn.CreateDefaultConfig();
        Assert.That(defaults.Timetable.Select(x => x.ToTimeSpan().TotalMinutes), Is.EqualTo(Enumerable.Range(0, 6).Select(i => 15 + (240 * i))));
        Assert.That((defaults.TaskDuration, defaults.ForceSingleMap), Is.EqualTo((TimeSpan.FromMinutes(20), true)));

        var views = (PlayerViews)(await this.EnterAsync().ConfigureAwait(false)).ViewPlugIns;
        var killer = (await this.Game.GetPlayersAsync().ConfigureAwait(false)).Single();
        views.TakeLog();

        await this.RunTaskToStartedAsync(plugIn).ConfigureAwait(false);
        Assert.That(this.CountMonsters(), Is.EqualTo(new[] { "0:418x20", "0:420x10" }));

        var boss = this.Game.Maps.SelectMany(m => m.GetObjects().OfType<Monster>()).First(m => m.Definition.Number == 420);
        await boss.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), killer).ConfigureAwait(false);
        Assert.That(() => views.TakeLog(), Has.Some.Contains("Hideous Rabbit").After(2000, 20));

        // Stop and verify Classic-style inactive monsters spawn nothing.
        this.World.Clock.Advance(20 * 60 * 1000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(this.CountMonsters(), Is.Empty);

        strange.IsActive = false;
        hideous.IsActive = false;
        views.TakeLog();
        await this.RunTaskToStartedAsync(plugIn).ConfigureAwait(false);
        Assert.That(this.CountMonsters(), Is.Empty);
        Assert.That(views.TakeLog(), Is.Empty);
    }

    /// <summary>Snowman Invasion synthesizes stats when DB definitions lack health/stats without mutating config rows.</summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task SnowmanInvasionSynthesizesMissingStatsAndPreservesExistingAsync()
    {
        var snowman = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 477, Designation = "Transformed Snowman", ObjectKind = NpcObjectKind.Monster, IsActive = true };
        var goblin = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 466, Designation = "Cursed Goblin", ObjectKind = NpcObjectKind.Monster, IsActive = true };
        var santa = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 476, Designation = "Cursed Santa", ObjectKind = NpcObjectKind.Monster, IsActive = true };
        this.World.Configuration.Monsters.Add(snowman);
        this.World.Configuration.Monsters.Add(goblin);
        this.World.Configuration.Monsters.Add(santa);

        var plugIn = new SnowmanInvasionPlugIn(new FixedMapRandom(0));
        var defaults = (PeriodicInvasionConfiguration)plugIn.CreateDefaultConfig();
        Assert.That(defaults.Timetable.Select(x => x.ToTimeSpan().TotalMinutes), Is.EqualTo(Enumerable.Range(0, 6).Select(i => 75 + (240 * i))));
        Assert.That((defaults.TaskDuration, defaults.ForceSingleMap), Is.EqualTo((TimeSpan.FromMinutes(20), true)));

        await this.RunTaskToStartedAsync(plugIn).ConfigureAwait(false);
        Assert.That(this.CountMonsters(), Is.EqualTo(new[] { "2:466x10", "2:476x5", "2:477x15" }));
        Assert.That(snowman.Attributes, Is.Empty);
        Assert.That(goblin.Attributes, Is.Empty);
        Assert.That(santa.Attributes, Is.Empty);

        var monsters = this.Game.Maps.SelectMany(m => m.GetObjects().OfType<Monster>()).ToList();
        var santaMob = monsters.First(m => m.Definition.Number == 476);
        Assert.That(santaMob.Attributes[Stats.Level], Is.EqualTo(55));
        Assert.That(santaMob.Attributes[Stats.MaximumHealth], Is.EqualTo(12_000));
        Assert.That(santaMob.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(120));
        Assert.That(santaMob.Attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(165));
        Assert.That(santaMob.Definition.NumberOfMaximumItemDrops, Is.EqualTo(2));

        var goblinMob = monsters.First(m => m.Definition.Number == 466);
        Assert.That(goblinMob.Attributes[Stats.Level], Is.EqualTo(70));
        Assert.That(goblinMob.Attributes[Stats.AttackRatePvm], Is.EqualTo(440));
        Assert.That((goblinMob.Definition.MoveDelay, goblinMob.Definition.AttackDelay), Is.EqualTo((TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(1800))));

        var snowmanMob = monsters.First(m => m.Definition.Number == 477);
        Assert.That((snowmanMob.Attributes[Stats.Level], snowmanMob.Attributes[Stats.MaximumHealth]), Is.EqualTo((35f, 3_500f)));

        // Cleanup before testing existing DB stats preservation.
        this.World.Clock.Advance(20 * 60 * 1000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);

        santa.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = this.StoredStat(Stats.Level), Value = 99 });
        santa.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = this.StoredStat(Stats.MaximumHealth), Value = 55_000 });
        await this.RunTaskToStartedAsync(plugIn).ConfigureAwait(false);
        var dbSanta = this.Game.Maps.SelectMany(m => m.GetObjects().OfType<Monster>()).First(m => m.Definition.Number == 476);
        Assert.That((dbSanta.Attributes[Stats.Level], dbSanta.Attributes[Stats.MaximumHealth]), Is.EqualTo((99f, 55_000f)));
    }

    /// <summary>Find the GM spawns NPC #378, rewards first MaxWinners distinct accounts with rollback and Zen cap safety, then despawns.</summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task FindTheGmRewardsDistinctWinnersCapsZenRollsBackFailuresAndDespawnsAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "findgm.json");
        var plugIn = new FindTheGmInvasionPlugIn(new FixedMapRandom(0))
        {
            Configuration = new FindTheGmConfiguration
            {
                FileName = stateFile,
                RewardCoins = 50,
                RewardCoinType = CashShopCoinType.WCoinC,
                RewardZen = 500_000,
                MaxWinners = 2,
                TaskDuration = TimeSpan.FromMinutes(15),
                PreStartMessageDelay = TimeSpan.FromSeconds(3),
                Timetable = [new(1, 0), new(7, 0), new(13, 0), new(19, 0)],
                ForceSingleMap = true,
                Mobs = [new InvasionSpawnConfiguration { MonsterId = 378, Count = 1, MapIds = [0], MapStrategy = SpawnMapStrategy.RandomMap }],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(plugIn);

        var failNextSave = false;
        var provider = new FailingPersistenceProvider(this.World.PersistenceContextProvider, () =>
        {
            if (!failNextSave)
            {
                return true;
            }

            failNextSave = false;
            return false;
        });
        this.Game = new GameContext(this.World.Configuration, provider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock);

        var p1 = await this.EnterAsync("FinderOne").ConfigureAwait(false);
        p1.Account!.LoginName = "acc1";
        var p2 = await this.EnterAsync("FinderTwo").ConfigureAwait(false);
        p2.Account!.LoginName = "acc2";
        p2.SelectedCharacter!.Inventory!.Money = 1_999_900_000; // headroom = 100_000 < 500_000

        await this.RunTaskToStartedAsync(plugIn).ConfigureAwait(false);
        var gmNpc = this.Game.Maps.SelectMany(m => m.GetObjects().OfType<NonPlayerCharacter>()).Single(n => n.Definition.Number == 378);

        // Failed save on p1 rolls back coins/Zen and does NOT consume winner slot or despawn NPC.
        failNextSave = true;
        var argsBlocked = new NpcTalkEventArgs();
        await plugIn.PlayerTalksToNpcAsync(p1, gmNpc, argsBlocked).ConfigureAwait(false);
        Assert.That((argsBlocked.HasBeenHandled, p1.Account.WCoinC, p1.Money), Is.EqualTo((true, 0, 0)));
        Assert.That(this.Game.Maps.SelectMany(m => m.GetObjects().OfType<NonPlayerCharacter>()).Count(n => n.Definition.Number == 378), Is.EqualTo(1));
        Assert.That(this.World.Logger.Errors, Has.Count.EqualTo(1));
        this.World.Logger.Errors.Clear();

        // Retry on p1 (acc1) succeeds and claims rank #1.
        var args1 = new NpcTalkEventArgs();
        await plugIn.PlayerTalksToNpcAsync(p1, gmNpc, args1).ConfigureAwait(false);
        Assert.That((args1.HasBeenHandled, p1.Account.WCoinC, p1.Money), Is.EqualTo((true, 50, 500_000)));

        // Duplicate claim on same account acc1 is ignored and does not take slot #2.
        var argsDup = new NpcTalkEventArgs();
        await plugIn.PlayerTalksToNpcAsync(p1, gmNpc, argsDup).ConfigureAwait(false);
        Assert.That((p1.Account.WCoinC, p1.Money), Is.EqualTo((50, 500_000)));
        Assert.That(this.Game.Maps.SelectMany(m => m.GetObjects().OfType<NonPlayerCharacter>()).Count(n => n.Definition.Number == 378), Is.EqualTo(1));

        // Second distinct account claims rank #2 with capped Zen -> reaches MaxWinners=2 and despawns NPC.
        var args2 = new NpcTalkEventArgs();
        await plugIn.PlayerTalksToNpcAsync(p2, gmNpc, args2).ConfigureAwait(false);
        Assert.That((args2.HasBeenHandled, p2.Account.WCoinC, p2.Money), Is.EqualTo((true, 50, 2_000_000_000)));
        Assert.That(this.Game.Maps.SelectMany(m => m.GetObjects().OfType<NonPlayerCharacter>()).Where(n => n.Definition.Number == 378), Is.Empty);

        var persistedState = File.ReadAllText(stateFile);
        Assert.That(persistedState, Does.Contain("FinderOne").And.Contain("FinderTwo"));
    }

    private AttributeDefinition StoredStat(AttributeDefinition stat)
        => this.World.Configuration.Attributes.FirstOrDefault(a => a.Id == stat.Id) ?? stat;

    private async Task RunTaskToStartedAsync(IPeriodicTaskPlugIn plugIn)
    {
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        this.World.Clock.Advance(3_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
    }

    private string[] CountMonsters()
        => [.. this.Game.Maps.SelectMany(x => x.GetObjects().OfType<Monster>().Select(y => (Map: x.Definition.Number, y.Definition.Number)))
            .GroupBy(x => x).OrderBy(x => x.Key).Select(x => $"{x.Key.Map}:{x.Key.Number}x{x.Count()}")];

    private sealed class FixedMapRandom(int mapIndex) : RandomSourceBase
    {
        private readonly Random _rng = new(7);

        public override int NextInt(int min, int max) => max <= 3 ? Math.Min(mapIndex, max - 1) : this._rng.Next(min, max);

        public override double NextDouble() => this._rng.NextDouble();
    }

    private sealed class FailingPersistenceProvider(IPersistenceContextProvider inner, Func<bool> onSave) : IPersistenceContextProvider
    {
        public IRepositoryProvider RepositoryProvider => inner.RepositoryProvider;

        public IContext CreateNewContext() => inner.CreateNewContext();

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => inner.CreateNewContext(gameConfiguration);

        public IConfigurationContext CreateNewConfigurationContext() => inner.CreateNewConfigurationContext();

        public IContext CreateNewTradeContext() => inner.CreateNewTradeContext();

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
            => FailingPlayerContextProxy.Create(inner.CreateNewPlayerContext(gameConfiguration), onSave);

        public IFriendServerContext CreateNewFriendServerContext() => inner.CreateNewFriendServerContext();

        public IGuildServerContext CreateNewGuildContext() => inner.CreateNewGuildContext();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
            => inner.CreateNewTypedContext(editType, useCache, gameConfiguration);
    }

    /// <summary>Proxy intercepting <see cref="IContext.SaveChangesAsync"/> for rollback testing.</summary>
    public class FailingPlayerContextProxy : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private Func<bool> _onSave = null!;

        internal static IPlayerContext Create(IPlayerContext inner, Func<bool> onSave)
        {
            var proxy = Create<IPlayerContext, FailingPlayerContextProxy>();
            var self = (FailingPlayerContextProxy)(object)proxy;
            self._inner = inner;
            self._onSave = onSave;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SaveChangesAsync) && !this._onSave())
            {
                return new ValueTask<bool>(false);
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }
}
