// <copyright file="Batch22SiegeConsumablesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #22: atomic Siege pending rewards and tribute withdrawal, 6 consumable handler groups, Golden invasion defaults, and Illusion Temple default winner prize.</summary>
[TestFixture]
internal sealed class Batch22SiegeConsumablesTests
{
    /// <summary>Golden invasion defaults include all 10 Season 6+ golden monsters (493..502) for 19 total entries.</summary>
    [Test]
    public void GoldenInvasionDefaultsIncludeSeasonSixMonsters()
    {
        var golden = InvasionConfigurationDefaults.Golden;
        var ids = golden.Mobs.Select(m => m.MonsterId).ToHashSet();

        Assert.Multiple(() =>
        {
            Assert.That(golden.Mobs, Has.Count.EqualTo(19));
            for (ushort mob = 493; mob <= 502; mob++)
            {
                Assert.That(ids, Does.Contain(mob));
            }
        });
    }

    /// <summary>CastleSiegePendingRewardPlugIn delivers item and deletes pending row atomically.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CastleSiegePendingRewardDeliversAtomicallyAsync()
    {
        var world = new PlayerWorld();
        var rewardDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1, IsActive = true };
        world.Configuration.Items.Add(rewardDef);
        var (player, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        try
        {
            using (var seed = world.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, world.Configuration))
            {
                var row = seed.CreateNew<CastleSiegePendingReward>();
                row.CharacterId = player.SelectedCharacter!.Id;
                row.ItemDefinitionId = rewardDef.Id;
                await seed.SaveChangesAsync().ConfigureAwait(false);
            }

            await new CastleSiegePendingRewardPlugIn().PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

            using var check = world.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, world.Configuration);
            var remaining = (await check.GetAsync<CastleSiegePendingReward>().ConfigureAwait(false))
                .Where(r => r.CharacterId == player.SelectedCharacter.Id)
                .ToList();

