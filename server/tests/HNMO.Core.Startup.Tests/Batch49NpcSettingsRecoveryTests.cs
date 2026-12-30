// <copyright file="Batch49NpcSettingsRecoveryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Collections;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using HNMO.Startup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #49 post-upgrade NPC and event plug-in settings recovery.</summary>
[TestFixture]
internal sealed class Batch49NpcSettingsRecoveryTests
{
    /// <summary>PlugInSettings.Create never persists empty/unresolved NPC or item-ref settings when game data is not loaded yet.</summary>
    [Test]
    public void PlugInSettingsSkipsEmptyUnresolvedConfigsWhenGameDataIsEmpty()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var gameConfig = context.CreateNew<GameConfiguration>();
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, new ServiceCollection().BuildServiceProvider(), null);
        manager.DiscoverAndRegisterPlugIns(typeof(CrywolfPlugIn).Assembly);

        new PlugInSettings(context, gameConfig, NullLoggerFactory.Instance, manager).Create(_ => { });
        var rows = gameConfig.PlugInConfigurations.ToDictionary(x => x.TypeId);

        Assert.Multiple(() =>
        {
            Assert.That(rows[typeof(DoppelgangerFeaturePlugIn).GUID].CustomConfiguration, Is.Null);
            Assert.That(rows[typeof(BloodCastleArchangelTalkPlugIn).GUID].CustomConfiguration, Is.Null);
            Assert.That(rows[typeof(KanturuGatewayPlugIn).GUID].CustomConfiguration, Is.Null);
            Assert.That(rows[typeof(IllusionTempleStoneStatueTalkPlugIn).GUID].CustomConfiguration, Is.Null);
            Assert.That(rows[typeof(IllusionTempleAllianceStorageTalkPlugIn).GUID].CustomConfiguration, Is.Null);
            Assert.That(rows[typeof(IllusionTempleIllusionStorageTalkPlugIn).GUID].CustomConfiguration, Is.Null);
            Assert.That(rows[typeof(BlessJewelConsumeHandlerPlugIn).GUID].CustomConfiguration, Is.Null);
            Assert.That(rows[typeof(PlayerShopCurrenciesFeaturePlugIn).GUID].CustomConfiguration, Is.Null);
        });
    }

    /// <summary>PlugInLoader.LoadAsync makes no edits and no saves when game data has not been loaded yet.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlugInLoaderSkipsRepairWhenGameDataIsEmptyAsync()
    {
        var emptyConfig = new Model.GameConfiguration();
        var crywolfRow = new Model.PlugInConfiguration
        {
            Id = typeof(CrywolfPlugIn).GUID,
            TypeId = typeof(CrywolfPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = """{"MapNumber":34,"AlwaysVisibleNpcNumbers":[],"AltarNumbers":[]}""",
        };
        emptyConfig.PlugInConfigurations.Add(crywolfRow);

        var source = new FakeGameConfigSource(emptyConfig);
        var manager = PlugInLoader.CreateManager(new ServiceCollection().BuildServiceProvider(), source, NullLoggerFactory.Instance, new NoOpExtensions());
        var loader = new PlugInLoader(manager, source, NullLogger<PlugInLoader>.Instance);

        await loader.LoadAsync().ConfigureAwait(false);

        Assert.That(source.SaveCount, Is.Zero);
        Assert.That(crywolfRow.CustomConfiguration, Is.EqualTo("""{"MapNumber":34,"AlwaysVisibleNpcNumbers":[],"AltarNumbers":[]}"""));
    }

    /// <summary>
    /// On startup with game data loaded, empty/unresolved Crywolf (including Werewolf Quarrel 407), NPC talk, Doppelganger,
    /// Buffer NPC, Teleport NPC, Bless Jewel, and Shop Currencies settings are repaired and persisted idempotently.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlugInLoaderAutoRepairsEmptyAndUnresolvedNpcSettingsIdempotentlyAsync()
    {
        var config = CreatePopulatedGameConfiguration();
        var crywolfRow = AddRow(config, typeof(CrywolfPlugIn), """{"MapNumber":34,"StartDays":[],"StartTimes":[],"AltarNumbers":[],"AlwaysVisibleNpcNumbers":[],"StatueNumber":0,"DarkElfNumber":0}""");
        var archangelRow = AddRow(config, typeof(BloodCastleArchangelTalkPlugIn), """{"Npc":{"$ref":"11111111-1111-1111-1111-111111111111"}}""");
        var kanturuGateRow = AddRow(config, typeof(KanturuGatewayPlugIn), """{"Npc":null}""");
        var doppelRow = AddRow(config, typeof(DoppelgangerFeaturePlugIn), """{"HerdMonsters":[],"AlwaysAttackingMonsters":[],"IceWalker":null}""");
        var bufferRow = AddRow(config, typeof(BufferNpcPlugIn), """{"MaxLevel":300,"NpcNumbers":[]}""");
        var teleportRow = AddRow(config, typeof(TeleportNpcPlugIn), """{"Enabled":true,"NpcNumbers":[],"Destinations":[]}""");
        var blessRow = AddRow(config, typeof(BlessJewelConsumeHandlerPlugIn), """{"MinimumLevel":0,"MaximumLevel":6,"SuccessRatePercentage":85,"RepairTargetItems":[]}""");
        var shopCurrencyRow = AddRow(config, typeof(PlayerShopCurrenciesFeaturePlugIn), """{"PriceItems":[]}""");

        var source = new FakeGameConfigSource(config);
        var manager = PlugInLoader.CreateManager(new ServiceCollection().BuildServiceProvider(), source, NullLoggerFactory.Instance, new NoOpExtensions());
        var refHandler = new ByDataSourceReferenceHandler(source);
        var loader = new PlugInLoader(manager, source, NullLogger<PlugInLoader>.Instance);

        await loader.LoadAsync().ConfigureAwait(false);
        Assert.That(source.SaveCount, Is.EqualTo(1));

        var crywolf = crywolfRow.GetConfiguration<CrywolfEventDefinition>(refHandler)!;
        var archangel = archangelRow.GetConfiguration<NpcTalkPlugInConfiguration>(refHandler)!;
        var kanturuGate = kanturuGateRow.GetConfiguration<NpcTalkPlugInConfiguration>(refHandler)!;
        var doppel = doppelRow.GetConfiguration<DoppelgangerEventDefinition>(refHandler)!;
        var buffer = bufferRow.GetConfiguration<BufferNpcConfiguration>(refHandler)!;
        var teleport = teleportRow.GetConfiguration<TeleportNpcConfiguration>(refHandler)!;
        var bless = blessRow.GetConfiguration<BlessJewelConsumeHandlerPlugInConfiguration>(refHandler)!;
        var currencies = shopCurrencyRow.GetConfiguration<PlayerShopCurrenciesConfiguration>(refHandler)!;

        Assert.Multiple(() =>
        {
            Assert.That(crywolf.AlwaysVisibleNpcNumbers, Is.EqualTo(new short[] { 406, 407 }));
            Assert.That(crywolf.AltarNumbers, Is.EqualTo(new short[] { 205, 206, 207, 208, 209 }));
            Assert.That(crywolf.StatueNumber, Is.EqualTo(204));
            Assert.That(crywolf.DarkElfNumber, Is.EqualTo(340));
            Assert.That(crywolf.StartDays, Is.Not.Empty);
            Assert.That(crywolf.StartTimes, Is.Not.Empty);
            Assert.That(archangel.Npc?.Number, Is.EqualTo(BloodCastleGame.ArchangelNumber));
            Assert.That(kanturuGate.Npc?.Number, Is.EqualTo(367));
            Assert.That(doppel.IceWalker?.Number, Is.EqualTo(531));
            Assert.That(doppel.HerdMonsters, Is.Not.Empty);
            Assert.That(buffer.NpcNumbers, Is.EqualTo(new[] { 257 }));
            Assert.That(buffer.MaxLevel, Is.EqualTo(300));
            Assert.That(teleport.NpcNumbers, Is.EqualTo(new[] { 247, 540 }));
            Assert.That(teleport.Destinations, Is.Not.Empty);
            Assert.That(bless.RepairTargetItems.Select(x => (x.Group, x.Number)), Is.EqualTo(new[] { (13, 37) }));
            Assert.That(bless.MaximumLevel, Is.EqualTo(6));
            Assert.That(bless.SuccessRatePercentage, Is.EqualTo(85));
            Assert.That(currencies.PriceItems.Select(x => (x.Group, x.Number)), Is.EqualTo(new[] { (14, 13), (14, 14), (12, 15), (14, 22), (14, 16) }));
        });

        // Second load must be a no-op (zero additional saves).
        await loader.LoadAsync().ConfigureAwait(false);
        Assert.That(source.SaveCount, Is.EqualTo(1));
    }

    /// <summary>Valid host-customized NPC and Crywolf settings are preserved untouched without triggering a save.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlugInLoaderPreservesValidCustomHostSettingsAsync()
    {
        var config = CreatePopulatedGameConfiguration();
        var customNpc = config.Monsters.Single(x => x.Number == 257);
        var customCrywolf = CrywolfEventDefinition.CreateDefault();
        customCrywolf.AlwaysVisibleNpcNumbers = [407];
        customCrywolf.AltarNumbers = [205, 206];
        customCrywolf.MinimumContractLevel = 320;
        var crywolfRow = AddRow(config, typeof(CrywolfPlugIn), null);
        crywolfRow.SetConfiguration(customCrywolf);
        var crywolfJsonBefore = crywolfRow.CustomConfiguration;

        var customTalk = new NpcTalkPlugInConfiguration { Npc = customNpc };
        var source = new FakeGameConfigSource(config);
        var manager = PlugInLoader.CreateManager(new ServiceCollection().BuildServiceProvider(), source, NullLoggerFactory.Instance, new NoOpExtensions());
        var talkRow = AddRow(config, typeof(KanturuGatewayPlugIn), null);
        talkRow.SetConfiguration(customTalk, new ByDataSourceReferenceHandler(source));
        var talkJsonBefore = talkRow.CustomConfiguration;

        var bufferRow = AddRow(config, typeof(BufferNpcPlugIn), """{"MaxLevel":400,"NpcNumbers":[257,300]}""");
        var bufferJsonBefore = bufferRow.CustomConfiguration;

        var loader = new PlugInLoader(manager, source, NullLogger<PlugInLoader>.Instance);
        await loader.LoadAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(source.SaveCount, Is.Zero);
            Assert.That(crywolfRow.CustomConfiguration, Is.EqualTo(crywolfJsonBefore));
            Assert.That(talkRow.CustomConfiguration, Is.EqualTo(talkJsonBefore));
            Assert.That(bufferRow.CustomConfiguration, Is.EqualTo(bufferJsonBefore));
        });
    }

    private static Model.GameConfiguration CreatePopulatedGameConfiguration()
    {
        var config = new Model.GameConfiguration();
        config.Maps.Add(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 34, Name = "Crywolf" });
        foreach (var number in new short[] { 232, 257, 367, 380, 383, 384, 529, 530, 531, 532, 533, 534, 535, 536, 537, 538, 539, 541, 542 })
        {
            config.Monsters.Add(new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = number, Designation = $"Npc{number}" });
        }

        foreach (var (group, number) in new (byte, short)[] { (13, 37), (14, 13), (14, 14), (12, 15), (14, 22), (14, 16) })
        {
            config.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = group, Number = number, Name = $"Item{group}_{number}" });
        }

        return config;
    }

    private static Model.PlugInConfiguration AddRow(Model.GameConfiguration config, Type type, string? json)
    {
        var row = new Model.PlugInConfiguration
        {
            Id = type.GUID,
            TypeId = type.GUID,
            IsActive = true,
            CustomConfiguration = json,
        };
        config.PlugInConfigurations.Add(row);
        return row;
    }

    private sealed class NoOpExtensions : HostExtensions
    {
        public override void AddPlugIns(PlugInManager plugInManager)
        {
        }
    }

    private sealed class FakeGameConfigSource : IDataSource<GameConfiguration>
    {
        private readonly Model.GameConfiguration _owner;
        private readonly Dictionary<Guid, object> _byId = [];
        private readonly TrackingContext _context;

        public FakeGameConfigSource(Model.GameConfiguration owner)
        {
            this._owner = owner;
            this._context = new TrackingContext(() => this.SaveCount++);
            foreach (var monster in owner.Monsters)
            {
                this._byId[monster.GetId()] = monster;
            }

            foreach (var item in owner.Items)
            {
                this._byId[item.GetId()] = item;
            }

            foreach (var map in owner.Maps)
            {
                this._byId[map.GetId()] = map;
            }
        }

        public int SaveCount { get; private set; }

        public ValueTask<GameConfiguration> GetOwnerAsync(Guid ownerId = default, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<GameConfiguration>(this._owner);

        async ValueTask<object> IDataSource.GetOwnerAsync(Guid ownerId, CancellationToken cancellationToken)
            => await this.GetOwnerAsync(ownerId, cancellationToken).ConfigureAwait(false);

        public ValueTask<IContext> GetContextAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IContext>(this._context);

        public bool IsSupporting(Type type) => false;

        public IEnumerable GetAll(Type type) => Array.Empty<object>();

        public IEnumerable<T> GetAll<T>() => [];

        public object? Get(Guid id) => this._byId.GetValueOrDefault(id);

        public ValueTask DiscardChangesAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask ForceDiscardChangesAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask InvalidateAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public void Dispose()
        {
        }
    }

    private sealed class TrackingContext(Action onSave) : IContext
    {
        public bool HasChanges => true;

        public ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            onSave();
            return ValueTask.FromResult(true);
        }

        public bool Detach(object item) => false;

        public void Attach(object item)
        {
        }

        public T CreateNew<T>(params object?[] args)
            where T : class
            => throw new NotSupportedException();

        public object CreateNew(Type type, params object?[] args) => throw new NotSupportedException();

        public ValueTask<bool> DeleteAsync<T>(T obj)
            where T : class
            => throw new NotSupportedException();

        public ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default)
            where T : class
            => throw new NotSupportedException();

        public ValueTask<IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ValueTask<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default)
            where T : class
            => throw new NotSupportedException();

        public ValueTask<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public bool IsSupporting(Type type) => false;

        public IDisposable SuspendChangeNotifications() => new NoOpDisposable();

        public void Dispose()
        {
        }

        private sealed class NoOpDisposable : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }
}
