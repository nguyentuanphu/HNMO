// <copyright file="Batch12EconomyBoundaryFuzzTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameLogic.Views.Trade;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Deterministic boundary and negative-input fuzz tests for Chaos Machine mixes, jewels, trade, and personal stores.</summary>
[TestFixture]
internal class Batch12EconomyBoundaryFuzzTests
{
    private readonly List<Player> _players = [];
    private PlayerWorld _world = null!;

    /// <summary>Creates a fresh test world with standard economy settings.</summary>
    [SetUp]
    public void SetUp()
    {
        this._players.Clear();
        this._world = new();
        this._world.Configuration.MaximumInventoryMoney = 2_000_000_000;
        this._world.Configuration.DuelConfiguration = new Model.DuelConfiguration { Id = Guid.NewGuid() };
        this._world.PlugInManager.RegisterPlugIn<IItemConsumeHandlerPlugIn, BlessJewelConsumeHandlerPlugIn>();
        this._world.PlugInManager.RegisterPlugIn<IItemConsumeHandlerPlugIn, SoulJewelConsumeHandlerPlugIn>();
        this._world.PlugInManager.RegisterPlugIn<IItemConsumeHandlerPlugIn, LifeJewelConsumeHandlerPlugIn>();
        this._world.PlugInManager.RegisterPlugIn<IItemConsumeHandlerPlugIn, HarmonyJewelConsumeHandlerPlugIn>();
    }

    /// <summary>Disposes all created players.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var player in this._players)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>All major Chaos Machine mix handlers reject an empty crafting window without throwing or charging Zen.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EmptyChaosWindowRefusedAcrossAllHandlersAsync()
    {
        var (player, _) = await this.EnterPlayerAsync("Crafter", money: 100_000_000).ConfigureAwait(false);
        player.BackupInventory = new BackupItemStorage(player.Inventory!);
        try
        {
            var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), Money = 50_000, SuccessPercent = 50 };
            IItemCraftingHandler[] handlers =
            [
                new SimpleItemCraftingHandler(settings),
                new SecondWingsCrafting(settings),
                new ThirdWingsCrafting(settings),
                new FenrirUpgradeCrafting(),
                new SocketWeaponCrafting(settings),
                new LuckyItemRefiningCrafting(settings),
                new GuardianOptionCrafting(settings),
                new ChaosCardCrafting(settings),
            ];

            foreach (var handler in handlers)
            {
                var (result, item) = await handler.DoMixAsync(player, 0).ConfigureAwait(false);
                Assert.That(result, Is.AnyOf(CraftingResult.IncorrectMixItems, CraftingResult.LackingMixItems), handler.GetType().Name);
                Assert.That(item, Is.Null, handler.GetType().Name);
            }

