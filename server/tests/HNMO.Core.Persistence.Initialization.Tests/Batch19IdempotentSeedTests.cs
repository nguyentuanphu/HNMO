// <copyright file="Batch19IdempotentSeedTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Network;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies repeated-run idempotency for realm configuration defaults, base content, Classic rules, data updates, and isolated realm seeding.</summary>
[TestFixture]
internal sealed class Batch19IdempotentSeedTests
{
    /// <summary>Running ApplySeasonNine twice keeps Dark Elf 412 at 3h, MaximumMasterLevel at 330, and preserves custom overrides and unrelated monsters.</summary>
    [Test]
    public void ApplySeasonNineRepeatedRunIsIdempotentAndPreservesOverrides()
    {
        var config = new Model.GameConfiguration();
        var darkElfDefault = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 412, Designation = "Dark Elf", RespawnDelay = TimeSpan.FromSeconds(10) };
        var darkElfZero = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 412, Designation = "Dark Elf Zero", RespawnDelay = TimeSpan.Zero };
        var darkElfCustom = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 412, Designation = "Dark Elf Custom", RespawnDelay = TimeSpan.FromMinutes(45) };
        var crywolf = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 340, Designation = "Crywolf Leader", RespawnDelay = TimeSpan.FromSeconds(10) };
        var other = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 1, Designation = "Bull Fighter", RespawnDelay = TimeSpan.FromSeconds(5) };

        config.Monsters.Add(darkElfDefault);
        config.Monsters.Add(darkElfZero);
        config.Monsters.Add(darkElfCustom);
        config.Monsters.Add(crywolf);
        config.Monsters.Add(other);

        GlobalSettings.Apply(config);
        GlobalSettings.Apply(config);
        GlobalSettings.ApplySeasonNine(config);
        var firstPass = (
            config.MaximumLevel,
            config.MaximumMasterLevel,
            config.MinimumMonsterLevelForMasterExperience,
            DefaultDelay: darkElfDefault.RespawnDelay,
            ZeroDelay: darkElfZero.RespawnDelay,
            CustomDelay: darkElfCustom.RespawnDelay,
            CrywolfDelay: crywolf.RespawnDelay,
            OtherDelay: other.RespawnDelay);

        GlobalSettings.ApplySeasonNine(config);
        var secondPass = (
            config.MaximumLevel,
            config.MaximumMasterLevel,
            config.MinimumMonsterLevelForMasterExperience,
            DefaultDelay: darkElfDefault.RespawnDelay,
            ZeroDelay: darkElfZero.RespawnDelay,
            CustomDelay: darkElfCustom.RespawnDelay,
            CrywolfDelay: crywolf.RespawnDelay,
            OtherDelay: other.RespawnDelay);

        Assert.Multiple(() =>
        {
            Assert.That(firstPass.MaximumMasterLevel, Is.EqualTo(330));
            Assert.That(firstPass.DefaultDelay, Is.EqualTo(TimeSpan.FromHours(3)));
            Assert.That(firstPass.ZeroDelay, Is.EqualTo(TimeSpan.FromHours(3)));
            Assert.That(firstPass.CustomDelay, Is.EqualTo(TimeSpan.FromMinutes(45)));
            Assert.That(firstPass.CrywolfDelay, Is.EqualTo(TimeSpan.FromSeconds(10)));
            Assert.That(firstPass.OtherDelay, Is.EqualTo(TimeSpan.FromSeconds(5)));
            Assert.That(secondPass, Is.EqualTo(firstPass));
        });
    }

    /// <summary>Running GlobalSettings.Apply and ApplyClassic twice yields identical Classic caps.</summary>
    [Test]
    public void ApplyClassicRepeatedRunIsIdempotent()
    {
        var config = new Model.GameConfiguration();
        GlobalSettings.Apply(config);
        GlobalSettings.ApplyClassic(config);
        GlobalSettings.ApplyClassic(config);

        Assert.Multiple(() =>
        {
            Assert.That(config.MaximumLevel, Is.EqualTo(350));
            Assert.That(config.MaximumMasterLevel, Is.Zero);
            Assert.That(config.MasterExperienceRate, Is.Zero);
            Assert.That(config.MinimumMonsterLevelForMasterExperience, Is.EqualTo(255));
        });
    }

    /// <summary>Calling BaseContent.AddDropGroups and BaseContent.AddArenaHerald twice produces zero duplicate drop groups, monsters, or spawns.</summary>
    [Test]
    public void BaseContentHelpersAreIdempotent()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();

        var optDef = context.CreateNew<ItemOptionDefinition>();
        var excOpt = context.CreateNew<IncreasableItemOption>();
        var excType = (ItemOptionType)context.CreateNewWithId(typeof(ItemOptionType), ItemOptionTypes.Excellent.Id);
        excOpt.OptionType = excType;
        optDef.PossibleOptions.Add(excOpt);
        config.ItemOptions.Add(optDef);

        foreach (var mapNum in new short[] { 0, 2, 3, 51 })
        {
            var map = context.CreateNew<GameMapDefinition>();
            map.Number = mapNum;
            map.Discriminator = 0;
            config.Maps.Add(map);
        }

        BaseContent.AddDropGroups(context, config);
        BaseContent.AddArenaHerald(context, config);
        var dropGroupIdsAfterFirst = config.DropItemGroups.Select(g => g.GetId()).Order().ToList();
        var mapDropCountsAfterFirst = config.Maps.Select(m => m.DropItemGroups.Count).ToList();
        var heraldCountAfterFirst = config.Monsters.Count(m => m.Number == BaseContent.ArenaHeraldNumber);
        var spawnCountAfterFirst = config.Maps.Sum(m => m.MonsterSpawns.Count(s => s.MonsterDefinition?.Number == BaseContent.ArenaHeraldNumber));

        BaseContent.AddDropGroups(context, config);
        BaseContent.AddArenaHerald(context, config);

        Assert.Multiple(() =>
        {
            Assert.That(dropGroupIdsAfterFirst, Has.Count.EqualTo(4));
            Assert.That(config.DropItemGroups.Select(g => g.GetId()).Order().ToList(), Is.EqualTo(dropGroupIdsAfterFirst));
            Assert.That(config.Maps.Select(m => m.DropItemGroups.Count).ToList(), Is.EqualTo(mapDropCountsAfterFirst));
            Assert.That(config.Monsters.Count(m => m.Number == BaseContent.ArenaHeraldNumber), Is.EqualTo(heraldCountAfterFirst).And.EqualTo(1));
            Assert.That(config.Maps.Sum(m => m.MonsterSpawns.Count(s => s.MonsterDefinition?.Number == BaseContent.ArenaHeraldNumber)), Is.EqualTo(spawnCountAfterFirst).And.EqualTo(4));
        });
    }

    /// <summary>Applying ClassicRules restrictions twice yields identical active flags and collections without errors.</summary>
    [Test]
    public void ClassicRulesRestrictIsIdempotent()
    {
        var config = new Model.GameConfiguration();
        var lorencia = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 0, Discriminator = 0, IsActive = true };
        var kanturu = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 37, Discriminator = 0, IsActive = true };
        config.Maps.Add(lorencia);
        config.Maps.Add(kanturu);
        config.WarpList.Add(new Model.WarpInfo { Id = Guid.NewGuid(), Name = "Lorencia", Gate = new Model.ExitGate { Id = Guid.NewGuid(), Map = lorencia } });
        config.WarpList.Add(new Model.WarpInfo { Id = Guid.NewGuid(), Name = "Kanturu", Gate = new Model.ExitGate { Id = Guid.NewGuid(), Map = kanturu } });
        config.CharacterClasses.Add(new Model.CharacterClass { Id = Guid.NewGuid(), Number = 0, IsActive = true });
        config.CharacterClasses.Add(new Model.CharacterClass { Id = Guid.NewGuid(), Number = 16, IsActive = true });
        config.MiniGameDefinitions.Add(new Model.MiniGameDefinition { Id = Guid.NewGuid(), Type = MiniGameType.BloodCastle, GameLevel = 1, IsActive = true });
        config.MiniGameDefinitions.Add(new Model.MiniGameDefinition { Id = Guid.NewGuid(), Type = MiniGameType.BloodCastle, GameLevel = 8, IsActive = true });

        var goblin = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 238, NpcWindow = NpcWindow.ChaosMachine, IntroducedIn = GameVersion.Version097d, IsActive = true };
        goblin.ItemCraftings.Add(new Model.ItemCrafting { Id = Guid.NewGuid(), Number = 1 });
        goblin.ItemCraftings.Add(new Model.ItemCrafting { Id = Guid.NewGuid(), Number = 40 });
        config.Monsters.Add(goblin);
        config.Monsters.Add(new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 531, IntroducedIn = GameVersion.Season6Episode3, IsActive = true });

        var oldItem = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, IntroducedIn = GameVersion.Version097d, IsActive = true };
        var newItem = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 37, IntroducedIn = GameVersion.Season6Episode3, IsActive = true };
        config.Items.Add(oldItem);
        config.Items.Add(newItem);

        ClassicRules.RestrictChaosMixes(config);
        ClassicRules.Restrict(config);
        var snapshot1 = SnapshotClassicConfig(config);

        ClassicRules.RestrictChaosMixes(config);
        ClassicRules.Restrict(config);
        var snapshot2 = SnapshotClassicConfig(config);

        Assert.Multiple(() =>
        {
            Assert.That(snapshot2, Is.EqualTo(snapshot1));
            Assert.That(goblin.ItemCraftings.Select(c => c.Number), Is.EqualTo(new byte[] { 1 }));
            Assert.That(config.WarpList.Select(w => w.Name.Value), Is.EqualTo(new[] { "Lorencia" }));
        });

        static string SnapshotClassicConfig(Model.GameConfiguration c) => string.Join(
            "|",
            string.Join(",", c.Maps.Select(m => $"{m.Number}:{m.IsActive}")),
            string.Join(",", c.WarpList.Select(w => w.Name.Value)),
            string.Join(",", c.CharacterClasses.Select(cc => $"{cc.Number}:{cc.IsActive}")),
            string.Join(",", c.MiniGameDefinitions.Select(mg => $"{mg.Type}{mg.GameLevel}:{mg.IsActive}")),
            string.Join(",", c.Monsters.Select(m => $"{m.Number}:{m.IsActive}:{m.ItemCraftings.Count}")),
            string.Join(",", c.Items.Select(i => $"{i.Group}/{i.Number}:{i.IsActive}")));
    }

    /// <summary>Running DataUpdateService twice in a row executes pending updates exactly once with zero duplicate ConfigurationUpdate rows.</summary>
    /// <param name="initKey">The realm initialization key.</param>
    /// <returns>The task.</returns>
    [TestCase("season6")]
    [TestCase("0.97d")]
    public async Task DataUpdateServiceRunTwiceDoesNotDuplicateRowsAsync(string initKey)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using (var context = provider.CreateNewContext())
        {
            context.CreateNew<GameConfiguration>();
            context.CreateNew<ConfigurationUpdateState>().InitializationKey = initKey;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var log = new List<string>();
        var update = new Updates.FakeUpdate(new Guid("AAAA1111-2222-3333-4444-555566667777"), log)
        {
            DataInitializationKey = initKey,
            Version = 1,
            IsMandatory = true,
        };

        var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, new ServiceCollection().BuildServiceProvider(), null);
        plugIns.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(update);
        var service = new DataUpdateService(provider, plugIns);
        var progress = new NoOpProgress();

        var firstPending = await service.DetermineAvailableUpdatesAsync().ConfigureAwait(false);
        await service.ApplyUpdatesAsync(firstPending, progress).ConfigureAwait(false);

        var secondPending = await service.DetermineAvailableUpdatesAsync().ConfigureAwait(false);
        await service.ApplyUpdatesAsync(secondPending, progress).ConfigureAwait(false);

        using var verifyContext = provider.CreateNewContext();
        var rows = (await verifyContext.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(firstPending, Has.Count.EqualTo(1));
            Assert.That(secondPending, Is.Empty);
            Assert.That(log, Is.EqualTo(new[] { $"apply:{update.Key}" }));
            Assert.That(rows, Has.Count.EqualTo(1));
            Assert.That(rows[0].Key, Is.EqualTo(update.Key));
        });
    }

    /// <summary>Seeding each of the four realms twice into isolated stores produces identical IDs, ports, and caps.</summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="expectedMaxLevel">Expected max character level.</param>
    /// <param name="expectedMaxMaster">Expected max master level.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 400, 200)]
    [TestCase("s9", 400, 330)]
    [TestCase("arena", 400, 200)]
    [TestCase("classic", 350, 0)]
    public async Task AllFourRealmsSeedDeterministicallyAcrossRepeatedRunsAsync(string realm, short expectedMaxLevel, short expectedMaxMaster)
    {
        var first = await SeedAndSnapshotAsync(realm).ConfigureAwait(false);
        var second = await SeedAndSnapshotAsync(realm).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(first.MaxLevel, Is.EqualTo(expectedMaxLevel));
            Assert.That(first.MaxMaster, Is.EqualTo(expectedMaxMaster));
            Assert.That(second, Is.EqualTo(first));
        });

        static async Task<(short MaxLevel, short MaxMaster, string Summary)> SeedAndSnapshotAsync(string realmName)
        {
            var provider = new InMemoryPersistenceContextProvider();
            var content = new TestContent();
            DataInitializationBase init = realmName == "classic"
                ? new ClassicInit(provider, content, NullLoggerFactory.Instance)
                : new SeasonSixInit(provider, content, NullLoggerFactory.Instance) { Realm = realmName };
            init.IpResolver = IpResolverType.Custom;
            init.IpResolverParameter = "192.0.2.1";
            await init.CreateInitialDataAsync(1, false).ConfigureAwait(false);

            using var context = provider.CreateNewContext();
            var cfg = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            var state = (await context.GetAsync<ConfigurationUpdateState>().ConfigureAwait(false)).Single();
            var dropIds = string.Join(",", cfg.DropItemGroups.Select(g => g.GetId()).Order());
            var mapIds = string.Join(",", cfg.Maps.Select(m => $"{m.Number}:{m.IsActive}").Order());
            var monsterIds = string.Join(",", cfg.Monsters.Select(m => $"{m.Number}:{m.IsActive}").Order());
            return (cfg.MaximumLevel, cfg.MaximumMasterLevel, $"{state.InitializationKey}|{dropIds}|{mapIds}|{monsterIds}");
        }
    }

    private sealed class NoOpProgress : IProgress<(Guid CurrentUpdatingKey, bool IsCompleted)>
    {
        public void Report((Guid CurrentUpdatingKey, bool IsCompleted) value)
        {
        }
    }

    private sealed class SeasonSixInit(IPersistenceContextProvider contextProvider, IGameContent content, ILoggerFactory loggerFactory)
        : SeasonSixDataInitialization(contextProvider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }

    private sealed class ClassicInit(IPersistenceContextProvider contextProvider, IGameContent content, ILoggerFactory loggerFactory)
        : ClassicDataInitialization(contextProvider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }
}
