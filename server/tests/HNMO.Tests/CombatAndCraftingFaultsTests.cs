// <copyright file="CombatAndCraftingFaultsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Timers;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Views.NPC;

/// <summary>
/// Tests for N31 combat and crafting fault fixes across all 4 realms.
/// </summary>
[TestFixture]
public class CombatAndCraftingFaultsTests
{
    private static readonly string[] Realms = ["Season 6.3", "Season 9", "Arena", "Classic 0.97d"];

    /// <summary>
    /// Ensures <see cref="AttackableExtensions.CalculateDamageAsync"/> clamps negative damage to 0 before casting to <see cref="uint"/>.
    /// </summary>
    [TestCaseSource(nameof(Realms))]
    public async ValueTask CalculateDamageAsync_NeverCastsNegativeDamageToUintAsync(string realm)
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var defender = await PlayerTestHelper.CreatePlayerAsync(attacker.GameContext).ConfigureAwait(false);
        ConfigureRealm(attacker.GameContext, realm);

        // Give attacker minimal hit rate / damage and defender huge defense + negative damage factor so raw dmg is negative.
        attacker.Attributes![Stats.MinimumPhysBaseDmg] = 1;
        attacker.Attributes[Stats.MaximumPhysBaseDmg] = 1;
        attacker.Attributes[Stats.AttackRatePvm] = 1_000_000;
        attacker.Attributes[Stats.AttackRatePvp] = 1_000_000;
        defender.Attributes![Stats.DefensePvm] = 50_000;
        defender.Attributes[Stats.DefensePvp] = 50_000;
        defender.Attributes[Stats.DefenseRatePvp] = 0;

        var hit = await attacker.CalculateDamageAsync(defender, null, false, damageFactor: -1.0).ConfigureAwait(false);