            Assert.That(player.Money, Is.EqualTo(100_000_000));
        }
        finally
        {
            player.BackupInventory = null;
        }
    }

    /// <summary>Chaos Card weighted selection handles empty lists, zero weights, and int.MaxValue weights without overflow.</summary>
    [Test]
    public void ChaosCardWeightedSelectionHandlesExtremeWeights()
    {
        var rng = new FixedRandomizer(doubleValue: 0.99, intValue: int.MaxValue - 1);
        Assert.That(ChaosCardCrafting.SelectSection([], rng), Is.Null);

        var zeroOnly = new[]
        {
            new ChaosCardSection(0, "Zero", 0, 0, 0, 0, 0, 0, 0, 0, []),
            new ChaosCardSection(1, "Fallback", 0, 0, 0, 0, 0, 0, 0, 0, []),
        };
        Assert.That(ChaosCardCrafting.SelectSection(zeroOnly, rng)!.Index, Is.EqualTo(1));

        // Large weight near int.MaxValue must not overflow cumulative sum inside WeightedValueSelector.
        var maxWeight = new[]
        {
            new ChaosCardSection(0, "MaxA", int.MaxValue, 0, 0, 0, 0, 0, 0, 0, []),
            new ChaosCardSection(1, "TailB", 10, 0, 0, 0, 0, 0, 0, 0, []),
        };
        var picked = ChaosCardCrafting.SelectSection(maxWeight, new FixedRandomizer(0.5, int.MaxValue - 10));
        Assert.That(picked, Is.Not.Null);
        Assert.That(picked!.Index, Is.EqualTo(0));
    }

    /// <summary>Chaos Card rejects mixes when no result items or section entries exist.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosCardWithEmptyDefinitionsRefusesCleanlyAsync()
    {
        var (player, _) = await this.EnterPlayerAsync("CardUser", money: 1_000_000).ConfigureAwait(false);
        var cardDef = ModelBuilder.Definition();
        cardDef.Group = 14;
        cardDef.Number = 54;
        cardDef.Width = 1;
        cardDef.Height = 1;
        var card = ModelBuilder.Item(cardDef);
        player.BackupInventory = new BackupItemStorage(player.Inventory!);
        await player.TemporaryStorage!.AddItemAsync(0, card).ConfigureAwait(false);
        try
        {
            var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), Money = 0, SuccessPercent = 100 };
            settings.RequiredItems.Add(new Model.ItemCraftingRequiredItem
            {
                Id = Guid.NewGuid(),
                MinimumAmount = 1,
                MaximumAmount = 1,
                SuccessResult = MixResult.Disappear,
                FailResult = MixResult.Disappear,
                PossibleItems = { cardDef },
            });
            var handler = new ChaosCardCrafting(settings);
            var (result, output) = await handler.DoMixAsync(player, 0).ConfigureAwait(false);
            Assert.That(result, Is.EqualTo(CraftingResult.IncorrectMixItems));
            Assert.That(output, Is.Null);
        }
        finally
        {
            player.BackupInventory = null;
        }
    }

    /// <summary>LordsMix enforces disabled flag, non-owner refusal, period expiration, and limit-reached boundaries.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LordsMixBoundariesAndPeriodExpirationAsync()
    {
        var baseTime = new DateTime(2026, 6, 10, 12, 0, 0, DateTimeKind.Utc);
        Assert.That(LordsMixCrafting.IsPeriodExpired(null, baseTime, LordsMixLimitPeriod.Day), Is.True);
        Assert.That(LordsMixCrafting.IsPeriodExpired(baseTime, baseTime.AddHours(2), LordsMixLimitPeriod.Day), Is.False);
        Assert.That(LordsMixCrafting.IsPeriodExpired(baseTime.AddDays(-1), baseTime, LordsMixLimitPeriod.Day), Is.True);
        Assert.That(LordsMixCrafting.IsPeriodExpired(baseTime.AddDays(-6), baseTime, LordsMixLimitPeriod.SiegeCycle), Is.False);
        Assert.That(LordsMixCrafting.IsPeriodExpired(baseTime.AddDays(-7), baseTime, LordsMixLimitPeriod.SiegeCycle), Is.True);

        var (player, _) = await this.EnterPlayerAsync("NotOwner", money: 100_000_000).ConfigureAwait(false);
        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), Money = 0, SuccessPercent = 100 };
        var lordsMix = new LordsMixCrafting(settings);

        // Disabled config
        this._world.Configuration.CastleSiegeConfiguration = new Model.CastleSiegeConfiguration { Id = Guid.NewGuid(), LordsMixEnabled = false, LordsMixLimit = 0 };
        Assert.That((await lordsMix.DoMixAsync(player, 0).ConfigureAwait(false)).Result, Is.EqualTo(CraftingResult.IncorrectMixItems));

        // Enabled config with castle owner = other guild
        var ownerGuildId = Guid.NewGuid();
        using (var ctx = this._world.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, this._world.Configuration))
        {
            var siegeData = ctx.CreateNew<CastleSiegeData>();
            siegeData.IsOccupied = true;
            siegeData.OwnerGuildId = ownerGuildId;
            siegeData.LordsMixCount = 5;
            siegeData.LordsMixCountDate = this._world.Clock.UtcNow;
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        this._world.Configuration.CastleSiegeConfiguration = new Model.CastleSiegeConfiguration { Id = Guid.NewGuid(), LordsMixEnabled = true, LordsMixLimit = 1, LordsMixLimitPeriod = LordsMixLimitPeriod.Day };
        player.GuildStatus = new(99, HNMO.Interfaces.GuildPosition.NormalMember);
        this._world.Servers.Answers["GetPersistentGuildIdAsync"] = _ => Guid.NewGuid();
        Assert.That((await lordsMix.DoMixAsync(player, 0).ConfigureAwait(false)).Result, Is.EqualTo(CraftingResult.IncorrectMixItems));

        // Owner guild with limit reached (5 >= 1)
        this._world.Servers.Answers["GetPersistentGuildIdAsync"] = _ => ownerGuildId;
        Assert.That((await lordsMix.DoMixAsync(player, 0).ConfigureAwait(false)).Result, Is.EqualTo(CraftingResult.IncorrectMixItems));
    }

    /// <summary>ItemLevelUpgrade clamps failure drops and respects maximum levels across bounds (0, 2, 6, 15).</summary>
    /// <param name="startLevel">Starting item level.</param>
    /// <param name="maxLevel">Upgrade max level.</param>
    /// <param name="expectedLevel">Expected resulting level.</param>
    [TestCase(0, 5, 0)]
    [TestCase(2, 8, 1)]
    [TestCase(6, 8, 5)]
    [TestCase(7, 8, 0)]
    [TestCase(15, 14, 15)]
    [TestCase(15, 15, 0)]
    public void ItemLevelUpgradeBoundsNeverGoNegativeOrOverCap(byte startLevel, int maxLevel, byte expectedLevel)
    {
        var rule = new ItemLevelUpgrade(SuccessPercentage: 0, LuckBonusPercentage: 0, MaximumLevel: maxLevel, ResetFromLevel: 7);
        var (outcome, level) = rule.Apply(startLevel, isAncient: false, hasLuck: false, new FixedRandomizer(0.99, 99));
        if (startLevel > maxLevel)
        {
            Assert.That(outcome, Is.EqualTo(ConsumeOutcome.Rejected));
        }
        else
        {
            Assert.That(level, Is.EqualTo(expectedLevel));
            Assert.That(level, Is.InRange(0, 15));
        }
    }

    /// <summary>Jewel upgrades reject invalid/missing slots, max-level items, dead players, Classic Harmony, and handle stacks cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JewelUpgradeBoundaryAndStackTestsAsync()
    {
        var (player, _) = await this.EnterPlayerAsync("JewelHero", money: 1_000_000).ConfigureAwait(false);
        var swordDef = ModelBuilder.Definition(EquipmentSlots.LeftHandSlot);
        swordDef.Width = 1;
        swordDef.Height = 1;
        swordDef.MaximumItemLevel = 15;
        swordDef.IsActive = true;
        var sword = ModelBuilder.Item(swordDef);
        sword.Level = 6;
        await player.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false);

        var blessDef = ModelBuilder.Definition();
        blessDef.Group = 14;
        blessDef.Number = 13;
        blessDef.Width = 1;
        blessDef.Height = 1;
        blessDef.Durability = 255;
        var blessStack = ModelBuilder.Item(blessDef);
        blessStack.Durability = 5;
        await player.Inventory.AddItemAsync(13, blessStack).ConfigureAwait(false);

        var consume = new ItemConsumeAction();

        // Missing/out-of-range target slots
        await consume.HandleConsumeRequestAsync(player, 13, 255, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(blessStack.Durability, Is.EqualTo(5));

        // Bless refuses +6 item (max level 5 -> upgrades up to +6)
        await consume.HandleConsumeRequestAsync(player, 13, 12, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(sword.Level, Is.EqualTo(6));
        Assert.That(blessStack.Durability, Is.EqualTo(5));

        // Bless upgrades +5 -> +6 and decrements stack from 5 to 4
        sword.Level = 5;
        await consume.HandleConsumeRequestAsync(player, 13, 12, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(sword.Level, Is.EqualTo(6));
        Assert.That(blessStack.Durability, Is.EqualTo(4));

        // Dead player cannot consume jewels
        sword.Level = 0;
        player.Attributes![Stats.CurrentHealth] = 0;
        await consume.HandleConsumeRequestAsync(player, 13, 12, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(sword.Level, Is.EqualTo(0));
        Assert.That(blessStack.Durability, Is.EqualTo(4));

        // Harmony blocked on Classic realm
        await player.DisposeAsync().ConfigureAwait(false);
        this._world.Realm = RealmKind.Classic;
        var (classicPlayer, _) = await this.EnterPlayerAsync("ClassicHero", money: 1_000_000).ConfigureAwait(false);
        var harmonyDef = ModelBuilder.Definition();
        harmonyDef.Group = 14;
        harmonyDef.Number = 42;
        harmonyDef.Width = 1;
        harmonyDef.Height = 1;
        harmonyDef.Durability = 1;
        var harmony = ModelBuilder.Item(harmonyDef);
        var classicSword = ModelBuilder.Item(swordDef);
        classicSword.Level = 6;
        await classicPlayer.Inventory!.AddItemAsync(12, classicSword).ConfigureAwait(false);
        await classicPlayer.Inventory.AddItemAsync(13, harmony).ConfigureAwait(false);
        await consume.HandleConsumeRequestAsync(classicPlayer, 13, 12, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(classicSword.ItemOptions, Is.Empty);
        Assert.That(classicPlayer.Inventory.GetItem(13), Is.Not.Null);
    }

    /// <summary>Trade refuses self-trade and uint.MaxValue Zen overflow; Personal Store refuses self-buy, invalid slots, negative prices, and full buyer bags.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TradeAndPersonalStoreBoundaryFuzzAsync()
    {
        var (seller, _) = await this.EnterPlayerAsync("StoreSeller", money: 5000).ConfigureAwait(false);
        var (buyer, _) = await this.EnterPlayerAsync("StoreBuyer", money: 5000).ConfigureAwait(false);

        // Self-trade refused
        var tradeRequest = new TradeRequestAction();
        Assert.That(await tradeRequest.RequestTradeAsync(seller, seller).ConfigureAwait(false), Is.False);

        // uint.MaxValue Zen offer rejected cleanly
        Assert.That(await tradeRequest.RequestTradeAsync(seller, buyer).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(buyer, true).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(seller, uint.MaxValue).ConfigureAwait(false);
        Assert.That(seller.Money, Is.EqualTo(5000));
        await new TradeCancelAction().CancelTradeAsync(seller).ConfigureAwait(false);

        // Personal store invalid slots and negative price
        var setPrice = new SetItemPriceAction();
        Assert.That(await setPrice.TrySetPriceAsync(seller, 0, new ShopPrice(100)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.ItemSlotOutOfRange));
        Assert.That(await setPrice.TrySetPriceAsync(seller, 11, new ShopPrice(100)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.ItemSlotOutOfRange));
        Assert.That(await setPrice.TrySetPriceAsync(seller, 255, new ShopPrice(100)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.ItemSlotOutOfRange));

        var itemDef = ModelBuilder.Definition();
        itemDef.Width = 1;
        itemDef.Height = 1;
        itemDef.IsPersonalStoreSellable = true;
        this._world.Configuration.Items.Add(itemDef);
        var item = seller.PersistenceContext.CreateNew<Item>();
        item.Definition = itemDef;
        item.Durability = 1;
        Assert.That(await seller.ShopStorage!.AddItemAsync(204, item).ConfigureAwait(false), Is.True);
        Assert.That(await setPrice.TrySetPriceAsync(seller, 204, new ShopPrice(-1)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.PriceNegative));
        Assert.That(await setPrice.TrySetPriceAsync(seller, 204, new ShopPrice(1000)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Success));

        // Open store and test self-buy + invalid slots
        await new OpenStoreAction().OpenStoreAsync(seller, "FuzzShop").ConfigureAwait(false);
        Assert.That(seller.ShopStorage.StoreOpen, Is.True);

        var buy = new BuyRequestAction();
        await buy.BuyItemAsync(seller, seller, 204).ConfigureAwait(false);
        Assert.That(seller.ShopStorage.GetItem(204), Is.SameAs(item));

        await new StoreItemListRequestAction().RequestStoreItemListAsync(buyer, seller).ConfigureAwait(false);
        await buy.BuyItemAsync(buyer, seller, 0).ConfigureAwait(false);
        await buy.BuyItemAsync(buyer, seller, 255).ConfigureAwait(false);
        Assert.That(seller.ShopStorage.GetItem(204), Is.SameAs(item));

        // Fill buyer inventory completely and verify buy fails cleanly without losing seller item or Zen
        for (byte slot = 12; slot < 76; slot++)
        {
            var filler = buyer.PersistenceContext.CreateNew<Item>();
            filler.Definition = itemDef;
            filler.Durability = 1;
            await buyer.Inventory!.AddItemAsync(slot, filler).ConfigureAwait(false);
        }

        await buy.BuyItemAsync(buyer, seller, 204).ConfigureAwait(false);
        Assert.That(seller.ShopStorage.GetItem(204), Is.SameAs(item));
        Assert.That(buyer.Money, Is.EqualTo(5000));
        Assert.That(seller.Money, Is.EqualTo(5000));
    }

    private async Task<(Player Player, PlayerViews Views)> EnterPlayerAsync(string name, int money)
    {
        var character = this._world.Character();
        character.Name = name;
        character.Inventory!.Money = money;
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 400) { Id = Guid.NewGuid() });
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.MaximumHealth), 1000) { Id = Guid.NewGuid() });
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.CurrentHealth), 1000) { Id = Guid.NewGuid() });
        var (player, views) = await this._world.EnterAsync(character).ConfigureAwait(false);
        this._players.Add(player);
        return (player, views);
    }

    private sealed class FixedRandomizer(double doubleValue, int intValue) : IRandomizer
    {
        public int NextInt(int min, int max) => Math.Clamp(intValue, min, Math.Max(min, max - 1));

        public int NextInt(uint min, uint max) => (int)Math.Clamp((uint)Math.Max(0, intValue), min, max > min ? max - 1 : min);

        public uint NextUInt(uint min, uint max) => Math.Clamp((uint)Math.Max(0, intValue), min, max > min ? max - 1 : min);

        public double NextDouble() => doubleValue;

        public bool NextRandomBool() => doubleValue < 0.5;

        public bool NextRandomBool(int percent) => doubleValue * 100 < percent;

        public bool NextRandomBool(int chances, int basis) => basis > 0 && doubleValue * basis < chances;

        public bool NextRandomBool(double chance) => doubleValue < chance;
    }
}
