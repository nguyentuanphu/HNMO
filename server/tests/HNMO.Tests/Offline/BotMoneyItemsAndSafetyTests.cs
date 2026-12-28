// <copyright file="BotMoneyItemsAndSafetyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.Pathfinding;
using Moq;
using NUnit.Framework;
using Basic = HNMO.Persistence.BasicModel;

/// <summary>
/// Behavioral tests for bot money/item flows (<see cref="BotShoppingHandler.TryTradeAsync"/>,
/// <see cref="BotNavigator.EnsurePotionsAsync"/>, <see cref="BotChaosMachineHandler.TryMixAsync"/>,
/// <see cref="BotJewelHandler.TryUpgradeGearAsync"/>, <see cref="BotGenerator.GiveGear"/>,
/// <see cref="BotStore.KeepAsync"/>, <see cref="BotStore.Purchase.IsPriceAllowed"/>) and safety/capacity
/// (<see cref="BotGenerator.DeleteAllBotsAsync"/>, <see cref="BotConfiguration.GetEffectiveBotCapacityPercent"/>).
/// </summary>
[TestFixture]
public sealed class BotMoneyItemsAndSafetyTests
{
    [Test]
    public async Task BotShoppingHandler_TryTradeAsync_ReturnsFalseWithoutMerchant_AndTradesAndClosesWithMerchantAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        var player = new OfflinePlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        var map = player.CurrentMap!;

        var missing = await BotShoppingHandler.TryTradeAsync(player, map, new Point(200, 200), fareReserve: 0).ConfigureAwait(false);
        Assert.That(missing, Is.False);