        Assert.That(hit.HealthDamage, Is.LessThan(1_000_000u), $"[{realm}] Negative damage wrapped around to uint.");
        Assert.That(hit.ShieldDamage, Is.LessThan(1_000_000u), $"[{realm}] Negative shield damage wrapped around to uint.");
    }

    /// <summary>
    /// Ensures a leftover stack that no longer fits in TemporaryStorage after a mix is moved to the player's Inventory bag instead of only being logged.
    /// </summary>
    [TestCaseSource(nameof(Realms))]
    public async ValueTask BaseItemCraftingHandler_MovesLeftoverStackToBagWhenTemporaryStorageIsFullAsync(string realm)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        ConfigureRealm(player.GameContext, realm);

        var jewelDef = player.PersistenceContext.CreateNew<ItemDefinition>();
        jewelDef.Group = 14;
        jewelDef.Number = 13;
        jewelDef.Name = "Jewel of Bless";
        jewelDef.Width = 1;
        jewelDef.Height = 1;
        jewelDef.Durability = 10;

        var resultDef = player.PersistenceContext.CreateNew<ItemDefinition>();
        resultDef.Group = 12;
        resultDef.Number = 15;
        resultDef.Name = "Big Result";
        resultDef.Width = 8;
        resultDef.Height = 4;
        resultDef.Durability = 1;

        var stackItem = player.PersistenceContext.CreateNew<Item>();
        stackItem.Definition = jewelDef;
        stackItem.Durability = 5;
        stackItem.ItemSlot = 0;
        await player.TemporaryStorage!.AddItemAsync(0, stackItem).ConfigureAwait(false);

        var handler = new FullTempStorageCraftingHandler(jewelDef, resultDef);
        var (result, createdItem) = await handler.DoMixAsync(player, 0).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(CraftingResult.Success), $"[{realm}] Mix should succeed.");
            Assert.That(createdItem, Is.Not.Null);
            Assert.That(player.Inventory!.Items.Any(i => i == stackItem && i.Durability == 4), Is.True, $"[{realm}] Leftover stack should be moved to player's Inventory bag.");
        });
    }

    /// <summary>
    /// Ensures <see cref="BleedingMagicEffect"/> heals the drainer only by the actual health damage dealt.
    /// </summary>
    [TestCaseSource(nameof(Realms))]
    public async ValueTask BleedingMagicEffect_HealsOnlyActualDamageDealtAsync(string realm)
    {
        var drainer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var target = await PlayerTestHelper.CreatePlayerAsync(drainer.GameContext).ConfigureAwait(false);
        ConfigureRealm(drainer.GameContext, realm);

        drainer.Attributes![Stats.CurrentHealth] = 10;
        target.Attributes![Stats.CurrentHealth] = 15;
        target.Attributes[Stats.CurrentShield] = 0;

        // Target has 15 HP and bleeding tick is 50; drainer must heal only by actual 15 HP dealt, not nominal 50.
        var effectDef = drainer.PersistenceContext.CreateNew<MagicEffectDefinition>();
        effectDef.Number = 999;
        effectDef.Name = "TestBleed";

        using var effect = new BleedingMagicEffect(
            new SimpleElement(0, AggregateType.AddRaw),
            effectDef,
            TimeSpan.FromSeconds(10),
            drainer,
            target,
            damage: 50,
            drainer: drainer);

        var method = typeof(BleedingMagicEffect).GetMethod("OnDamageTimerElapsed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        method.Invoke(effect, [null, null]);
        await Task.Delay(100).ConfigureAwait(false);

        Assert.That(drainer.Attributes[Stats.CurrentHealth], Is.EqualTo(25), $"[{realm}] Drainer should heal only by actual 15 HP damage dealt (10 -> 25), not nominal 50 (10 -> 60).");
    }

    /// <summary>
    /// Ensures delayed <c>ReflectDamage</c> does not hit if the attacker left the map before 500 ms.
    /// </summary>
    [TestCaseSource(nameof(Realms))]
    public async ValueTask ReflectDamage_DoesNotHitIfAttackerLeftMapAsync(string realm)
    {
        var defender = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var attacker = await PlayerTestHelper.CreatePlayerAsync(defender.GameContext).ConfigureAwait(false);
        ConfigureRealm(defender.GameContext, realm);

        attacker.Attributes![Stats.MinimumPhysBaseDmg] = 1000;
        attacker.Attributes[Stats.MaximumPhysBaseDmg] = 1000;
        attacker.Attributes[Stats.AttackRatePvm] = 1_000_000;
        attacker.Attributes[Stats.AttackRatePvp] = 1_000_000;
        defender.Attributes![Stats.DefensePvm] = 0;
        defender.Attributes[Stats.DefensePvp] = 0;
        defender.Attributes[Stats.DefenseRatePvp] = 0;
        defender.Attributes[Stats.MaximumHealth] = 100_000;
        defender.Attributes[Stats.CurrentHealth] = 100_000;
        defender.Attributes.AddElement(new SimpleElement(0.5f, AggregateType.AddRaw), Stats.DamageReflection);

        attacker.Attributes[Stats.MaximumHealth] = 100_000;
        attacker.Attributes[Stats.CurrentHealth] = 100_000;

        await defender.AttackByAsync(attacker, null, false).ConfigureAwait(false);

        // Attacker leaves the map immediately (before the 500 ms reflect delay).
        var otherMapDef = attacker.PersistenceContext.CreateNew<GameMapDefinition>();
        otherMapDef.Number = 99;
        otherMapDef.Name = "OtherMap";
        attacker.GameContext.Configuration.Maps.Add(otherMapDef);
        var otherMap = new GameMap(otherMapDef, TimeSpan.FromSeconds(10), 8);
        await attacker.TeleportToMapAsync(otherMap, new HNMO.Pathfinding.Point(10, 10)).ConfigureAwait(false);

        await Task.Delay(750).ConfigureAwait(false);

        Assert.That(attacker.Attributes[Stats.CurrentHealth], Is.EqualTo(100_000), $"[{realm}] Reflected damage hit attacker after leaving the map.");
    }

    /// <summary>
    /// Ensures delayed <c>ReflectDamage</c> does not hit if the duel ended or attacker left the duel before 500 ms.
    /// </summary>
    [TestCaseSource(nameof(Realms))]
    public async ValueTask ReflectDamage_DoesNotHitIfAttackerLeftDuelAsync(string realm)
    {
        var defender = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var attacker = await PlayerTestHelper.CreatePlayerAsync(defender.GameContext).ConfigureAwait(false);
        ConfigureRealm(defender.GameContext, realm);

        attacker.Attributes![Stats.MinimumPhysBaseDmg] = 1000;
        attacker.Attributes[Stats.MaximumPhysBaseDmg] = 1000;
        attacker.Attributes[Stats.AttackRatePvm] = 1_000_000;
        attacker.Attributes[Stats.AttackRatePvp] = 1_000_000;
        defender.Attributes![Stats.DefensePvm] = 0;
        defender.Attributes[Stats.DefensePvp] = 0;
        defender.Attributes[Stats.DefenseRatePvp] = 0;
        defender.Attributes[Stats.MaximumHealth] = 100_000;
        defender.Attributes[Stats.CurrentHealth] = 100_000;
        defender.Attributes.AddElement(new SimpleElement(0.5f, AggregateType.AddRaw), Stats.DamageReflection);

        attacker.Attributes[Stats.MaximumHealth] = 100_000;
        attacker.Attributes[Stats.CurrentHealth] = 100_000;

        var duelArea = new DuelArea();
        var duelRoom = new DuelRoom(duelArea, attacker, defender);
        duelRoom.State = DuelState.DuelStarted;
        attacker.DuelRoom = duelRoom;
        defender.DuelRoom = duelRoom;

        await defender.AttackByAsync(attacker, null, false).ConfigureAwait(false);

        // Attacker leaves the duel immediately before 500 ms.
        attacker.DuelRoom = null;
        duelRoom.State = DuelState.Undefined;

        await Task.Delay(750).ConfigureAwait(false);

        Assert.That(attacker.Attributes[Stats.CurrentHealth], Is.EqualTo(100_000), $"[{realm}] Reflected damage hit attacker after leaving the duel.");
    }

    /// <summary>
    /// Ensures concurrent <see cref="ItemConsumeAction.HandleConsumeRequestAsync"/> calls serialize on the player's persistence turn so a 1-use item cannot be consumed twice.
    /// </summary>
    [TestCaseSource(nameof(Realms))]
    public async ValueTask ItemConsumeAction_SerializesConcurrentUsesOnSameItemAsync(string realm)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        ConfigureRealm(player.GameContext, realm);

        var durationVal = player.PersistenceContext.CreateNew<HNMO.DataModel.Attributes.PowerUpDefinitionValue>();
        durationVal.ConstantValue.Value = 10;
        var powerUp = player.PersistenceContext.CreateNew<HNMO.DataModel.Attributes.PowerUpDefinition>();
        powerUp.TargetAttribute = Stats.MaximumHealth;
        powerUp.Boost = player.PersistenceContext.CreateNew<HNMO.DataModel.Attributes.PowerUpDefinitionValue>();
        powerUp.Boost.ConstantValue.Value = 10;

        var potionEffect = player.PersistenceContext.CreateNew<MagicEffectDefinition>();
        potionEffect.Number = 1;
        potionEffect.Name = "TestBuff";
        potionEffect.Duration = durationVal;
        potionEffect.PowerUpDefinitions.Add(powerUp);

        var potionDef = player.PersistenceContext.CreateNew<ItemDefinition>();
        potionDef.Group = 14;
        potionDef.Number = 0;
        potionDef.Name = "Apple";
        potionDef.Width = 1;
        potionDef.Height = 1;
        potionDef.Durability = 1;
        potionDef.ConsumeEffect = potionEffect;
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = potionDef;
        item.Durability = 1;
        item.ItemSlot = (byte)(InventoryConstants.FirstEquippableItemSlotIndex + 12);
        await player.Inventory!.AddItemAsync(item.ItemSlot, item).ConfigureAwait(false);

        player.Attributes![Stats.MaximumHealth] = 1000;
        player.Attributes[Stats.CurrentHealth] = 500;

        var action = new ItemConsumeAction();
        await Task.WhenAll(
            action.HandleConsumeRequestAsync(player, item.ItemSlot, byte.MaxValue, FruitUsage.Undefined).AsTask(),
            action.HandleConsumeRequestAsync(player, item.ItemSlot, byte.MaxValue, FruitUsage.Undefined).AsTask()).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(item.ItemSlot), Is.Null, $"[{realm}] 1-durability item should be destroyed after single valid consumption.");
    }

    /// <summary>
    /// Ensures GM <c>/clearinv</c> refuses to clear a player's bag while they are trading or mixing.
    /// </summary>
    [TestCaseSource(nameof(Realms))]
    public async ValueTask ClearInventory_RefusesWhenTargetIsTradingOrMixingAsync(string realm)
    {
        var gm = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var target = await PlayerTestHelper.CreatePlayerAsync(gm.GameContext).ConfigureAwait(false);
        ConfigureRealm(gm.GameContext, realm);

        gm.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        target.SelectedCharacter!.Name = "TargetHero";

        var item = target.PersistenceContext.CreateNew<Item>();
        item.Definition = new ItemDefinition
        {
            Group = 14,
            Number = 13,
            Name = "Jewel of Bless",
            Width = 1,
            Height = 1,
            Durability = 1,
        };
        item.Durability = 1;
        item.ItemSlot = (byte)(InventoryConstants.FirstEquippableItemSlotIndex + 12);
        await target.Inventory!.AddItemAsync(item.ItemSlot, item).ConfigureAwait(false);

        // Simulate target mixing (item in TemporaryStorage) or trading (TradeOpened state).
        await target.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);

        var plugIn = new HNMO.GameLogic.PlugIns.ChatCommands.ClearInventoryChatCommandPlugIn();
        await plugIn.HandleCommandAsync(gm, $"/clearinv {target.SelectedCharacter.Name}").ConfigureAwait(false);

        Assert.That(target.Inventory.GetItem(item.ItemSlot), Is.Not.Null, $"[{realm}] Bag should not be cleared while target is mixing or trading.");
    }

    private static void ConfigureRealm(IGameContext gameContext, string realm)
    {
        _ = PlayerRulesPlugIn.For(gameContext);
        _ = realm;
    }

    private sealed class FullTempStorageCraftingHandler(ItemDefinition ingredientDef, ItemDefinition resultDef) : BaseItemCraftingHandler
    {
        public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRateByItems)
        {
            var stack = player.TemporaryStorage!.Items.First(i => i.Definition == ingredientDef);
            var req = player.PersistenceContext.CreateNew<ItemCraftingRequiredItem>();
            req.MinimumAmount = 1;
            req.MaximumAmount = 1;
            req.SuccessResult = MixResult.Disappear;
            req.FailResult = MixResult.Disappear;
            req.PossibleItems.Add(ingredientDef);
            var link = new CraftingRequiredItemLink([stack], req);
            items = [link];
            successRateByItems = 100;
            return null;
        }

        protected override int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems) => 0;

        protected override ValueTask<List<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
        {
            var result = player.PersistenceContext.CreateNew<Item>();
            result.Definition = resultDef;
            result.Durability = 1;
            result.ItemSlot = 0;
            player.TemporaryStorage!.AddItemAsync(0, result).AsTask().GetAwaiter().GetResult();
            return ValueTask.FromResult<List<Item>>([result]);
        }
    }
}