            Assert.Multiple(() =>
            {
                Assert.That(player.Inventory!.Items.Any(i => i.Definition == rewardDef), Is.True);
                Assert.That(remaining, Is.Empty);
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Reset Fruits (13:54..13:58) refund up to 10 points when unequipped and refuse while wearing equipment.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ResetFruitsRefundAndEnforceUnequippedAsync()
    {
        var world = new PlayerWorld();
        world.Class.StatAttributes.Add(new Model.StatAttributeDefinition(Stats.BaseStrength, 20, true) { Id = Guid.NewGuid() });
        world.Class.StatAttributes.Add(new Model.StatAttributeDefinition(Stats.BaseAgility, 20, true) { Id = Guid.NewGuid() });
        world.Class.StatAttributes.Add(new Model.StatAttributeDefinition(Stats.BaseVitality, 20, true) { Id = Guid.NewGuid() });
        world.Class.StatAttributes.Add(new Model.StatAttributeDefinition(Stats.BaseEnergy, 20, true) { Id = Guid.NewGuid() });
        world.Class.StatAttributes.Add(new Model.StatAttributeDefinition(Stats.BaseLeadership, 20, true) { Id = Guid.NewGuid() });
        world.StoredValues.Add((Stats.BaseStrength, 35));
        world.StoredValues.Add((Stats.BaseAgility, 25));
        world.StoredValues.Add((Stats.BaseVitality, 20));
        world.StoredValues.Add((Stats.BaseEnergy, 30));
        world.StoredValues.Add((Stats.BaseLeadership, 32));

        var fruitDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 54, Width = 1, Height = 1, Durability = 1, IsActive = true };
        var swordDef = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 0,
            Number = 1,
            Width = 1,
            Height = 2,
            Durability = 20,
            IsActive = true,
            ItemSlot = new Model.ItemSlotType { ItemSlots = { 0 } },
        };
        world.Configuration.Items.Add(fruitDef);
        world.Configuration.Items.Add(swordDef);

        var (player, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        try
        {
            var fruit = NewItem(player, fruitDef);
            await player.Inventory!.AddItemAsync(12, fruit).ConfigureAwait(false);

            // Strength: 35 -> 25 (+10)
            var strOk = await new ResetStrengthFruitConsumeHandlerPlugIn().ConsumeItemAsync(player, fruit, null, FruitUsage.Undefined).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(strOk, Is.True);
                Assert.That(player.Attributes![Stats.BaseStrength], Is.EqualTo(25));
                Assert.That(player.SelectedCharacter!.LevelUpPoints, Is.EqualTo(10));
            });

            // Agility: 25 -> 20 (+5 capped by BaseValue 20)
            Assert.That(await new ResetAgilityFruitConsumeHandlerPlugIn().ConsumeItemAsync(player, fruit, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            Assert.That(player.Attributes![Stats.BaseAgility], Is.EqualTo(20));
            Assert.That(player.SelectedCharacter!.LevelUpPoints, Is.EqualTo(15));

            // Vitality: already at base -> refused
            Assert.That(await new ResetVitalityFruitConsumeHandlerPlugIn().ConsumeItemAsync(player, fruit, null, FruitUsage.Undefined).ConfigureAwait(false), Is.False);

            // Energy & Command work cleanly
            Assert.That(await new ResetEnergyFruitConsumeHandlerPlugIn().ConsumeItemAsync(player, fruit, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            Assert.That(await new ResetCommandFruitConsumeHandlerPlugIn().ConsumeItemAsync(player, fruit, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(player.Attributes![Stats.BaseEnergy], Is.EqualTo(20));
                Assert.That(player.Attributes[Stats.BaseLeadership], Is.EqualTo(22));
                Assert.That(player.SelectedCharacter!.LevelUpPoints, Is.EqualTo(35));
            });

            // Equipping an item refuses further reset fruits
            var sword = NewItem(player, swordDef, durability: 20);
            await player.Inventory.AddItemAsync(0, sword).ConfigureAwait(false);
            Assert.That(await new ResetStrengthFruitConsumeHandlerPlugIn().ConsumeItemAsync(player, fruit, null, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
            Assert.That(player.Attributes![Stats.BaseStrength], Is.EqualTo(25));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Santa Invitation (13:66) warps to Santa's Village (map 62), and refuses when map 62 is unavailable.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SantaInvitationWarpsToVillageAsync()
    {
        var world = new PlayerWorld();
        var invDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 66, Width = 1, Height = 1, Durability = 1, IsActive = true };
        world.Configuration.Items.Add(invDef);

        var (player, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        try
        {
            var inv = NewItem(player, invDef);
            await player.Inventory!.AddItemAsync(12, inv).ConfigureAwait(false);
            var handler = new SantaInvitationConsumeHandlerPlugIn();

            // Missing map 62 -> refused
            Assert.That(await handler.ConsumeItemAsync(player, inv, null, FruitUsage.Undefined).ConfigureAwait(false), Is.False);

            // Active map 62 with spawn gate -> warps
            var village = new Model.GameMapDefinition
            {
                Id = Guid.NewGuid(),
                Number = 62,
                IsActive = true,
                Name = "Santa Village",
                TerrainData = world.FirstMap.Definition.TerrainData,
            };
            village.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = village, X1 = 20, X2 = 20, Y1 = 20, Y2 = 20, IsSpawnGate = true });
            world.Configuration.Maps.Add(village);
            world.AddMap(new GameMap(village, logger: world.Logger));

            Assert.That(await handler.ConsumeItemAsync(player, inv, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That(player.CurrentMap?.Definition.Number, Is.EqualTo(62));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Talisman of Resurrection (13:69) saves anchor; Talisman of Mobility (13:70) saves on first use (unconsumed) and warps back on second use.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TalismansSaveAnchorAndReturnAsync()
    {
        var world = new PlayerWorld();
        var resDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 69, Width = 1, Height = 1, Durability = 1, IsActive = true };
        var mobDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 70, Width = 1, Height = 1, Durability = 1, IsActive = true };
        world.Configuration.Items.Add(resDef);
        world.Configuration.Items.Add(mobDef);
        world.FirstMap.Definition.IsActive = true;
        world.Configuration.Maps.Add(world.FirstMap.Definition);

        var (player, _) = await world.EnterAsync(world.Character(105, 110)).ConfigureAwait(false);
        try
        {
            var resItem = NewItem(player, resDef);
            var mobItem = NewItem(player, mobDef);
            await player.Inventory!.AddItemAsync(12, resItem).ConfigureAwait(false);
            await player.Inventory.AddItemAsync(13, mobItem).ConfigureAwait(false);

            var resHandler = new TalismanOfResurrectionConsumeHandlerPlugIn();
            Assert.That(await resHandler.ConsumeItemAsync(player, resItem, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            Assert.That(TalismanOfResurrectionConsumeHandlerPlugIn.GetSavedAnchor(player), Is.EqualTo((world.FirstMap.Definition.Number, new Point(105, 110))));
            TalismanOfResurrectionConsumeHandlerPlugIn.ClearAnchor(player);
            Assert.That(TalismanOfResurrectionConsumeHandlerPlugIn.GetSavedAnchor(player), Is.Null);

            var mobHandler = new TalismanOfMobilityConsumeHandlerPlugIn();
            Assert.That(await mobHandler.ConsumeItemAsync(player, mobItem, null, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
            Assert.That(TalismanOfMobilityConsumeHandlerPlugIn.GetSavedAnchor(player), Is.EqualTo((world.FirstMap.Definition.Number, new Point(105, 110))));

            await player.MoveAsync(new Point(120, 125)).ConfigureAwait(false);
            Assert.That(await mobHandler.ConsumeItemAsync(player, mobItem, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            Assert.That(player.Position, Is.EqualTo(new Point(105, 110)));
            Assert.That(TalismanOfMobilityConsumeHandlerPlugIn.GetSavedAnchor(player), Is.Null);
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Siege Potion (14:7) applies Bless Potion (7) at level 0 and Soul Potion (8) at level 1.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SiegePotionAppliesBlessAndSoulEffectsAsync()
    {
        var world = new PlayerWorld();
        var potionDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 7, Width = 1, Height = 1, Durability = 1, IsActive = true };
        world.Configuration.Items.Add(potionDef);

        var (player, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        try
        {
            var handler = new SiegePotionConsumeHandlerPlugIn();
            var bless = NewItem(player, potionDef, durability: 1, level: 0);
            var soul = NewItem(player, potionDef, durability: 1, level: 1);
            await player.Inventory!.AddItemAsync(12, bless).ConfigureAwait(false);
            await player.Inventory.AddItemAsync(13, soul).ConfigureAwait(false);

            Assert.That(await handler.ConsumeItemAsync(player, bless, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            Assert.That(player.MagicEffectList!.ActiveEffects.Any(e => e.Id == SiegePotionConsumeHandlerPlugIn.BlessPotionEffectNumber), Is.True);

            Assert.That(await handler.ConsumeItemAsync(player, soul, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            Assert.That(player.MagicEffectList.ActiveEffects.Any(e => e.Id == SiegePotionConsumeHandlerPlugIn.SoulPotionEffectNumber), Is.True);
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Jewel of Extension (14:160) extends timed items by +1 day or restores durability; Jewel of Elevation (14:161) raises level up to +15.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JewelOfExtensionAndElevationModifyTargetsAsync()
    {
        var world = new PlayerWorld { Random = new ScriptedRandomSource(0.59, 0) };
        var extDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 160, Width = 1, Height = 1, Durability = 1, IsActive = true };
        var elevDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 161, Width = 1, Height = 1, Durability = 1, IsActive = true };
        var gearDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 5, Width = 1, Height = 2, Durability = 50, IsActive = true };
        var harmonyDef = new Model.ItemOptionDefinition { Id = Guid.NewGuid() };
        var harmonyOpt = ModelBuilder.Option(HNMO.DataModel.Configuration.Items.ItemOptionTypes.HarmonyOption);
        harmonyOpt.Number = 1;
        harmonyOpt.Weight = 10;
        harmonyOpt.LevelType = HNMO.DataModel.Configuration.Items.LevelType.ItemLevel;
        harmonyOpt.LevelDependentOptions.Add(new Model.ItemOptionOfLevel { Id = Guid.NewGuid(), Level = 0, RequiredItemLevel = 0 });
        harmonyDef.PossibleOptions.Add(harmonyOpt);
        var luckyDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 8, Number = 67, Width = 2, Height = 3, Durability = 255, IsActive = true };
        luckyDef.PossibleItemOptions.Add(harmonyDef);
        world.Configuration.Items.Add(extDef);
        world.Configuration.Items.Add(elevDef);
        world.Configuration.Items.Add(gearDef);
        world.Configuration.Items.Add(luckyDef);

        var (player, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        try
        {
            var ext = NewItem(player, extDef);
            var elev = NewItem(player, elevDef);
            var timed = NewItem(player, gearDef, durability: 50, expires: world.Clock.UtcNow.AddHours(2));
            var worn = NewItem(player, gearDef, durability: 12, level: 14);
            var lucky = NewItem(player, luckyDef, durability: 12);
            await player.Inventory!.AddItemAsync(12, ext).ConfigureAwait(false);
            await player.Inventory.AddItemAsync(13, elev).ConfigureAwait(false);
            await player.Inventory.AddItemAsync(14, timed).ConfigureAwait(false);
            await player.Inventory.AddItemAsync(16, worn).ConfigureAwait(false);
            await player.Inventory.AddItemAsync(18, lucky).ConfigureAwait(false);

            var extHandler = new JewelOfExtensionConsumeHandlerPlugIn();
            Assert.That(await extHandler.ConsumeItemAsync(player, ext, timed, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
            Assert.That(await extHandler.ConsumeItemAsync(player, ext, worn, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
            Assert.That(worn.Durability, Is.EqualTo(12));

            Assert.That(await extHandler.ConsumeItemAsync(player, ext, lucky, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            Assert.That(lucky.Durability, Is.EqualTo(255));

            var elevHandler = new JewelOfElevationConsumeHandlerPlugIn();
            Assert.That(await elevHandler.ConsumeItemAsync(player, elev, worn, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
            Assert.That(worn.Level, Is.EqualTo(14));

            Assert.That(await elevHandler.ConsumeItemAsync(player, elev, lucky, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            Assert.That(lucky.ItemOptions.Any(o => o.ItemOption?.OptionType?.Id == HNMO.DataModel.Configuration.Items.ItemOptionTypes.HarmonyOption.Id), Is.True);
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Kalima ticket (13:48) handler matches key 13:48.</summary>
    [Test]
    public void KalimaTicketKeyIsGroup13Number48()
    {
        Assert.That(new KalimaTicketConsumeHandlerPlugIn().Key, Is.EqualTo(new ItemIdentifier(48, 13)));
    }

    private static Item NewItem(Player player, Model.ItemDefinition definition, double durability = 1, byte level = 0, DateTime? expires = null)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = durability;
        item.Level = level;
        item.ExpiresAtUtc = expires;
        return item;
    }
}
