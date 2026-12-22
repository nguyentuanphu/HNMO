// <copyright file="ClassicContentRestrictionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GiftBox;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameLogic.Views.NPC;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;
using EfModel = HNMO.Persistence.EntityFramework.Model;

/// <summary>
/// C3 regression tests verifying that inactive (unknown-version / post-0.97d) content is refused across
/// every item creation and delivery path (drops, Chaos Machine mixes, event ticket crafting, Chaos Card,
/// mini-game/Castle Siege rewards, quests, gift codes, gift boxes, starter kits, NPC shops, admin
/// <c>/item</c> + <see cref="GameMasterActions.GiveItemAsync"/>, and cash shop purchases/deliveries),
/// and succeeds once switched back on.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicContentRestrictionTests
{
    /// <summary>Resets registries and Classic overrides before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        GiftItemRegistry.ResetForTests();
        ClassicRules.ActiveOverride = true;
    }

    /// <summary>Resets registries and Classic overrides after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        ClassicRules.ActiveOverride = null;
        GiftItemRegistry.ResetForTests();
    }

    /// <summary>Monster/map drop groups must skip inactive items and yield nothing when only inactive items exist.</summary>
    [Test]
    public async Task DropGroupsSkipInactiveItemsAndDropAfterActivationAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var definition = CreateSwordDefinition(group: 0, number: 50, isActive: false);
        player.GameContext.Configuration.Items.Add(definition);

        var group = new BasicModel.DropItemGroup { Chance = 1.0 };
        group.PossibleItems.Add(definition);
        var generator = new DefaultDropGenerator(player.GameContext.Configuration, Rand.GetRandomizer());

        Assert.That(generator.GenerateItemDrop(group), Is.Null, "Inactive item must not drop.");

        definition.IsActive = true;
        var activeGenerator = new DefaultDropGenerator(player.GameContext.Configuration, Rand.GetRandomizer());
        Assert.That(activeGenerator.GenerateItemDrop(group)?.Definition, Is.SameAs(definition));
    }

    /// <summary>
    /// Simple Chaos Machine combinations must refuse to consume ingredients or charge zen when the result
    /// item definition is inactive, and work once the item is activated.
    /// </summary>
    [Test]
    public async Task ChaosMachineSimpleCraftingRefusesInactiveResultItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var jewel = CreateStackableJewel(group: 12, number: 15);
        var resultDef = CreateSwordDefinition(group: 0, number: 51, isActive: false);
        player.GameContext.Configuration.Items.Add(jewel);
        player.GameContext.Configuration.Items.Add(resultDef);
        player.Money = 5000;

        var settings = new BasicModel.SimpleCraftingSettings { SuccessPercent = 100, Money = 1000 };
        var required = new BasicModel.ItemCraftingRequiredItem
        {
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.Disappear,
            FailResult = MixResult.Disappear,
        };
        required.PossibleItems.Add(jewel);
        settings.RequiredItems.Add(required);
        settings.ResultItems.Add(new BasicModel.ItemCraftingResultItem { ItemDefinition = resultDef });

        var inputItem = player.PersistenceContext.CreateNew<Item>();
        inputItem.Definition = jewel;
        inputItem.Durability = 1;
        Assert.That(await player.TemporaryStorage!.AddItemAsync(0, inputItem).ConfigureAwait(false), Is.True);

        var handler = new SimpleItemCraftingHandler(settings);
        Assert.That(handler.TryGetRequiredItems(player, out _, out _), Is.EqualTo(CraftingResult.IncorrectMixItems));

        var (mixResult, craftedItem) = await handler.DoMixAsync(player, 0).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(mixResult, Is.Not.EqualTo(CraftingResult.Success));
            Assert.That(craftedItem, Is.Null);
            Assert.That(player.Money, Is.EqualTo(5000), "Zen must not be taken when result item is inactive.");
            Assert.That(player.TemporaryStorage.Items, Does.Contain(inputItem), "Ingredients must stay intact.");
        });

        resultDef.IsActive = true;
        Assert.That(handler.TryGetRequiredItems(player, out _, out _), Is.Null);
        var (afterEnableResult, afterEnableItem) = await handler.DoMixAsync(player, 0).ConfigureAwait(false);
        Assert.That(afterEnableResult, Is.EqualTo(CraftingResult.Success));
        Assert.That(afterEnableItem?.Definition, Is.SameAs(resultDef));
    }

    /// <summary>Event ticket crafting must refuse when the target ticket definition is inactive.</summary>
    [Test]
    public async Task EventTicketCraftingRefusesInactiveTicketDefinitionAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var eye = new BasicModel.ItemDefinition { Group = 14, Number = 17, Name = "Devil's Eye", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var key = new BasicModel.ItemDefinition { Group = 14, Number = 18, Name = "Devil's Key", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var chaos = CreateStackableJewel(group: 12, number: 15);
        chaos.Name = "Jewel of Chaos";
        var ticket = new BasicModel.ItemDefinition { Group = 14, Number = 19, Name = "Devil's Square Invitation", Width = 1, Height = 1, Durability = 1, IsActive = false };
        player.GameContext.Configuration.Items.Add(eye);
        player.GameContext.Configuration.Items.Add(key);
        player.GameContext.Configuration.Items.Add(chaos);
        player.GameContext.Configuration.Items.Add(ticket);
        player.Money = 500_000;

        foreach (var (slot, def) in new (byte, ItemDefinition)[] { (0, eye), (1, key), (2, chaos) })
        {
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = def;
            item.Level = 1;
            item.Durability = 1;
            Assert.That(await player.TemporaryStorage!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        }

        var crafting = new DevilSquareTicketCrafting();
        Assert.That(crafting.TryGetRequiredItems(player, out _, out _), Is.EqualTo(CraftingResult.IncorrectMixItems));
    }

    /// <summary>Chaos Card crafting must exclude inactive items from eligible reward picks.</summary>
    [Test]
    public async Task ChaosCardCraftingExcludesInactiveResultsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var cardDef = new BasicModel.ItemDefinition { Group = 14, Number = 54, Name = "Chaos Card", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var inactiveReward = CreateSwordDefinition(group: 0, number: 0, isActive: false);
        player.GameContext.Configuration.Items.Add(cardDef);
        player.GameContext.Configuration.Items.Add(inactiveReward);

        var settings = new BasicModel.SimpleCraftingSettings { SuccessPercent = 100 };
        var req = new BasicModel.ItemCraftingRequiredItem { MinimumAmount = 1, MaximumAmount = 1, SuccessResult = MixResult.Disappear, FailResult = MixResult.Disappear };
        req.PossibleItems.Add(cardDef);
        settings.RequiredItems.Add(req);
        settings.ResultItems.Add(new BasicModel.ItemCraftingResultItem { ItemDefinition = inactiveReward });

        var card = player.PersistenceContext.CreateNew<Item>();
        card.Definition = cardDef;
        card.Durability = 1;
        Assert.That(await player.TemporaryStorage!.AddItemAsync(0, card).ConfigureAwait(false), Is.True);

        var handler = new ChaosCardCrafting(settings);
        Assert.That(handler.TryGetRequiredItems(player, out _, out _), Is.EqualTo(CraftingResult.IncorrectMixItems));
    }

    /// <summary>Event rewards (MiniGameRewardService + CastleSiegeRewardDelivery) must not create inactive items.</summary>
    [Test]
    public async Task EventAndCastleSiegeRewardsRefuseInactiveItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inactiveJewel = CreateStackableJewel(group: 14, number: 99, isActive: false);
        player.GameContext.Configuration.Items.Add(inactiveJewel);

        var dropGroup = new BasicModel.DropItemGroup { Chance = 1 };
        dropGroup.PossibleItems.Add(inactiveJewel);
        var reward = new BasicModel.MiniGameReward { Rank = 1, RewardType = MiniGameRewardType.Item, RewardAmount = 1, ItemReward = dropGroup };
        var miniGame = new BasicModel.MiniGameDefinition();
        miniGame.Rewards.Add(reward);
        var generator = new DefaultDropGenerator(player.GameContext.Configuration, Rand.GetRandomizer());
        var service = new MiniGameRewardService(miniGame, player.GameContext, player.CurrentMap!, () => generator, () => TimeSpan.Zero, () => player, _ => true, _ => true, NullLogger.Instance, miniGame);

        await service.GiveRewardsAndGetBonusScoreAsync(player, 1).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items, Is.Empty, "Mini-game reward must not grant inactive items.");

        var addedSiege = await CastleSiegeRewardDelivery.TryAddToInventoryAsync(player, inactiveJewel).ConfigureAwait(false);
        Assert.That(addedSiege, Is.False, "Castle Siege delivery must refuse inactive items.");
        Assert.That(player.Inventory.Items, Is.Empty);
    }

    /// <summary>Quest completion must refuse to create inactive quest item rewards.</summary>
    [Test]
    public async Task QuestRewardsRefuseInactiveItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inactiveReward = CreateSwordDefinition(group: 0, number: 52, isActive: false);
        player.GameContext.Configuration.Items.Add(inactiveReward);

        var quest = new BasicModel.QuestDefinition { Group = 18, Number = 1 };
        quest.Rewards.Add(new BasicModel.QuestReward
        {
            RewardType = QuestRewardType.Item,
            ItemReward = new BasicModel.Item { Definition = inactiveReward, Durability = 10 },
        });
        var npcDef = new BasicModel.MonsterDefinition { Number = 235, Designation = "Priest Sevina" };
        npcDef.Quests.Add(quest);
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npcDef, player.CurrentMap!);
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState>
        {
            new BasicModel.CharacterQuestState { Group = 18, ActiveQuest = quest },
        });

        await new QuestCompletionAction().CompleteQuestAsync(player, 18, 1).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items, Is.Empty, "Quest reward must not create inactive items.");
    }

    /// <summary>Gift codes and gift boxes must refuse inactive items.</summary>
    [Test]
    public async Task GiftCodesAndGiftBoxesRefuseInactiveItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inactiveItem = CreateSwordDefinition(group: 0, number: 53, isActive: false);
        player.GameContext.Configuration.Items.Add(inactiveItem);

        var giftCodeReward = new GiftCodeOwedReward
        {
            IsGiftCode = true,
            Code = "INACTIVE",
            Items = [new GiftCodeItem { Group = 0, Number = 53, Count = 1 }],
        };

        var delivered = await GiftCodeRewards.GiveGoodsAsync(player, giftCodeReward).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(delivered, Is.False, "Gift code delivery must refuse inactive items.");
            Assert.That(player.Inventory!.Items, Is.Empty);
        });

        var boxPlan = await GiftBoxPacking.PlanAsync(
            player.GameContext.Configuration,
            [],
            0,
            new GiftCodeReward { Items = [new GiftCodeItem { Group = 0, Number = 53, Count = 1 }] }).ConfigureAwait(false);
        Assert.That(boxPlan.Status, Is.EqualTo(GiftBoxPackingStatus.InvalidReward), "Gift box planner must refuse inactive items.");
    }

    /// <summary>Onboarding starter kits and weapon checks must refuse inactive items.</summary>
    [Test]
    public async Task OnboardingStarterKitsRefuseInactiveItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inactiveSword = CreateSwordDefinition(group: 0, number: 54, isActive: false);
        player.GameContext.Configuration.Items.Add(inactiveSword);

        var knight = new BasicModel.CharacterClass { Number = 4, CanGetCreated = true };
        var problem = StarterKitWeapons.Check(player.GameContext.Configuration, knight, new StarterKitItem { Group = 0, Number = 54, Count = 1 });
        Assert.That(problem, Is.EqualTo(StarterWeaponProblem.Inactive));

        var cfg = new OnboardingConfiguration { FileName = string.Empty };
        cfg.StarterKit.Enabled = true;
        cfg.StarterKit.ItemsEnabled = true;
        cfg.StarterKit.Items.Add(new StarterKitItem { Group = 0, Number = 54, Count = 1 });

        player.Account!.LoginName = "kit" + Guid.NewGuid().ToString("N")[..8];
        player.SelectedCharacter!.Id = Guid.NewGuid();
        player.SelectedCharacter.Name = player.Account.LoginName;
        player.SelectedCharacter.CreateDate = DateTime.UtcNow;

        var plugIn = new OnboardingPlugIn { Configuration = cfg };
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await Task.Delay(300).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Any(i => i.Definition == inactiveSword), Is.False, "Starter kit must not grant inactive items.");
    }

    /// <summary>NPC shops must hide inactive items and refuse purchases of inactive items.</summary>
    [Test]
    public async Task NpcShopsHideAndRefuseInactiveItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = 10_000;
        var activeItem = CreateSwordDefinition(group: 0, number: 1, isActive: true);
        var inactiveItem = CreateSwordDefinition(group: 0, number: 55, isActive: false);
        player.GameContext.Configuration.Items.Add(activeItem);
        player.GameContext.Configuration.Items.Add(inactiveItem);

        var merchantStore = new BasicModel.ItemStorage();
        merchantStore.Items.Add(new BasicModel.Item { ItemSlot = 0, Definition = activeItem, Durability = 10 });
        merchantStore.Items.Add(new BasicModel.Item { ItemSlot = 1, Definition = inactiveItem, Durability = 10 });
        Assert.That(merchantStore.GetOfferedItems().Select(i => i.Definition), Is.EquivalentTo(new[] { activeItem }));

        var npcDef = new BasicModel.MonsterDefinition { Number = 251, Designation = "Hanzo", ObjectKind = NpcObjectKind.PassiveNpc, MerchantStore = merchantStore };
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npcDef, player.CurrentMap!);

        await new BuyNpcItemAction().BuyItemAsync(player, 1).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.Inventory!.Items, Is.Empty, "Buying an inactive item from NPC shop must be refused.");
            Assert.That(player.Money, Is.EqualTo(10_000));
        });
    }

    /// <summary>
    /// Admin item creation (<see cref="GameMasterActions.GiveItemAsync"/> and <c>/item</c> command)
    /// must refuse inactive items in Classic, and allow creating them once activated.
    /// </summary>
    [Test]
    public async Task AdminGiveItemAndChatCommandRefuseInactiveItemsUntilActivatedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LoginName = "owner";
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        var sword = CreateSwordDefinition(group: 0, number: 56, isActive: false);
        player.GameContext.Configuration.Items.Add(sword);

        var giveResult = await GameMasterActions.GiveItemAsync(player, new ItemSpecification(0, 56)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(giveResult.Succeeded, Is.False, "GiveItemAsync must refuse an inactive item.");
            Assert.That(player.Inventory!.Items, Is.Empty);
        });

        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-settings-{Guid.NewGuid():N}.json");
        var previousPath = ItemChatCommandPlugIn.HostSettingsPathOverride;
        try
        {
            HostSettingsStore.Save(tempFile, new HostSettings
            {
                HostLoginName = "owner-admin",
                HostGameAccounts = ["owner"],
                GmItemChatCommandEnabled = true,
            });
            ItemChatCommandPlugIn.HostSettingsPathOverride = tempFile;

            await new ItemChatCommandPlugIn().HandleCommandAsync(player, "/item 0 56").ConfigureAwait(false);
            Assert.That(player.Inventory!.Items, Is.Empty, "/item command must refuse an inactive item.");

            sword.IsActive = true;
            var activatedResult = await GameMasterActions.GiveItemAsync(player, new ItemSpecification(0, 56)).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(activatedResult.Succeeded, Is.True, "GiveItemAsync succeeds once item is enabled.");
                Assert.That(player.Inventory.Items.Select(i => i.Definition), Does.Contain(sword));
            });
        }
        finally
        {
            ItemChatCommandPlugIn.HostSettingsPathOverride = previousPath;
            File.Delete(tempFile);
        }
    }

    /// <summary>
    /// Cash shop delivery check, inventory delivery, and purchase action must refuse inactive items
    /// and allow them once activated.
    /// </summary>
    [Test]
    public async Task CashShopRefusesInactiveItemsAcrossDeliveryAndPurchaseAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.CurrentMap!.Definition.SafezoneMap = player.CurrentMap.Definition;
        var mapGate = player.CurrentMap.Definition.ExitGates.FirstOrDefault() ?? new BasicModel.ExitGate { Map = player.CurrentMap.Definition, IsSpawnGate = true, X1 = 100, Y1 = 100, X2 = 150, Y2 = 150 };
        mapGate.IsSpawnGate = true;
        if (!player.CurrentMap.Definition.ExitGates.Contains(mapGate))
        {
            player.CurrentMap.Definition.ExitGates.Add(mapGate);
        }

        player.Position = new Pathfinding.Point(110, 110);
        var inactiveItem = CreateSwordDefinition(group: 0, number: 57, isActive: false);
        player.GameContext.Configuration.Items.Add(inactiveItem);

        var product = new BasicModel.CashShopProduct
        {
            ProductSequence = 1,
            PriceSequence = 1,
            Price = 100,
            Quantity = 1,
            Duration = TimeSpan.Zero,
            ItemDefinition = inactiveItem,
        };
        var package = new BasicModel.CashShopPackage
        {
            PackageSequence = 10,
            CoinType = CashShopCoinType.WCoinC,
            IsForSale = true,
            IsBundle = false,
        };
        package.Products.Add(product);
        var cashShopConfig = new BasicModel.CashShopConfiguration();
        cashShopConfig.Packages.Add(package);
        player.GameContext.Configuration.CashShopConfiguration = cashShopConfig;
        player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings { MaximumStorageItems = 10 } }, true);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.CurrentMap.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        player.Account!.WCoinC = 500;

        Assert.Multiple(() =>
        {
            Assert.That(product.CanBeDelivered(), Is.False, "CanBeDelivered must reject inactive items.");
            Assert.That(CashShopProductDelivery.CanDeliver(player.GameContext, product), Is.False, "GetDelivery must reject inactive items.");
        });

        var cashShopActions = new CashShopActions();
        player.IsCashShopOpen = true;
        await cashShopActions.BuyAsync(player, package.PackageSequence, product.PriceSequence, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(500), "Purchase must fail without deducting coins for an inactive item.");
        Mock.Get(player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>()!).Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.NotForSale), Times.Once);

        inactiveItem.IsActive = true;
        Assert.Multiple(() =>
        {
            Assert.That(product.CanBeDelivered(), Is.True);
            Assert.That(CashShopProductDelivery.CanDeliver(player.GameContext, product), Is.True);
        });
    }

    private static BasicModel.ItemDefinition CreateSwordDefinition(byte group, short number, bool isActive) =>
        new()
        {
            Group = group,
            Number = number,
            Name = $"Sword {group}:{number}",
            Width = 1,
            Height = 2,
            Durability = 20,
            MaximumItemLevel = 15,
            DropsFromMonsters = true,
            IsActive = isActive,
        };

    private static BasicModel.ItemDefinition CreateStackableJewel(byte group, short number, bool isActive = true) =>
        new()
        {
            Group = group,
            Number = number,
            Name = $"Jewel {group}:{number}",
            Width = 1,
            Height = 1,
            Durability = 1,
            MaximumItemLevel = 0,
            IsActive = isActive,
        };
}