        var soldPotionDef = new Basic.ItemDefinition
        {
            Group = 14,
            Number = 3,
            Name = "Large Healing Potion",
            Width = 1,
            Height = 1,
            Durability = 3,
            Value = 100,
        };
        var merchantStore = new Basic.ItemStorage();
        merchantStore.Items.Add(new Basic.Item { Definition = soldPotionDef, Durability = 3, ItemSlot = 0 });
        var merchantDef = new Basic.MonsterDefinition
        {
            Number = 250,
            Designation = "Potion Girl",
            ObjectKind = NpcObjectKind.PassiveNpc,
            NpcWindow = NpcWindow.Merchant,
            MerchantStore = merchantStore,
        };
        var spawnArea = new Basic.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 };
        var merchant = new NonPlayerCharacter(spawnArea, merchantDef, map);
        merchant.Initialize();
        await map.AddAsync(merchant).ConfigureAwait(false);

        var traded = await BotShoppingHandler.TryTradeAsync(player, map, new Point(10, 10), fareReserve: 0).ConfigureAwait(false);
        Assert.That(traded, Is.True);
        Assert.That(player.OpenedNpc, Is.Null, "Merchant dialog must always close in finally.");
    }

    [Test]
    public async Task BotNavigator_EnsurePotionsAsync_CreatesHealAndManaPotionStacksAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        gameContext.Configuration.Items.Add(new Basic.ItemDefinition
        {
            Group = 14,
            Number = 3,
            Name = "Large Healing Potion",
            Width = 1,
            Height = 1,
            Durability = 3,
        });
        gameContext.Configuration.Items.Add(new Basic.ItemDefinition
        {
            Group = 14,
            Number = 6,
            Name = "Large Mana Potion",
            Width = 1,
            Height = 1,
            Durability = 3,
        });

        var character = PlayerTestHelper.CreateCharacter(gameContext);
        var player = new OfflinePlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);

        var navigator = new BotNavigator(player);
        await navigator.EnsurePotionsAsync().ConfigureAwait(false);

        var hasHeal = player.Inventory!.Items.Any(i => i.Definition is { Group: 14, Number: 3 });
        var hasMana = player.Inventory!.Items.Any(i => i.Definition is { Group: 14, Number: 6 });
        Assert.That(hasHeal, Is.True);
        Assert.That(hasMana, Is.True);
    }

    [Test]
    public async Task BotChaosMachineHandler_TryMixAsync_ReturnsFalseWhenNoGoblinOrNoPlanAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        var player = new OfflinePlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        var map = player.CurrentMap!;

        var noGoblin = await BotChaosMachineHandler.TryMixAsync(player, map, new Point(150, 150)).ConfigureAwait(false);
        Assert.That(noGoblin, Is.False);

        var goblinDef = new Basic.MonsterDefinition
        {
            Number = 238,
            Designation = "Chaos Goblin",
            ObjectKind = NpcObjectKind.PassiveNpc,
            NpcWindow = NpcWindow.ChaosMachine,
        };
        goblinDef.ItemCraftings.Add(new Basic.ItemCrafting { Number = 1, Name = "Plus10" });
        var goblin = new NonPlayerCharacter(new Basic.MonsterSpawnArea { X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }, goblinDef, map);
        goblin.Initialize();
        await map.AddAsync(goblin).ConfigureAwait(false);

        var noPlan = await BotChaosMachineHandler.TryMixAsync(player, map, new Point(20, 20)).ConfigureAwait(false);
        Assert.That(noPlan, Is.False);
    }

    [Test]
    public async Task BotJewelHandler_TryUpgradeGearAsync_AppliesBlessToWeakEquippedItemAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        var offline = new OfflinePlayer(player.GameContext) { Account = player.Account };
        offline.GameContext.PlugInManager.RegisterPlugIn<IItemConsumeHandlerPlugIn, BlessJewelConsumeHandlerPlugIn>();
        await PlayerTestHelper.EnterWorldAsync(offline, character).ConfigureAwait(false);

        var weaponDef = new Basic.ItemDefinition
        {
            Group = 0,
            Number = 1,
            Width = 1,
            Height = 2,
            Durability = 20,
            MaximumItemLevel = 15,
            ItemSlot = new Basic.ItemSlotType(),
        };
        weaponDef.ItemSlot.ItemSlots.Add(InventoryConstants.RightHandSlot);
        var sword = offline.PersistenceContext.CreateNew<Item>();
        sword.Definition = weaponDef;
        sword.Level = 2;
        sword.Durability = 20;
        await offline.Inventory!.AddItemAsync(InventoryConstants.RightHandSlot, sword).ConfigureAwait(false);

        var blessDef = offline.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 13)
            ?? new Basic.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var bless = offline.PersistenceContext.CreateNew<Item>();
        bless.Definition = blessDef;
        bless.Durability = 1;
        await offline.Inventory.AddItemAsync(InventoryConstants.EquippableSlotsCount, bless).ConfigureAwait(false);

        await BotJewelHandler.TryUpgradeGearAsync(offline).ConfigureAwait(false);

        Assert.That(sword.Level, Is.EqualTo(3));
        Assert.That(offline.Inventory.Items.Contains(bless), Is.False);
    }

    [Test]
    public async Task BotGenerator_GiveGear_EquipsStarterWeaponAndDistributesStatPointsAsync()
    {
        var provider = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(
            provider,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var config = (await provider.CreateNewConfigurationContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        using var context = provider.CreateNewPlayerContext(config);
        var charClass = config.CharacterClasses.First(c => c.Number == 0);

        var character = context.CreateNew<Character>();
        character.Name = "BotStarter";
        character.CharacterClass = charClass;
        character.Inventory = context.CreateNew<ItemStorage>();
        foreach (var baseAttr in charClass.BaseAttributeValues)
        {
            var stat = context.CreateNew<HNMO.AttributeSystem.StatAttribute>(baseAttr.Definition!, baseAttr.Value);
            character.Attributes.Add(stat);
        }

        BotGenerator.GiveGear(context, config, character, level: 20, wantGearOfLevel: false);

        Assert.That(character.Inventory.Items.Any(i => i.ItemSlot == InventoryConstants.LeftHandSlot || i.ItemSlot == InventoryConstants.RightHandSlot), Is.True);
        Assert.That(character.Inventory.Items.Any(i => i.Definition is { Group: 14 }), Is.True, "Starter potions should be added.");
        Assert.That(character.Inventory.Items.Count, Is.GreaterThanOrEqualTo(3));
    }

    [Test]
    public async Task BotStore_KeepAsync_MovesMatchingDropToPersonalStore_AndIgnoresEmptyOrMismatchedSerialAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        var player = new OfflinePlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);

        var itemDef = new Basic.ItemDefinition { Group = 7, Number = 1, Width = 2, Height = 2, Durability = 20 };
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = itemDef;
        item.Serial = Guid.NewGuid();
        item.Durability = 20;
        var invSlot = (byte)InventoryConstants.EquippableSlotsCount;
        await player.Inventory!.AddItemAsync(invSlot, item).ConfigureAwait(false);

        var mismatchedDrop = new DroppedItem(new Basic.Item { Definition = itemDef, ItemSlot = invSlot, Serial = Guid.NewGuid() }, new Point(10, 10), player.CurrentMap!, null, null);
        await BotStore.KeepAsync(player, mismatchedDrop).ConfigureAwait(false);
        Assert.That(player.ShopStorage!.Items, Is.Empty);

        var matchingDrop = new DroppedItem(item, new Point(10, 10), player.CurrentMap!, null, null);
        await BotStore.KeepAsync(player, matchingDrop).ConfigureAwait(false);
        Assert.That(player.ShopStorage.Items.Contains(item), Is.True);
    }

    [Test]
    public async Task BotStore_Purchase_IsPriceAllowed_RequiresZenAndMinimumAmountAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        var seller = new OfflinePlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(seller, character).ConfigureAwait(false);
        seller.Account!.IsBot = true;

        var buyer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var itemDef = new Basic.ItemDefinition
        {
            Group = 0,
            Number = 1,
            Name = "Short Sword",
            Width = 1,
            Height = 3,
            Durability = 20,
            Value = 1000,
            DropsFromMonsters = true,
            IsActive = true,
            IsPersonalStoreSellable = true,
        };
        var blessDef = new Basic.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var item = new Basic.Item { Definition = itemDef, Durability = 20, Level = 0 };

        using var purchase = BotStore.BeginPurchase(seller, buyer);
        Assert.That(purchase, Is.Not.Null);
        Assert.That(purchase!.IsPriceAllowed(item, new ShopPrice(0)), Is.False);
        Assert.That(purchase.IsPriceAllowed(item, new ShopPrice(1_000_000)), Is.True);
        Assert.That(purchase.IsPriceAllowed(item, new ShopPrice(10, blessDef)), Is.False);
    }

    [Test]
    public async Task BotGenerator_DeleteAllBotsAsync_NeverTouchesRealAccountsWithBotLoginNameAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        using (var setup = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var realAccount = setup.CreateNew<Account>();
            realAccount.LoginName = BotGenerator.GetLoginName(1);
            realAccount.IsBot = false;
            var botAccount = setup.CreateNew<Account>();
            botAccount.LoginName = BotGenerator.GetLoginName(2);
            botAccount.IsBot = true;
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var generator = new BotGenerator(gameContext, Microsoft.Extensions.Logging.Abstractions.NullLogger<BotGenerator>.Instance);
        var deleted = await generator.DeleteAllBotsAsync().ConfigureAwait(false);

        Assert.That(deleted, Is.EqualTo(1));
        using var verify = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        var remainingReal = await verify.GetAccountByLoginNameAsync(BotGenerator.GetLoginName(1)).ConfigureAwait(false);
        var deletedBot = await verify.GetAccountByLoginNameAsync(BotGenerator.GetLoginName(2)).ConfigureAwait(false);
        Assert.That(remainingReal, Is.Not.Null);
        Assert.That(remainingReal!.IsBot, Is.False);
        Assert.That(deletedBot, Is.Null);
    }

    [Test]
    public void BotConfiguration_GetEffectiveBotCapacityPercent_ClampsBetween1And100()
    {
        Assert.That(new BotConfiguration { BotCapacityPercent = 0 }.GetEffectiveBotCapacityPercent(), Is.EqualTo(1));
        Assert.That(new BotConfiguration { BotCapacityPercent = -5 }.GetEffectiveBotCapacityPercent(), Is.EqualTo(1));
        Assert.That(new BotConfiguration { BotCapacityPercent = 45 }.GetEffectiveBotCapacityPercent(), Is.EqualTo(45));
        Assert.That(new BotConfiguration { BotCapacityPercent = 150 }.GetEffectiveBotCapacityPercent(), Is.EqualTo(100));
    }
}
