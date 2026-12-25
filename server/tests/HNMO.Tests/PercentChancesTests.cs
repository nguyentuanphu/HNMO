// <copyright file="PercentChancesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.NPC;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Deterministic tests verifying that whole-percent and basis random checks hit the exact stated rate
/// (e.g., 10% = 10 of 100, 0% = never, 100% = always) and that Chaos Mixes (+12 at 55%, +14 at 50%)
/// match their displayed preview chance across all four realms.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class PercentChancesTests
{
    /// <summary>
    /// Feeds every integer from 0 to 99 to <see cref="Rand.NextRandomBool(int)"/> and verifies
    /// the exact number of <c>true</c> outcomes matches the clamped percentage.
    /// </summary>
    [TestCase(-5, 0)]
    [TestCase(0, 0)]
    [TestCase(1, 1)]
    [TestCase(10, 10)]
    [TestCase(50, 50)]
    [TestCase(55, 55)]
    [TestCase(99, 99)]
    [TestCase(100, 100)]
    [TestCase(105, 100)]
    public void NextRandomBool_Percent_EveryValueMatchesExactPercentage(int percent, int expectedTrueCount)
    {
        var sequence = new SequenceRandom(Enumerable.Range(0, 100));
        using (Rand.UseRandomForTests(sequence))
        {
            var staticTrueCount = 0;
            for (var i = 0; i < 100; i++)
            {
                if (Rand.NextRandomBool(percent))
                {
                    staticTrueCount++;
                }
            }

            Assert.That(staticTrueCount, Is.EqualTo(expectedTrueCount), $"Rand.NextRandomBool({percent})");
        }

        var randomizerSequence = new SequenceRandom(Enumerable.Range(0, 100));
        using (Rand.UseRandomForTests(randomizerSequence))
        {
            var randomizer = Rand.GetRandomizer();
            var randomizerTrueCount = 0;
            for (var i = 0; i < 100; i++)
            {
                if (randomizer.NextRandomBool(percent))
                {
                    randomizerTrueCount++;
                }
            }

            Assert.That(randomizerTrueCount, Is.EqualTo(expectedTrueCount), $"IRandomizer.NextRandomBool({percent})");
        }
    }

    /// <summary>
    /// Feeds every integer from 0 to <paramref name="basis"/> - 1 to <see cref="Rand.NextRandomBool(int, int)"/>
    /// and verifies the exact number of <c>true</c> outcomes.
    /// </summary>
    [TestCase(0, 10, 0)]
    [TestCase(1, 10, 1)]
    [TestCase(3, 10, 3)]
    [TestCase(10, 10, 10)]
    [TestCase(11, 10, 10)]
    [TestCase(-1, 10, 0)]
    public void NextRandomBool_ChanceAndBasis_EveryValueMatchesExactRatio(int chance, int basis, int expectedTrueCount)
    {
        var sequence = new SequenceRandom(Enumerable.Range(0, basis), basis);
        using (Rand.UseRandomForTests(sequence))
        {
            var trueCount = 0;
            for (var i = 0; i < basis; i++)
            {
                if (Rand.NextRandomBool(chance, basis))
                {
                    trueCount++;
                }
            }

            Assert.That(trueCount, Is.EqualTo(expectedTrueCount), $"Rand.NextRandomBool({chance}, {basis})");
        }
    }

    /// <summary>
    /// Verifies edge cases for <see cref="Rand.NextRandomBool(int, int)"/> when basis is non-positive.
    /// </summary>
    [Test]
    public void NextRandomBool_NonPositiveBasis_ReturnsFalse()
    {
        Assert.That(Rand.NextRandomBool(1, 0), Is.False);
        Assert.That(Rand.NextRandomBool(1, -5), Is.False);
    }

    /// <summary>
    /// Verifies across all four realms (Season 6.3, Season 9, Arena, Classic 0.97d) that Chaos Goblin item-level
    /// upgrades (+12 = 55%, +14 = 50% where available; +11 = 60% in Classic 0.97d) show the exact same
    /// chance in the preview as the real success count over all 100 random values 0..99.
    /// </summary>
    /// <param name="realm">The realm key.</param>
    /// <returns>A task.</returns>
    [TestCase("Season 6.3")]
    [TestCase("Season 9")]
    [TestCase("Arena")]
    [TestCase("Classic 0.97d")]
    public async Task ChaosMixes_AllFourRealms_ShownChanceEqualsRealChanceAsync(string realm)
    {
        var config = await CreateRealmConfigurationAsync(realm).ConfigureAwait(false);
        var chaosGoblin = config.Monsters.First(m => m.Number == 238);
        var swordDef = config.Items.First(i => i.Group == 0 && i.Number == 0);
        var chaosDef = config.Items.First(i => i.Name.ValueInNeutralLanguage == "Jewel of Chaos");
        var blessDef = config.Items.First(i => i.Name.ValueInNeutralLanguage == "Jewel of Bless");
        var soulDef = config.Items.First(i => i.Name.ValueInNeutralLanguage == "Jewel of Soul");

        (byte CraftingNumber, byte TargetLevel, byte ExpectedShownPercent)[] checks = realm == "Classic 0.97d"
            ? [(4, 11, 60)]
            : [(22, 12, 55), (49, 14, 50)];

        foreach (var (craftingNumber, targetLevel, expectedShownPercent) in checks)
        {
            var crafting = chaosGoblin.ItemCraftings.First(c => c.Number == craftingNumber);
            var settings = crafting.SimpleCraftingSettings!;
            Assert.That(settings.SuccessPercent, Is.EqualTo(expectedShownPercent), $"{realm} +{targetLevel} base SuccessPercent");

            var provider = new InMemoryPersistenceContextProvider();
            var mapInit = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
            var gameContext = new GameContext(config, provider, mapInit, NullLoggerFactory.Instance, new PlugInManager(null, NullLoggerFactory.Instance, null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
            mapInit.PlugInManager = gameContext.PlugInManager;
            mapInit.PathFinderPool = gameContext.PathFinderPool;

            var player = new TestPlayer(gameContext);
            await PlayerTestHelper.EnterWorldAsync(player, PlayerTestHelper.CreateCharacter(gameContext)).ConfigureAwait(false);
            player.OpenedNpc = new NonPlayerCharacter(new MonsterSpawnArea { MonsterDefinition = chaosGoblin, Quantity = 1 }, chaosGoblin, player.CurrentMap!);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);

            async Task SeedMixInputsAsync()
            {
                player.TemporaryStorage!.Clear();
                player.Inventory!.ItemStorage.Money = 100_000_000;

                var targetItem = player.PersistenceContext.CreateNew<Item>();
                targetItem.Definition = swordDef;
                targetItem.Level = (byte)(targetLevel - 1);
                targetItem.Durability = swordDef.Durability;
                Assert.That(await player.TemporaryStorage.AddItemAsync(targetItem).ConfigureAwait(false), Is.True);

                var chaos = player.PersistenceContext.CreateNew<Item>();
                chaos.Definition = chaosDef;
                chaos.Durability = 1;
                Assert.That(await player.TemporaryStorage.AddItemAsync(chaos).ConfigureAwait(false), Is.True);

                var jewelCount = targetLevel - 9;
                for (var j = 0; j < jewelCount; j++)
                {
                    var bless = player.PersistenceContext.CreateNew<Item>();
                    bless.Definition = blessDef;
                    bless.Durability = 1;
                    Assert.That(await player.TemporaryStorage.AddItemAsync(bless).ConfigureAwait(false), Is.True);

                    var soul = player.PersistenceContext.CreateNew<Item>();
                    soul.Definition = soulDef;
                    soul.Durability = 1;
                    Assert.That(await player.TemporaryStorage.AddItemAsync(soul).ConfigureAwait(false), Is.True);
                }
            }

            await SeedMixInputsAsync().ConfigureAwait(false);

            var craftAction = new ItemCraftAction();
            await craftAction.ShowCraftingPreviewAsync(player).ConfigureAwait(false);
            Assert.That(player.PreviewPlugIn.LastCrafting, Is.SameAs(crafting));
            Assert.That(player.PreviewPlugIn.LastSuccessRate, Is.EqualTo(expectedShownPercent), $"{realm} +{targetLevel} preview");

            var handler = new SimpleItemCraftingHandler(settings);
            var successCount = 0;
            var sequence = new SequenceRandom(Enumerable.Range(0, 100));
            using (Rand.UseRandomForTests(sequence))
            {
                for (var roll = 0; roll < 100; roll++)
                {
                    await SeedMixInputsAsync().ConfigureAwait(false);
                    var (result, _) = await handler.DoMixAsync(player, 0).ConfigureAwait(false);
                    if (result == CraftingResult.Success)
                    {
                        successCount++;
                    }
                }
            }

            Assert.That(successCount, Is.EqualTo(expectedShownPercent), $"{realm} +{targetLevel} real successes out of 100");
        }
    }

    /// <summary>
    /// Verifies that Jewel of Soul upgrades succeed on exact 50/100 (without Luck) and 75/100 (with Luck)
    /// when fed all 100 values 0..99.
    /// </summary>
    /// <param name="withLuck">Whether the target item has Luck.</param>
    /// <param name="expectedSuccessCount">The expected number of successes out of 100.</param>
    /// <returns>A task.</returns>
    [TestCase(false, 50)]
    [TestCase(true, 75)]
    public async Task SoulJewel_EveryValue_MatchesExactSuccessRateAsync(bool withLuck, int expectedSuccessCount)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var slotType = new Persistence.BasicModel.ItemSlotType();
        slotType.ItemSlots.Add(2);
        var armorDef = new Persistence.BasicModel.ItemDefinition { Number = 0, Group = 7, Width = 1, Height = 1, Durability = 20, MaximumItemLevel = 15, ItemSlot = slotType };
        var soulDef = new Persistence.BasicModel.ItemDefinition { Number = 14, Group = 14, Width = 1, Height = 1, Durability = 1 };
        var luckOption = new Persistence.BasicModel.ItemOptionDefinition();
        var luckPossible = new Persistence.BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.Luck };
        luckOption.PossibleOptions.Add(luckPossible);
        armorDef.PossibleItemOptions.Add(luckOption);

        var plugIn = new SoulJewelConsumeHandlerPlugIn();
        var successCount = 0;
        var sequence = new SequenceRandom(Enumerable.Range(0, 100));
        using (Rand.UseRandomForTests(sequence))
        {
            for (var i = 0; i < 100; i++)
            {
                player.Inventory!.Clear();
                var target = player.PersistenceContext.CreateNew<Item>();
                target.Definition = armorDef;
                target.Level = 6;
                target.Durability = 20;
                target.ItemSlot = 12;
                if (withLuck)
                {
                    var luckLink = player.PersistenceContext.CreateNew<ItemOptionLink>();
                    luckLink.ItemOption = luckPossible;
                    target.ItemOptions.Add(luckLink);
                }

                var soul = player.PersistenceContext.CreateNew<Item>();
                soul.Definition = soulDef;
                soul.Durability = 1;
                soul.ItemSlot = 20;

                await player.Inventory.AddItemAsync(12, target).ConfigureAwait(false);
                await player.Inventory.AddItemAsync(22, soul).ConfigureAwait(false);

                var consumed = await plugIn.ConsumeItemAsync(player, soul, target, FruitUsage.Undefined).ConfigureAwait(false);
                Assert.That(consumed, Is.True);
                if (target.Level == 7)
                {
                    successCount++;
                }
            }
        }

        Assert.That(successCount, Is.EqualTo(expectedSuccessCount));
    }

    private static async Task<GameConfiguration> CreateRealmConfigurationAsync(string realm)
    {
        var provider = new InMemoryPersistenceContextProvider();
        if (realm == "Classic 0.97d")
        {
            await new Persistence.Initialization.Version097d.DataInitialization(provider, NullLoggerFactory.Instance)
                .CreateInitialDataAsync(1, createTestAccounts: false)
                .ConfigureAwait(false);
            using var ctx = provider.CreateNewContext();
            return (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        }

        await new DataInitialization(provider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        if (realm == "Season 9")
        {
            var seasonNineUpdates = typeof(SeasonNineUpdatePlugInBase).Assembly.GetTypes()
                .Where(t => !t.IsAbstract && typeof(SeasonNineUpdatePlugInBase).IsAssignableFrom(t))
                .Select(t => (IConfigurationUpdatePlugIn)Activator.CreateInstance(
                    t,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                    binder: null,
                    args: [(Func<bool>)(() => true)],
                    culture: null)!)
                .OrderBy(u => u.UpdatedAt)
                .ToList();
            foreach (var update in seasonNineUpdates)
            {
                await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }
        else if (realm == "Arena")
        {
            IConfigurationUpdatePlugIn[] arenaUpdates =
            [
                new AddArenaHeraldUpdatePlugIn(),
                new ArenaGuardShopUpdatePlugIn(),
                new ArenaTitlesUpdatePlugIn(),
                new FixDuelArenaSafezoneMapUpdate(),
            ];
            foreach (var update in arenaUpdates)
            {
                await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        return config;
    }

    private sealed class SequenceRandom : Random
    {
        private readonly Queue<int> _values;
        private readonly int _targetBasis;

        public SequenceRandom(IEnumerable<int> values, int targetBasis = 100)
        {
            this._values = new Queue<int>(values);
            this._targetBasis = targetBasis;
        }

        public override int Next(int minValue, int maxValue)
        {
            if (minValue == 0 && maxValue == this._targetBasis && this._values.Count > 0)
            {
                return this._values.Dequeue();
            }

            return minValue;
        }
    }

    private sealed class TestPlayer : Player
    {
        public TestPlayer(IGameContext gameContext)
            : base(gameContext)
        {
        }

        public CapturingPreviewPlugIn PreviewPlugIn { get; } = new();

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
            => new TestViewContainer(this.PreviewPlugIn);

        private sealed class TestViewContainer(CapturingPreviewPlugIn previewPlugIn) : ICustomPlugInContainer<IViewPlugIn>
        {
            private readonly MockViewPlugInContainer _inner = new();

            public T GetPlugIn<T>()
                where T : class, IViewPlugIn
            {
                if (typeof(T) == typeof(IShowItemCraftingPreviewPlugIn))
                {
                    return (T)(object)previewPlugIn;
                }

                return this._inner.GetPlugIn<T>();
            }
        }
    }

    private sealed class CapturingPreviewPlugIn : IShowItemCraftingPreviewPlugIn
    {
        public ItemCrafting? LastCrafting { get; private set; }

        public byte LastSuccessRate { get; private set; }

        public ValueTask ShowCraftingPreviewAsync(ItemCrafting? crafting, byte successRate, int price)
        {
            this.LastCrafting = crafting;
            this.LastSuccessRate = successRate;
            return ValueTask.CompletedTask;
        }
    }
}
