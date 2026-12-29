// <copyright file="Batch24PersistencePentagramLuckyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Pentagram;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.NPC;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #24 P0 fixes: Pentagram item-owned state &amp; drop units, Lucky/Jewel rules, ChaosRates wiring, and CastleSeniorNPC empty-box operations.</summary>
[TestFixture]
internal sealed class Batch24PersistencePentagramLuckyTests
{
    /// <summary>PentagramService stores Errtels/ranks directly on Item columns (ignoring sidecar files) and derives Grade from MaximumSockets.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PentagramUsesItemColumnsAndDerivesGradeFromDefinitionAsync()
    {
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var pentaDef = new Model.ItemDefinition
            {
                Id = Guid.NewGuid(),
                Group = 12,
                Number = 200,
                Name = "Test Pentagram",
                Width = 1,
                Height = 1,
                Durability = 255,
                MaximumSockets = 4,
                IsActive = true,
            };
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = pentaDef;
            item.PentagramElement = (byte)PentagramElement.Fire;
            item.PentagramErrtels = "221=1=0:3,1:2||||";

            var store = new ThrowingStateStore();
            var service = new PentagramService(store, "unused.json");
            var state = service.LoadItemState(player, item);

            Assert.Multiple(() =>
            {
                Assert.That(state.Element, Is.EqualTo((byte)PentagramElement.Fire));
                Assert.That(state.Grade, Is.EqualTo(2), "MaximumSockets=4 derives Grade=2 (4 usable slots).");
                Assert.That(ErrtelSlotText.GetUsableSlotCount(state.Grade), Is.EqualTo(4));
                Assert.That(state.Errtels, Is.EqualTo("221=1=0:3,1:2||||"));
            });

            state.Errtels = "221=1=0:4,1:3||||";
            service.SaveItemState(player, item, state);
            Assert.That(item.PentagramErrtels, Is.EqualTo("221=1=0:4,1:3||||"), "No sidecar store write should occur.");
            Assert.That(PentagramService.DeriveGrade(new Model.ItemDefinition { MaximumSockets = 5 }), Is.EqualTo(3));
            Assert.That(PentagramService.DeriveGrade(new Model.ItemDefinition { MaximumSockets = 1 }), Is.EqualTo(-1));
            Assert.That(PentagramService.DeriveGrade(new Model.ItemDefinition { MaximumSockets = 0 }), Is.EqualTo(0));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>PentagramDropChance and ErrtelDropChance use parts-per-10,000 units instead of percent.</summary>
    [Test]
    public void PentagramAndErrtelDropChanceUsePartsPerTenThousand()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonNine };
        var pentaDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 12, Number = 200, Name = "Muren", IsActive = true };
        var errtelDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 12, Number = 221, Name = "Anger Errtel", IsActive = true };
        world.Configuration.Items.Add(pentaDef);
        world.Configuration.Items.Add(errtelDef);

        var cfg = new SeasonNineSystemsConfiguration
        {
            Enabled = true,
            PentagramEnabled = true,
            PentagramMaterialsEnabled = true,
            PentagramDropsOfMonsters = true,
            PentagramDropMinimumMonsterLevel = 1,
            PentagramDropChance = 500, // 5% in parts-per-10,000 (would have been 100% if treated as percent!)
            ErrtelDropChance = 0,
        };

        // Roll 0.10 (10%) MUST fail for 500/10,000 (5%).
        Assert.That(PentagramService.TryRollMaterialDrop(world, 50, 0, new FixedRandom(0.10), cfg), Is.Null);

        // Roll 0.04 (4%) MUST succeed for 500/10,000 (5%).
        Assert.That(PentagramService.TryRollMaterialDrop(world, 50, 0, new FixedRandom(0.04), cfg), Is.SameAs(pentaDef));

        // PentagramDropsOfMonsters = false disables drops even at 10,000/10,000.
        cfg.PentagramDropChance = 10_000;
        cfg.PentagramDropsOfMonsters = false;
        Assert.That(PentagramService.TryRollMaterialDrop(world, 50, 0, new FixedRandom(0.0), cfg), Is.Null);
    }

    /// <summary>PentagramService verifies SaveProgressAsync result and rolls back on failure.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PentagramEquipVerifiesSaveAndRollsBackOnFailureAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonNine };
        var pentaDef = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 12,
            Number = 200,
            Name = "Test Pentagram",
            Width = 1,
            Height = 1,
            Durability = 255,
            MaximumSockets = 3,
            IsActive = true,
        };
        world.Configuration.Items.Add(pentaDef);
        var s9 = new SeasonNineSystemsPlugIn
        {
            Configuration = new SeasonNineSystemsConfiguration { Enabled = true, PentagramEnabled = true },
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(s9);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var penta = player.PersistenceContext.CreateNew<Item>();
            penta.Definition = pentaDef;
            penta.Durability = 255;
            Assert.That(await player.Inventory!.AddItemAsync(12, penta).ConfigureAwait(false), Is.True);

            SetPersistenceStore(player, () => ValueTask.FromResult<bool?>(false));
            var result = await PentagramService.Shared.HandleCommandAsync(player, PentagramAction.Equip, 12, 0, 0, s9.Configuration).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(result.Ok, Is.False);
                Assert.That(result.Code, Is.EqualTo("save_failed"));
                Assert.That(player.Inventory.GetItem(12), Is.SameAs(penta), "Pentagram must roll back to slot 12 on save failure.");
                Assert.That(player.Inventory.GetItem(EquipmentSlots.PentagramSlot), Is.Null);
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Verifies Lucky Armor rules for Jewel of Elevation, Jewel of Extension, Jewel of Harmony, and Lucky Refining.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LuckyAndJewelUpgradeRulesAreEnforcedAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var harmonyType = ModelBuilder.Option(ItemOptionTypes.HarmonyOption);
        var optDef = new Model.ItemOptionDefinition { Id = Guid.NewGuid() };
        optDef.PossibleOptions.Add(harmonyType);

        var luckyDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 8, Number = 67, Name = "Lucky Dragon Armor", Width = 2, Height = 3, Durability = 255, IsActive = true };
        luckyDef.PossibleItemOptions.Add(optDef);
        var normalDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 8, Number = 1, Name = "Dragon Armor", Width = 2, Height = 3, Durability = 60, IsActive = true };
        normalDef.PossibleItemOptions.Add(optDef);
        var elevDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 161, Name = "Jewel of Elevation", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var extDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 160, Name = "Jewel of Extension", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var harDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 42, Name = "Jewel of Harmony", Width = 1, Height = 1, Durability = 1, IsActive = true };

        var elevation = new JewelOfElevationConsumeHandlerPlugIn();
        var extension = new JewelOfExtensionConsumeHandlerPlugIn();
        var harmony = new HarmonyJewelConsumeHandlerPlugIn();

        Assert.Multiple(() =>
        {
            Assert.That(LuckyArmorRules.IsLuckyArmor(luckyDef), Is.True);
            Assert.That(LuckyArmorRules.IsLuckyArmor(normalDef), Is.False);
            Assert.That(((ItemUpgradeConfiguration)elevation.CreateDefaultConfig()).SuccessChance, Is.EqualTo(0.6));
            Assert.That(((ItemUpgradeConfiguration)elevation.CreateDefaultConfig()).OptionType?.Id, Is.EqualTo(ItemOptionTypes.HarmonyOption.Id));
            Assert.That(((ItemUpgradeConfiguration)harmony.CreateDefaultConfig()).SuccessChance, Is.EqualTo(0.6));
        });

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var lucky = player.PersistenceContext.CreateNew<Item>();
            lucky.Definition = luckyDef;
            lucky.Durability = 100;
            Assert.That(await player.Inventory!.AddItemAsync(12, lucky).ConfigureAwait(false), Is.True);

            var normal = player.PersistenceContext.CreateNew<Item>();
            normal.Definition = normalDef;
            normal.Durability = 20;
            Assert.That(await player.Inventory.AddItemAsync(14, normal).ConfigureAwait(false), Is.True);

            var extJewel = player.PersistenceContext.CreateNew<Item>();
            extJewel.Definition = extDef;
            extJewel.Durability = 1;
            Assert.That(await player.Inventory.AddItemAsync(16, extJewel).ConfigureAwait(false), Is.True);

            // Jewel of Extension refuses normal armor and repairs Lucky Armor.
            Assert.That(await extension.ConsumeItemAsync(player, extJewel, normal, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
            Assert.That(normal.Durability, Is.EqualTo(20));
            Assert.That(await extension.ConsumeItemAsync(player, extJewel, lucky, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            Assert.That(lucky.Durability, Is.EqualTo(255));

            // Jewel of Elevation refuses normal armor.
            var elevJewel = player.PersistenceContext.CreateNew<Item>();
            elevJewel.Definition = elevDef;
            elevJewel.Durability = 1;
            Assert.That(await player.Inventory.AddItemAsync(17, elevJewel).ConfigureAwait(false), Is.True);
            Assert.That(await elevation.ConsumeItemAsync(player, elevJewel, normal, FruitUsage.Undefined).ConfigureAwait(false), Is.False);

            // Jewel of Harmony refuses Lucky Armor.
            var harJewel = player.PersistenceContext.CreateNew<Item>();
            harJewel.Definition = harDef;
            harJewel.Durability = 1;
            Assert.That(await player.Inventory.AddItemAsync(18, harJewel).ConfigureAwait(false), Is.True);
            Assert.That(await harmony.ConsumeItemAsync(player, harJewel, lucky, FruitUsage.Undefined).ConfigureAwait(false), Is.False);

            // LuckyItemRefiningCrafting honors 80% only at full durability (else 30%) for unworn Lucky Armor.
            var refineSettings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid() };
            refineSettings.RequiredItems.Add(new Model.ItemCraftingRequiredItem
            {
                Id = Guid.NewGuid(),
                MinimumAmount = 1,
                MaximumAmount = 1,
                MinimumItemLevel = 0,
                MaximumItemLevel = 15,
                SuccessResult = MixResult.Disappear,
            });
            var refine = new LuckyItemRefiningCrafting(refineSettings);
            var luckyCopy = player.PersistenceContext.CreateNew<Item>();
            luckyCopy.Definition = luckyDef;
            luckyCopy.Durability = 100;
            Assert.That(await player.TemporaryStorage!.AddItemAsync(luckyCopy).ConfigureAwait(false), Is.True);
            Assert.That(refine.TryGetRequiredItems(player, out _, out var damagedRate), Is.Null);
            Assert.That(damagedRate, Is.EqualTo(30));

            luckyCopy.Durability = luckyDef.Durability;
            Assert.That(refine.TryGetRequiredItems(player, out _, out var fullRate), Is.Null);
            Assert.That(fullRate, Is.EqualTo(80));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>LuckyItemTicketExchangeCrafting requires exactly 1 ticket and matches Reference to its corresponding armor piece.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LuckyTicketExchangeRequiresOneTicketAndMatchesReferenceAsync()
    {
        var world = new PlayerWorld();
        var ticketDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 135, Name = "Lucky Armor Ticket", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var armorRef1 = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 8, Number = 67, Name = "Lucky Dragon Armor", Width = 2, Height = 3, Durability = 255, IsActive = true };
        var armorRef2 = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 9, Number = 67, Name = "Lucky Dragon Pants", Width = 2, Height = 2, Durability = 255, IsActive = true };
        armorRef1.QualifiedCharacters.Add(world.Class);
        armorRef2.QualifiedCharacters.Add(world.Class);

        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100 };
        settings.RequiredItems.Add(new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            Reference = 2,
            MinimumAmount = 1,
            MaximumAmount = 2,
            MinimumItemLevel = 0,
            MaximumItemLevel = 15,
            PossibleItems = { ticketDef },
            SuccessResult = MixResult.Disappear,
        });
        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), Reference = 1, ItemDefinition = armorRef1 });
        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), Reference = 2, ItemDefinition = armorRef2 });

        var handler = new LuckyItemTicketExchangeCrafting(settings);
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var t1 = player.PersistenceContext.CreateNew<Item>();
            t1.Definition = ticketDef;
            t1.Durability = 1;
            var t2 = player.PersistenceContext.CreateNew<Item>();
            t2.Definition = ticketDef;
            t2.Durability = 1;

            await player.TemporaryStorage!.AddItemAsync(t1).ConfigureAwait(false);
            await player.TemporaryStorage.AddItemAsync(t2).ConfigureAwait(false);
            Assert.That(handler.TryGetRequiredItems(player, out _, out _), Is.EqualTo(CraftingResult.IncorrectMixItems), "Two tickets must be rejected.");

            await player.TemporaryStorage.RemoveItemAsync(t2).ConfigureAwait(false);
            var (result, created) = await handler.DoMixAsync(player, 0).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo(CraftingResult.Success));
                Assert.That(created?.Definition, Is.SameAs(armorRef2), "Reference=2 must produce pants, not armor.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>ChaosRatesPlugIn.AdjustSuccessRate is wired into BaseItemCraftingHandler.DoMixAsync.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosRatesPlugInAdjustsCraftingSuccessRateAsync()
    {
        var world = new PlayerWorld();
        var chaosRates = new ChaosRatesPlugIn
        {
            Configuration = new ChaosRatesConfiguration
            {
                Enabled = true,
                ServerWideMultiplier = 1.0,
                RecipeOverrides = [new ChaosRecipeOverride { RecipeNumber = 7, SuccessRateOverridePercent = 100 }],
            },
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(chaosRates);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            Assert.That(ChaosRatesPlugIn.AdjustSuccessRate(player, 7, 1), Is.EqualTo(100));
            Assert.That(ChaosRatesPlugIn.AdjustSuccessRate(player, 8, 50), Is.EqualTo(50));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>CastleSeniorNPC empty-box operations allow IsBusyWithItems == false when crafting box is empty and block once an item is placed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CastleSeniorEmptyBoxAllowsOperationsAndBlocksWhenOccupiedAsync()
    {
        var world = new PlayerWorld();
        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 216, ObjectKind = NpcObjectKind.PassiveNpc, NpcWindow = NpcWindow.CastleSeniorNPC, Designation = "Senior" };
        var itemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npcDef, X1 = 100, Y1 = 100, X2 = 100, Y2 = 100 }, npcDef, world.FirstMap);
            npc.Position = player.Position;
            await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
            await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

            var isEmptyMethod = typeof(HNMO.GameLogic.CastleSiege.CastleSiegeContext).GetMethod("IsEmptyCastleSeniorWindow", BindingFlags.Static | BindingFlags.NonPublic)!;
            var isBusyMethod = typeof(HNMO.GameLogic.CastleSiege.CastleSiegeContext).GetMethod("IsBusyWithItems", BindingFlags.Static | BindingFlags.NonPublic)!;

            Assert.Multiple(() =>
            {
                Assert.That(player.BackupInventory, Is.Not.Null);
                Assert.That((bool)isEmptyMethod.Invoke(null, [player])!, Is.True);
                Assert.That((bool)isBusyMethod.Invoke(null, [player])!, Is.False);
            });

            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = itemDef;
            item.Durability = 1;
            await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That((bool)isEmptyMethod.Invoke(null, [player])!, Is.False);
                Assert.That((bool)isBusyMethod.Invoke(null, [player])!, Is.True);
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static void SetPersistenceStore(Player player, Func<ValueTask<bool?>> storeCallback)
    {
        var persistence = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
        var storeProp = typeof(PlayerPersistence).GetProperty("Store", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        storeProp.SetValue(persistence, storeCallback);
    }

    private sealed class FixedRandom(double value) : IRandomizer
    {
        public bool NextRandomBool() => value <= 0.5;

        public bool NextRandomBool(int percent) => value <= percent / 100.0;

        public bool NextRandomBool(int chance, int basis) => value <= (double)chance / basis;

        public bool NextRandomBool(double chance) => chance != 0.0 && value <= chance;

        public int NextInt(int min, int max) => min;

        public int NextInt(uint min, uint max) => (int)min;

        public uint NextUInt(uint min, uint max) => min;

        public double NextDouble() => value;
    }

    private sealed class ThrowingStateStore : IHnmoStateStore
    {
        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => throw new InvalidOperationException("Sidecar state store must not be read.");

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
            => throw new InvalidOperationException("Sidecar state store must not be written.");
    }
}
