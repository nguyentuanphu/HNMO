// <copyright file="GameplayMatrix2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Regression tests for GAME-110-ITEMS-DROPS-MATRIX-2:
/// IOL-004, IOL-005, IOL-014, IOL-016, JWL-002, JWL-003.
/// </summary>
[TestFixture]
public class GameplayMatrix2Tests
{
    private static readonly DateTime SydneyMidnight = new(2026, 11, 15, 13, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// IOL-004: ZenTimesResetNumber clamps computed Zen cost to [0, int.MaxValue] without integer overflow.
    /// </summary>
    [Test]
    public void Iol004_ResetEngineClampsZenTimesResetNumberToMaximumInventoryMoney()
    {
        var config = new ResetOptionsConfiguration
        {
            FileName = string.Empty,
            Tiers =
            [
                new ResetTier
                {
                    FromResets = 0,
                    ToResets = 100,
                    RequiredLevel = 300,
                    Zen = 1_000_000_000,
                    ZenTimesResetNumber = true,
                    Points = 100,
                    PointsMode = ResetPointsMode.Total,
                },
            ],
        };

        var engine = new ResetEngine(config, new ResetStore());
        var subject = new ResetSubject
        {
            CharacterId = "c-iol-004",
            Name = "Tester",
            Login = "tester",
            Level = 400,
            Resets = 4,
            Zen = int.MaxValue,
        };

        var plan = engine.PlanReset(subject, SydneyMidnight, ResetSource.Game);
        Assert.Multiple(() =>
        {
            Assert.That(plan.Result, Is.EqualTo(ResetResult.Ok));
            Assert.That(plan.Zen, Is.EqualTo(int.MaxValue));
        });
    }

    /// <summary>
    /// IOL-005: ClearStats == false with ResetPointsMode.Total does not duplicate already-invested stat points.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Iol005_ResetApplierTotalModeWithKeepStatsDoesNotDuplicatePointsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        var attributes = player.Attributes!;
        var strStat = ResetApplier.IncreasableStats(character).First(s => s.Attribute == Stats.BaseStrength);
        var baseStr = (int)strStat.BaseValue;

        // Invest 500 points into Strength (no ClearStats).
        attributes[Stats.BaseStrength] = baseStr + 500;

        var plan1 = new ResetPlan
        {
            ResetsAfter = 1,
            LevelAfter = 1,
            ClearStats = false,
            PointsMode = ResetPointsMode.Total,
            Points = 1_000,
        };

        ResetApplier.Apply(character, plan1, keepBuild: false, player.GameContext.ExperienceTable, a => attributes[a], (a, v) => attributes[a] = v);
        Assert.That(character.LevelUpPoints, Is.EqualTo(500));

        // Player invests the 500 free points (total 1,000 invested) and resets again for Total = 2,000.
        attributes[Stats.BaseStrength] = baseStr + 1_000;
        var plan2 = new ResetPlan
        {
            ResetsAfter = 2,
            LevelAfter = 1,
            ClearStats = false,
            PointsMode = ResetPointsMode.Total,
            Points = 2_000,
        };

        ResetApplier.Apply(character, plan2, keepBuild: false, player.GameContext.ExperienceTable, a => attributes[a], (a, v) => attributes[a] = v);
        Assert.That(character.LevelUpPoints, Is.EqualTo(1_000));

        // ClearStats == true still grants full Total points.
        var planCleared = new ResetPlan
        {
            ResetsAfter = 3,
            LevelAfter = 1,
            ClearStats = true,
            PointsMode = ResetPointsMode.Total,
            Points = 3_000,
        };

        ResetApplier.Apply(character, planCleared, keepBuild: false, player.GameContext.ExperienceTable, a => attributes[a], (a, v) => attributes[a] = v);
        Assert.Multiple(() =>
        {
            Assert.That((int)attributes[Stats.BaseStrength], Is.EqualTo(baseStr));
            Assert.That(character.LevelUpPoints, Is.EqualTo(3_000));
        });
    }

    /// <summary>
    /// IOL-016: PentagramActions.EquipAsync enforces player.CompliesRequirements(item) before equipping.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Iol016_PentagramEquipEnforcesItemRequirementsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var config = (await provider.CreateNewConfigurationContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var s9Config = new PlugInConfiguration
        {
            TypeId = typeof(SeasonNineSystemsPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { Enabled = true, PentagramEnabled = true, PentagramMaterialsEnabled = false }),
        };
        var mapInit = new MapInitializer(config, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(config, provider, mapInit, new NullLoggerFactory(), new PlugInManager(new[] { s9Config }, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;
        using var s9 = SeasonNineSystemsPlugIn.Get(gameContext) is { } s9PlugIn ? SeasonNineOverride(s9PlugIn) : null;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var characterClass = config.CharacterClasses.First();
        player.SelectedCharacter!.CharacterClass = characterClass;
        player.Attributes![Stats.Level] = 10;

        var pentagramDef = player.PersistenceContext.CreateNew<ItemDefinition>();
        pentagramDef.Group = 12;
        pentagramDef.Number = 210;
        pentagramDef.Width = 3;
        pentagramDef.Height = 3;
        pentagramDef.Durability = 1;
        pentagramDef.QualifiedCharacters.Add(characterClass);
        var levelReq = player.PersistenceContext.CreateNew<AttributeRequirement>();
        levelReq.Attribute = Stats.Level.GetPersistent(config);
        levelReq.MinimumValue = 300;
        pentagramDef.Requirements.Add(levelReq);
        config.Items.Add(pentagramDef);

        const byte bagSlot = PentagramTests.FirstBagSlot;
        var item = await PentagramTests.AddAsync(player, pentagramDef, bagSlot, PentagramElement.Fire).ConfigureAwait(false);

        var denied = await PentagramActions.EquipAsync(player, bagSlot).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(denied, Is.EqualTo(PentagramActionResult.InvalidItem));
            Assert.That(Pentagram.Worn(player), Is.Null);
            Assert.That(player.Inventory!.GetItem(bagSlot), Is.SameAs(item));
        });

        player.Attributes[Stats.Level] = 300;
        var allowed = await PentagramActions.EquipAsync(player, bagSlot).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(allowed, Is.EqualTo(PentagramActionResult.Ok));
            Assert.That(Pentagram.Worn(player), Is.SameAs(item));
            Assert.That(player.Inventory!.GetItem(bagSlot), Is.Null);
        });
    }

    /// <summary>
    /// JWL-002: HarmonyJewelConsumeHandlerPlugIn rejects socket items, and Season 6 socket weapons exclude HarmonyOptions.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Jwl002_HarmonyJewelRejectsSocketItemsAndSocketWeaponsExcludeHarmonyOptionsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(0, false).ConfigureAwait(false);
        var config = (await provider.CreateNewConfigurationContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var socketWeaponDef = config.Items.First(i => i.MaximumSockets > 0 && i.Group == 0);
        var normalWeaponDef = config.Items.First(i => i.MaximumSockets == 0 && i.Group == 0 && i.Number == 0);

        Assert.Multiple(() =>
        {
            Assert.That(socketWeaponDef.PossibleItemOptions.Any(o => o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.HarmonyOption)), Is.False);
            Assert.That(normalWeaponDef.PossibleItemOptions.Any(o => o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.HarmonyOption)), Is.True);
        });

        var handler = new TestableHarmonyHandler();
        var normalItem = new HNMO.Persistence.BasicModel.Item { Definition = normalWeaponDef, SocketCount = 0 };
        var socketByDef = new HNMO.Persistence.BasicModel.Item { Definition = socketWeaponDef, SocketCount = 0 };
        var socketByCount = new HNMO.Persistence.BasicModel.Item { Definition = normalWeaponDef, SocketCount = 3 };

        Assert.Multiple(() =>
        {
            Assert.That(handler.CanHaveOption(normalItem), Is.True);
            Assert.That(handler.CanHaveOption(socketByDef), Is.False);
            Assert.That(handler.CanHaveOption(socketByCount), Is.False);
        });
    }

    /// <summary>
    /// JWL-003: Mounting slot 3 first and then completing slots 0, 1, 2 still rolls SocketBonusOption once, and never twice.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Jwl003_MountSeedSphereChecksFirstThreeSlotsAndNeverRollsBonusTwiceAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(0, false).ConfigureAwait(false);
        var config = (await provider.CreateNewConfigurationContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var mapInit = new MapInitializer(config, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(config, provider, mapInit, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var socketWeaponDef = config.Items.First(i => i.Group == 0 && i.Number == 29 && i.MaximumSockets >= 5);
        var weapon = player.PersistenceContext.CreateNew<Item>();
        weapon.Definition = socketWeaponDef;
        weapon.SocketCount = 5;
        weapon.Durability = socketWeaponDef.Durability;

        var fireSeed = config.Items.First(i => i.Group == 12 && i.Number == 100);
        var lightningSeed = config.Items.First(i => i.Group == 12 && i.Number == 104);
        var iceSeed = config.Items.First(i => i.Group == 12 && i.Number == 102);

        var crafting = new TestableMountSeedSphereCrafting();
        using var alwaysRoll = Rand.UseRandomForTests(new FixedZeroRandom());

        // Mount slot 3 first (index 3 >= 3) -> no bonus yet.
        await crafting.MountAsync(player, weapon, fireSeed, socketSlot: 3).ConfigureAwait(false);
        Assert.That(weapon.ItemOptions.Count(o => o.ItemOption?.OptionType == ItemOptionTypes.SocketBonusOption), Is.EqualTo(0));

        // Mount slots 0, 1, 2 (Fire, Lightning, Ice) -> completing {0, 1, 2} rolls bonus once.
        await crafting.MountAsync(player, weapon, fireSeed, socketSlot: 0).ConfigureAwait(false);
        await crafting.MountAsync(player, weapon, lightningSeed, socketSlot: 1).ConfigureAwait(false);
        await crafting.MountAsync(player, weapon, iceSeed, socketSlot: 2).ConfigureAwait(false);
        Assert.That(weapon.ItemOptions.Count(o => o.ItemOption?.OptionType == ItemOptionTypes.SocketBonusOption), Is.EqualTo(1));

        // Mount slot 4 afterwards -> never rolls a second bonus option.
        await crafting.MountAsync(player, weapon, iceSeed, socketSlot: 4).ConfigureAwait(false);
        Assert.That(weapon.ItemOptions.Count(o => o.ItemOption?.OptionType == ItemOptionTypes.SocketBonusOption), Is.EqualTo(1));
    }

    /// <summary>
    /// IOL-014: Season 9 wings (12-262..268) attach Option, Wing, and Luck option sets, and Classic 0.97d is excluded.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Iol014_SeasonNineWingsAttachOptionWingAndLuckWhileClassicExcludedAsync()
    {
        var classicProvider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(classicProvider, new NullLoggerFactory()).CreateInitialDataAsync(0, false).ConfigureAwait(false);
        var classicCtx = classicProvider.CreateNewContext();
        var classicConfig = (await classicCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        await new SeasonNineOnlyItemsUpdatePlugIn(() => false).ApplyUpdateAsync(classicCtx, classicConfig).ConfigureAwait(false);
        Assert.That(classicConfig.Items.Any(i => i.Group == 12 && i.Number is >= 262 and <= 268), Is.False);

        var s9Provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(s9Provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var s9Ctx = s9Provider.CreateNewContext();
        var s9Config = (await s9Ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(s9Ctx, s9Config).ConfigureAwait(false);

        for (short number = 262; number <= 268; number++)
        {
            var wing = s9Config.Items.FirstOrDefault(i => i.Group == 12 && i.Number == number);
            Assert.That(wing, Is.Not.Null, $"Missing wing 12-{number}");
            Assert.Multiple(() =>
            {
                Assert.That(wing!.PossibleItemOptions.Any(o => o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.Option)), Is.True, $"12-{number} missing Option");
                Assert.That(wing.PossibleItemOptions.Any(o => o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.Wing)), Is.True, $"12-{number} missing Wing");
                Assert.That(wing.PossibleItemOptions.Any(o => o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.Luck)), Is.True, $"12-{number} missing Luck");
            });
        }
    }

    private sealed class TestableHarmonyHandler : HarmonyJewelConsumeHandlerPlugIn
    {
        public bool CanHaveOption(Item item) => this.ItemCanHaveOption(item);
    }

    private sealed class TestableMountSeedSphereCrafting : MountSeedSphereCrafting
    {
        public TestableMountSeedSphereCrafting()
            : base(new SimpleCraftingSettings())
        {
        }

        public ValueTask<List<Item>> MountAsync(Player player, Item socketItem, ItemDefinition seedSphereDef, byte socketSlot)
        {
            var seedSphere = player.PersistenceContext.CreateNew<Item>();
            seedSphere.Definition = seedSphereDef;
            seedSphere.Level = 0;

            var socketReq = new ItemCraftingRequiredItem { Reference = SocketItemReference };
            var sphereReq = new ItemCraftingRequiredItem { Reference = SeedSphereReference };
            var links = new List<CraftingRequiredItemLink>
            {
                new(new List<Item> { socketItem }, socketReq),
                new(new List<Item> { seedSphere }, sphereReq),
            };
            return this.CreateOrModifyResultItemsAsync(links, player, socketSlot, 100);
        }
    }

    private static IDisposable SeasonNineOverride(SeasonNineSystemsPlugIn plugIn)
    {
        var previous = plugIn.IsSeasonNineRealm;
        plugIn.IsSeasonNineRealm = () => true;
        return new ActionOnDispose(() => plugIn.IsSeasonNineRealm = previous);
    }

    private sealed class ActionOnDispose(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    private sealed class FixedZeroRandom : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
    }
}
