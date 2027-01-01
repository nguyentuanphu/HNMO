// <copyright file="StoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.PlayerStore;

using System.Runtime.InteropServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.Trades;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameLogic.Views.Trade;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the personal stores.</summary>
[TestFixture]
internal class StoreTests : ActionTestBase
{
    private const byte Slot = 204;

    private Player _buyer = null!;
    private PlayerViews _buyerViews = null!;

    /// <summary>Makes a second player and gives both a level.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        (this._buyer, this._buyerViews) = await this.EnterAsync("B").ConfigureAwait(false);
        this.Player.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(6, HNMO.AttributeSystem.AggregateType.AddRaw), Stats.Level);
        this.TakeLogs();
    }

    /// <summary>Lets the second player leave.</summary>
    [TearDown]
    public async Task TearDownAsync() => await this._buyer.DisposeAsync().ConfigureAwait(false);

    /// <summary>Everybody around sees a store which opens or closes. It's stored with the character.</summary>
    /// <param name="hasItem">Whether there is an item in it.</param>
    /// <param name="name">The name.</param>
    [Test]
    public async Task OpenAndCloseAsync([Values] bool hasItem, [Values("Potions & Gems", "")] string name)
    {
        if (hasItem)
        {
            await this.OfferAsync(Slot, 0).ConfigureAwait(false);
        }

        await this.OpenAsync(name).ConfigureAwait(false);
        Assert.That((this.Player.ShopStorage!.StoreOpen, this.Player.SelectedCharacter!.IsStoreOpened, this.Player.SelectedCharacter.StoreName), Is.EqualTo((true, true, name)));
        await this.AssertViewsAsync([$"store of me open: {name}"], [$"store of A open: {name}"]).ConfigureAwait(false);

        await new CloseStoreAction().CloseStoreAsync(this.Player).ConfigureAwait(false);
        Assert.That((this.Player.ShopStorage.StoreOpen, this.Player.SelectedCharacter.IsStoreOpened, this.Player.SelectedCharacter.StoreName), Is.EqualTo((false, false, name)));
        await this.AssertViewsAsync(["store of me closed"], ["store of A closed"]).ConfigureAwait(false);

        await new CloseStoreAction().CloseStoreAsync(this.Player).ConfigureAwait(false);
        await this.AssertViewsAsync([], []).ConfigureAwait(false);
    }

    /// <summary>A store stays closed if something is wrong. "harmony" is STORE-OPEN-001.</summary>
    /// <param name="reason">What is wrong.</param>
    [Test]
    public async Task NotOpenedAsync([Values("level", "price", "harmony", "item currency", "coin currency", "dialog", "asked", "dead", "realm")] string reason)
    {
        await this.OfferAsync(Slot, 100).ConfigureAwait(false);
        var item = await this.OfferAsync(Slot + 1, 100).ConfigureAwait(false);
        string? message = null;
        switch (reason)
        {
            case "level":
                this.Player.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(-0.5f, HNMO.AttributeSystem.AggregateType.AddRaw), Stats.Level);
                message = PlayerMessage.PersonalStoreMinimumLevel;
                break;
            case "price":
                item.StorePrice = null;
                message = PlayerMessage.PersonalStoreItemNotPriced;
                break;
            case "harmony":
                item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = ModelBuilder.Option(ItemOptionTypes.HarmonyOption), Level = 1 });
                message = PlayerMessage.PersonalStoreHarmonyNotAllowed;
                break;
            case "item currency":
                item.StorePriceItemDefinition = this.Kind();
                message = Format("thing");
                break;
            case "coin currency":
                item.StorePriceCoinType = CashShopCoinType.WCoinP;
                message = Format(PlayerMessage.ShopCurrencyWCoinP);
                break;
            case "dialog":
                await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
                break;
            case "asked":
                await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
                break;
            case "dead":
                await this.KillAsync().ConfigureAwait(false);
                break;
            case "realm":
                this.Restrictions.Refused.Add(RestrictedAction.Store);
                message = "realm";
                break;
        }

        this.TakeLogs();
        await this.OpenAsync("Shop").ConfigureAwait(false);
        Assert.That((this.Player.ShopStorage!.StoreOpen, this.Player.SelectedCharacter!.IsStoreOpened), Is.EqualTo((false, false)));
        await this.AssertViewsAsync(message is null ? ["store not opened"] : ["store not opened", $"BlueNormal: {message}"], []).ConfigureAwait(false);

        static string Format(string currency) => string.Format(System.Globalization.CultureInfo.InvariantCulture, PlayerMessage.PlayerShopCurrencyNotAllowed, currency);
    }

    /// <summary>A store which was open opens again when the character comes back, if the client can show it and it has a name.</summary>
    /// <param name="wasOpen">Whether it was open.</param>
    /// <param name="isSupported">Whether the client can show it.</param>
    /// <param name="name">The name.</param>
    [Test]
    public async Task RestoreAsync([Values] bool wasOpen, [Values] bool isSupported, [Values("Shop", " ", "")] string name)
    {
        (this.Player.SelectedCharacter!.StoreName, this.Player.SelectedCharacter.IsStoreOpened) = (name, wasOpen);
        await new OpenStoreAction().RestoreAfterEnterWorldAsync(this.Player, isSupported).ConfigureAwait(false);
        var isExpected = wasOpen && isSupported && name == "Shop";
        Assert.That((this.Player.ShopStorage!.StoreOpen, this.Player.SelectedCharacter.IsStoreOpened), Is.EqualTo((isExpected, isExpected)));
        await this.AssertViewsAsync(isExpected ? ["store of me open: Shop"] : [], isExpected ? ["store of A open: Shop"] : []).ConfigureAwait(false);
    }

    /// <summary>Whoever comes near learns from the view of the players which of them have a store, so the game doesn't show it a second time.</summary>
    [Test]
    public async Task NewObserverAsync()
    {
        await this.OpenAsync("Shop").ConfigureAwait(false);
        await this._buyer.WarpToAsync(PlayerWorld.Gate(this.World.FirstMap, 200, 200, 200, 200)).ConfigureAwait(false);
        await this._buyer.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(this._buyerViews.TakeLog(), Has.None.StartsWith("stores"));
        await this._buyer.WarpToAsync(PlayerWorld.Gate(this.World.FirstMap, 101, 101, 101, 101)).ConfigureAwait(false);
        await this._buyer.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(this._buyerViews.TakeLog(), Has.One.EqualTo("me,other here").And.None.StartsWith("stores"));
        Assert.That(this.Views.TakeLog(), Has.None.StartsWith("stores"));
    }

    /// <summary>A price is set.</summary>
    /// <param name="price">The price.</param>
    [Test]
    public async Task SetPriceAsync([Values(0, 1, int.MaxValue)] int price)
    {
        var item = await this.OfferAsync(Slot, null).ConfigureAwait(false);
        await new SetItemPriceAction().SetPriceAsync(this.Player, Slot, price).ConfigureAwait(false);
        Assert.That(ShopPrice.Of(item), Is.EqualTo(new ShopPrice(price)));
        await this.AssertViewsAsync([$"price {Slot} Success"], []).ConfigureAwait(false);
    }

    /// <summary>A price stays the same if something is wrong.</summary>
    /// <param name="reason">What is wrong.</param>
    /// <param name="result">The result.</param>
    [TestCase("bag", ItemPriceResult.ItemSlotOutOfRange)]
    [TestCase("behind", ItemPriceResult.ItemSlotOutOfRange)]
    [TestCase("empty", ItemPriceResult.ItemNotFound)]
    [TestCase("negative", ItemPriceResult.PriceNegative)]
    [TestCase("bound", ItemPriceResult.ItemIsBlocked)]
    [TestCase("sale", ItemPriceResult.ItemIsBlocked)]
    [TestCase("level", ItemPriceResult.CharacterLevelTooLow)]
    [TestCase("open", ItemPriceResult.Failed)]
    [TestCase("currency", ItemPriceResult.Failed)]
    [TestCase("realm", ItemPriceResult.Failed)]
    public async Task PriceNotSetAsync(string reason, ItemPriceResult result)
    {
        var item = await this.OfferAsync(Slot, 5).ConfigureAwait(false);
        var slot = reason switch
        {
            "bag" => Bag,
            "behind" => (byte)236,
            "empty" => (byte)(Slot + 1),
            _ => Slot,
        };
        var price = new ShopPrice(reason == "negative" ? -1 : 7, null, reason == "currency" ? CashShopCoinType.GoblinPoints : null);
        string? message = null;
        switch (reason)
        {
            case "bound":
                this.Restrictions.Bound.Add(item);
                break;
            case "sale":
                this.Restrictions.Sales.Add(Slot);
                break;
            case "level":
                this.Player.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(-1, HNMO.AttributeSystem.AggregateType.AddRaw), Stats.Level);
                break;
            case "open":
                await this.OpenAsync("Shop").ConfigureAwait(false);
                message = PlayerMessage.PlayerShopCloseToChangePrices;
                break;
            case "currency":
                message = string.Format(System.Globalization.CultureInfo.InvariantCulture, PlayerMessage.PlayerShopCurrencyNotAllowed, PlayerMessage.ShopCurrencyGoblinPoints);
                break;
            case "realm":
                this.Restrictions.Refused.Add(RestrictedAction.Store);
                message = "realm";
                break;
        }

        this.TakeLogs();
        await new SetItemPriceAction().SetPriceAsync(this.Player, slot, price).ConfigureAwait(false);
        Assert.That(ShopPrice.Of(item), Is.EqualTo(new ShopPrice(5)));
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EquivalentTo(message is null ? new[] { $"price {slot} {result}" } : [$"price {slot} {result}", $"BlueNormal: {message}"]));
    }

    /// <summary>Others see the items only while the store is open.</summary>
    [Test]
    public async Task ListAsync()
    {
        await this.OfferAsync(Slot, 5).ConfigureAwait(false);
        await new StoreItemListRequestAction().RequestStoreItemListAsync(this._buyer, this.Player).ConfigureAwait(false);
        await this.AssertViewsAsync([], [$"BlueNormal: {PlayerMessage.PlayerStoreNotOpen}"]).ConfigureAwait(false);
        await this.OpenAsync("Shop").ConfigureAwait(false);
        this.TakeLogs();
        await new StoreItemListRequestAction().RequestStoreItemListAsync(this._buyer, this.Player).ConfigureAwait(false);
        await this.AssertViewsAsync([], ["items of A 1"]).ConfigureAwait(false);
        this.Restrictions.Refused.Add(RestrictedAction.Store);
        await new StoreItemListRequestAction().RequestStoreItemListAsync(this._buyer, this.Player).ConfigureAwait(false);
        await this.AssertViewsAsync([], ["BlueNormal: realm"]).ConfigureAwait(false);
    }

    /// <summary>The item and the money change hands. Both are saved.</summary>
    [Test]
    public async Task BuyAsync()
    {
        var plugIn = new SoldPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IItemSoldToOtherPlayerPlugIn>(plugIn);
        this.World.Configuration.MaximumInventoryMoney = 1000;
        var item = await this.OfferAsync(Slot, 500).ConfigureAwait(false);
        var other = await this.OfferAsync(Slot + 1, 1).ConfigureAwait(false);
        await this.OpenAsync("Shop").ConfigureAwait(false);
        this.TakeLogs();
        await this.BuyAsync(Slot).ConfigureAwait(false);
        Assert.That((this.Player.Money, this._buyer.Money), Is.EqualTo((1000, 0)));
        Assert.That(this._buyer.Inventory!.Items, Is.EqualTo(new[] { item }));
        Assert.That(this.Player.ShopStorage!.Items, Is.EqualTo(new[] { other }));
        Assert.That((item.ItemSlot, ShopPrice.Of(item)), Is.EqualTo((Bag, (ShopPrice?)null)));
        await this.AssertViewsAsync(["money 1000", $"store sold {Slot} to B"], ["money 0", $"bought from A Success {Bag}", "items of A 1 update"]).ConfigureAwait(false);
        Assert.That(plugIn.Sales, Is.EqualTo(new[] { (this.Player, (Item)item, this._buyer) }));
    }

    /// <summary>The store closes when the last item is sold.</summary>
    [Test]
    public async Task BuyLastItemAsync()
    {
        await this.OfferAsync(Slot, 0).ConfigureAwait(false);
        await this.OpenAsync("Shop").ConfigureAwait(false);
        this.TakeLogs();
        await this.BuyAsync(Slot).ConfigureAwait(false);
        Assert.That((this.Player.ShopStorage!.StoreOpen, this.Player.SelectedCharacter!.IsStoreOpened, this._buyer.Inventory!.Items.Count), Is.EqualTo((false, false, 1)));
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EquivalentTo(new[] { "money 500", "store of me closed", $"store sold {Slot} to B" }));
        Assert.That(this._buyerViews.TakeLog(), Is.EquivalentTo(new[] { "money 500", "store of A closed", $"bought from A Success {Bag}" }));
    }

    /// <summary>Nothing changes hands if something is wrong.</summary>
    /// <param name="reason">What is wrong.</param>
    /// <param name="result">The result.</param>
    [TestCase("account", ItemBuyResult.ItemBlock)]
    [TestCase("craft of buyer", ItemBuyResult.ItemBlock)]
    [TestCase("craft of seller", ItemBuyResult.ItemBlock)]
    [TestCase("closed", ItemBuyResult.ShopNotOpened)]
    [TestCase("dead", ItemBuyResult.NotAvailable)]
    [TestCase("distance", ItemBuyResult.NotAvailable)]
    [TestCase("map", ItemBuyResult.NotAvailable)]
    [TestCase("no saves", ItemBuyResult.NotAvailable)]
    [TestCase("slot", ItemBuyResult.InvalidShopSlot)]
    [TestCase("empty", ItemBuyResult.ItemBlock)]
    [TestCase("bound", ItemBuyResult.ItemBlock)]
    [TestCase("sale", ItemBuyResult.ItemBlock)]
    [TestCase("no price", ItemBuyResult.NameMismatchOrPriceMissing)]
    [TestCase("currency", ItemBuyResult.LackOfPriceCurrency)]
    [TestCase("space", ItemBuyResult.MoneyOverflowOrNotEnoughSpace)]
    [TestCase("money", ItemBuyResult.LackOfMoney)]
    [TestCase("maximum", ItemBuyResult.MoneyOverflowOrNotEnoughSpace)]
    public async Task NotBoughtAsync(string reason, ItemBuyResult result)
    {
        this.World.Configuration.MaximumInventoryMoney = reason == "maximum" ? 999 : 1000;
        var kind = this.Kind();
        var item = await this.OfferAsync(Slot, reason == "money" ? 501 : 500, kind).ConfigureAwait(false);
        await this.OpenAsync("Shop").ConfigureAwait(false);
        switch (reason)
        {
            case "account":
                this._buyer.Account = this.Player.Account;
                break;
            case "craft of buyer":
                this._buyer.BackupInventory = new(this._buyer.Inventory!);
                break;
            case "craft of seller":
                this.Player.BackupInventory = new(this.Player.Inventory!);
                break;
            case "closed":
                await new CloseStoreAction().CloseStoreAsync(this.Player).ConfigureAwait(false);
                break;
            case "dead":
                await this._buyer.TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
            case "distance" or "map":
                await this._buyer.WarpToAsync(reason == "map" ? PlayerWorld.Gate(this.World.SecondMap, 101, 101, 101, 101) : PlayerWorld.Gate(this.World.FirstMap, 113, 100, 113, 100)).ConfigureAwait(false);
                await this._buyer.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                break;
            case "no saves":
                await this.Player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
                break;
            case "bound":
                this.Restrictions.Bound.Add(item);
                break;
            case "sale":
                this.Restrictions.Sales.Add(Slot);
                break;
            case "no price":
                item.StorePrice = null;
                break;
            case "currency":
                item.StorePriceItemDefinition = this.Kind();
                break;
            case "space":
                (kind.Width, kind.Height) = (9, 1);
                break;
        }

        await Task.Delay(20).ConfigureAwait(false);
        this.TakeLogs();
        await this.BuyAsync(reason switch
        {
            "slot" => Bag,
            "empty" => Slot + 1,
            _ => Slot,
        }).ConfigureAwait(false);
        Assert.That((this._buyer.Money, this._buyer.Inventory!.Items.Count), Is.EqualTo((500, 0)));
        Assert.That(this._buyerViews.TakeLog(), Is.EqualTo(new[] { $"bought from A {(reason == "no saves" ? ItemBuyResult.ShopNotOpened : result)}" }));
        if (reason != "no saves")
        {
            Assert.That((this.Player.Money, this.Player.ShopStorage!.GetItem(Slot), item.StorePrice is null), Is.EqualTo((500, (Item)item, reason == "no price")));
        }
    }

    /// <summary>Nobody buys from the own store.</summary>
    [Test]
    public async Task BuyFromOneselfAsync()
    {
        await this.OfferAsync(Slot, 1).ConfigureAwait(false);
        await this.OpenAsync("Shop").ConfigureAwait(false);
        this.TakeLogs();
        await new BuyRequestAction().BuyItemAsync(this.Player, this.Player, Slot).ConfigureAwait(false);
        await this.AssertViewsAsync(["bought from me ItemBlock"], []).ConfigureAwait(false);
        this.Restrictions.Refused.Add(RestrictedAction.Store);
        await this.BuyAsync(Slot).ConfigureAwait(false);
        await this.AssertViewsAsync([], ["BlueNormal: realm"]).ConfigureAwait(false);
    }

    /// <summary>STORE-BUY-ROLLBACK-001: if the database refuses, everything is as before.</summary>
    [Test]
    public async Task NotSavedAsync()
    {
        this.Money = 5_000_000;
        this._buyer.Inventory!.ItemStorage.Money = 20_000_000;
        var item = await this.OfferAsync(Slot, 15_000_000).ConfigureAwait(false);
        await this.OpenAsync("Shop").ConfigureAwait(false);
        var saver = new WaitingSaver();
        saver.Answer.SetResult(TradeSaveResult.NotSaved);
        this.World.TradeSaver = saver;
        await this.BuyAsync(Slot).ConfigureAwait(false);
        Assert.That(saver.Saving.Task.IsCompleted, Is.True);
        Assert.That((this._buyer.Money, this.Player.Money, this._buyer.Inventory.Items.Count), Is.EqualTo((20_000_000, 5_000_000, 0)));
        Assert.That((this.Player.ShopStorage!.GetItem(Slot), ShopPrice.Of(item), this.Player.ShopStorage.StoreOpen), Is.EqualTo(((Item)item, (ShopPrice?)new ShopPrice(15_000_000), true)));
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this._buyerViews.TakeLog(), Has.One.EqualTo("bought from A NotAvailable"));
        Assert.That((this.Player.SavesDisabled, this._buyer.SavesDisabled), Is.EqualTo((false, false)));
    }

    /// <summary>If nobody knows what is stored, both leave without another save.</summary>
    /// <param name="isError">Whether the database answers with an error.</param>
    [Test]
    public async Task UnknownResultAsync([Values] bool isError)
    {
        await this.OfferAsync(Slot, 100).ConfigureAwait(false);
        await this.OpenAsync("Shop").ConfigureAwait(false);
        var saver = new WaitingSaver();
        this.World.TradeSaver = saver;
        if (isError)
        {
            saver.Answer.SetException(new InvalidOperationException("test"));
        }
        else
        {
            saver.Answer.SetResult(TradeSaveResult.Unknown);
        }

        await this.BuyAsync(Slot).ConfigureAwait(false);
        Assert.That((this.Player.SavesDisabled, this._buyer.SavesDisabled), Is.EqualTo((true, true)));
        Assert.That((this.Player.PlayerState.CurrentState, this._buyer.PlayerState.CurrentState), Is.EqualTo((PlayerState.Finished, PlayerState.Finished)));
        Assert.That(this.World.Logger.Errors, Has.Count.EqualTo(isError ? 1 : 0));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Only one of two players gets an item. The seller can't close the store or change something in the middle.</summary>
    [Test]
    public async Task TwoBuyersAsync()
    {
        var item = await this.OfferAsync(Slot, 100).ConfigureAwait(false);
        await this.OpenAsync("Shop").ConfigureAwait(false);
        var (third, thirdViews) = await this.EnterAsync("C").ConfigureAwait(false);
        await using var thirdPlayer = third.ConfigureAwait(false);
        var saver = new WaitingSaver();
        this.World.TradeSaver = saver;
        var first = this.BuyAsync(Slot);
        await saver.Saving.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var second = new BuyRequestAction().BuyItemAsync(third, this.Player, Slot).AsTask();
        var closing = new CloseStoreAction().CloseStoreAsync(this.Player).AsTask();
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That((second.IsCompleted, closing.IsCompleted), Is.EqualTo((false, false)));
        saver.Answer.SetResult(TradeSaveResult.Saved);
        await Task.WhenAll(first, second, closing).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That((this._buyer.Money, third.Money, this.Player.Money), Is.EqualTo((400, 500, 600)));
        Assert.That((this._buyer.Inventory!.Items.Single(), third.Inventory!.Items.Count), Is.EqualTo(((Item)item, 0)));
        Assert.That(thirdViews.TakeLog(), Has.One.EqualTo("bought from A ShopNotOpened"));
    }

    /// <summary>Two players can buy from each other at the same time, also while they are just changing something. Nothing is lost or doubled.</summary>
    /// <param name="isInside">Whether the request comes while the player is changing stored data.</param>
    [Test]
    public async Task BuyFromEachOtherAsync([Values] bool isInside)
    {
        this._buyer.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(6, HNMO.AttributeSystem.AggregateType.AddRaw), Stats.Level);
        const int Count = 16;
        for (var i = 0; i < Count; i++)
        {
            await this.OfferAsync((byte)(Slot + i), 1).ConfigureAwait(false);
            await this.OfferAsync((byte)(Slot + i), 2, seller: this._buyer).ConfigureAwait(false);
        }

        await this.OpenAsync("A").ConfigureAwait(false);
        await new OpenStoreAction().OpenStoreAsync(this._buyer, "B").ConfigureAwait(false);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var all = Enumerable.Range(0, Count).SelectMany(i => new[] { Run(this.Player, this._buyer, i), Run(this._buyer, this.Player, i) }).ToList();
        start.SetResult();
        await Task.WhenAll(all).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        foreach (var player in new[] { this.Player, this._buyer })
        {
            await player.RunPersistenceExclusiveAsync(() => default).AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        Assert.That(() => (this.Player.ShopStorage!.Items.Count, this.Player.ShopStorage.StoreOpen, this._buyer.ShopStorage!.Items.Count, this._buyer.ShopStorage.StoreOpen), Is.EqualTo((0, false, 0, false)).After(5000, 10));
        Assert.That((this.Player.Inventory!.Items.Count, this._buyer.Inventory!.Items.Count), Is.EqualTo((Count, Count)));
        Assert.That((this.Player.Money, this._buyer.Money), Is.EqualTo((500 - Count, 500 + Count)));

        Task Run(Player buyer, Player seller, int i) => Task.Run(async () =>
        {
            await start.Task.ConfigureAwait(false);
            var buying = () => new BuyRequestAction().BuyItemAsync(buyer, seller, (byte)(Slot + i));
            await (isInside ? buyer.RunPersistenceExclusiveAsync(buying) : buying()).ConfigureAwait(false);
        });
    }

    /// <summary>A purchase and a trade of the same two players at the same time never wait for each other for ever.</summary>
    /// <param name="isAccepting">Whether the trade is just accepted, or the last one agrees.</param>
    [Test]
    public async Task BuyWhileTradingAsync([Values] bool isAccepting)
    {
        for (var i = 0; i < 40; i++)
        {
            await this.OfferAsync(Slot, 1).ConfigureAwait(false);
            await this.OpenAsync("A").ConfigureAwait(false);
            await new TradeRequestAction().RequestTradeAsync(this.Player, this._buyer).ConfigureAwait(false);
            if (!isAccepting)
            {
                await new TradeAcceptAction().HandleTradeAcceptAsync(this._buyer, true).ConfigureAwait(false);
                await new TradeButtonAction().TradeButtonChangedAsync(this.Player, TradeButtonState.Checked).ConfigureAwait(false);
            }

            // Each packet has the turn of the buyer.
            await Task.Run(async () =>
            {
                await this._buyer.RunPersistenceExclusiveAsync(async () =>
                {
                    await new BuyRequestAction().BuyItemAsync(this._buyer, this.Player, Slot).ConfigureAwait(false);
                    await Task.Delay(i % 3).ConfigureAwait(false);
                    await (isAccepting
                        ? new TradeAcceptAction().HandleTradeAcceptAsync(this._buyer, true)
                        : new TradeButtonAction().TradeButtonChangedAsync(this._buyer, TradeButtonState.Checked)).ConfigureAwait(false);
                }).ConfigureAwait(false);
            }).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            if (isAccepting)
            {
                Assert.That(() => this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened).After(5000, 2));
                Assert.That(() => this._buyer.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened).After(5000, 2));
                await new TradeCancelAction().CancelTradeAsync(this.Player).ConfigureAwait(false);
            }

            Assert.That(() => (this.Player.TradeSession, this._buyer.TradeSession), Is.EqualTo(((TradeSession?)null, (TradeSession?)null)).After(5000, 2));
            Assert.That(() => this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(5000, 2));
            Assert.That(() => this._buyer.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(5000, 2));
            foreach (var player in new[] { this.Player, this._buyer })
            {
                await player.RunPersistenceExclusiveAsync(() => default).AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }

            await new CloseStoreAction().CloseStoreAsync(this.Player).ConfigureAwait(false);
            if (this.Player.ShopStorage!.GetItem(Slot) is { } left)
            {
                await this.Player.ShopStorage.RemoveItemAsync(left).ConfigureAwait(false);
            }

            foreach (var item in this._buyer.Inventory!.Items.ToList())
            {
                await this._buyer.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
            }
        }

        Assert.That(this.Player.Money + this._buyer.Money, Is.EqualTo(1000));
    }

    /// <summary>
    /// Nobody pays another price than the shown one, or gets another item, though the seller changes them before the purchase comes. The
    /// buyer sees the new list and can try again.
    /// </summary>
    /// <param name="isItem">Whether there is another item, or only another price.</param>
    [Test]
    public async Task ChangedAfterTheListAsync([Values] bool isItem)
    {
        var item = await this.OfferAsync(Slot, 1).ConfigureAwait(false);
        await this.OpenAsync("Shop").ConfigureAwait(false);
        await new StoreItemListRequestAction().RequestStoreItemListAsync(this._buyer, this.Player).ConfigureAwait(false);
        await new CloseStoreAction().CloseStoreAsync(this.Player).ConfigureAwait(false);
        if (isItem)
        {
            await this.Player.ShopStorage!.RemoveItemAsync(item).ConfigureAwait(false);
            item = await this.OfferAsync(Slot, 1).ConfigureAwait(false);
        }
        else
        {
            await new SetItemPriceAction().SetPriceAsync(this.Player, Slot, 499).ConfigureAwait(false);
        }

        await this.OpenAsync("Shop").ConfigureAwait(false);
        this._buyerViews.TakeLog();
        await this.BuyAsync(Slot).ConfigureAwait(false);
        Assert.That((this._buyer.Money, this._buyer.Inventory!.Items.Count()), Is.EqualTo((500, 0)));
        Assert.That(this._buyerViews.TakeLog(), Is.EqualTo(new[] { $"bought from A {(isItem ? ItemBuyResult.ItemBlock : ItemBuyResult.NameMismatchOrPriceMissing)}", "items of A 1 update" }));
        await this.BuyAsync(Slot).ConfigureAwait(false);
        Assert.That((this._buyer.Money, this._buyer.Inventory.Items.Single()), Is.EqualTo((isItem ? 499 : 1, (Item)item)));
    }

    /// <summary>What the buyer saw in the store of somebody else doesn't count here.</summary>
    [Test]
    public async Task AfterTheListOfAnotherAsync()
    {
        var item = await this.OfferAsync(Slot, 1).ConfigureAwait(false);
        await this.OpenAsync("Shop").ConfigureAwait(false);
        var (other, _) = await this.EnterAsync("C").ConfigureAwait(false);
        await using (other.ConfigureAwait(false))
        {
            other.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(6, HNMO.AttributeSystem.AggregateType.AddRaw), Stats.Level);
            await this.OfferAsync(Slot, 1, seller: other).ConfigureAwait(false);
            await new OpenStoreAction().OpenStoreAsync(other, "Other").ConfigureAwait(false);
            await new StoreItemListRequestAction().RequestStoreItemListAsync(this._buyer, other).ConfigureAwait(false);
            Assert.That(this._buyerViews.TakeLog(), Has.One.StartsWith("items of C"));
            await this.BuyAsync(Slot).ConfigureAwait(false);
            Assert.That(this._buyer.Inventory!.Items, Is.EqualTo(new[] { item }));
        }
    }

    /// <summary>Without a list, the price at the moment of the request counts.</summary>
    [Test]
    public async Task ChangedAfterTheRequestAsync()
    {
        var item = await this.OfferAsync(Slot, 1).ConfigureAwait(false);
        await this.OpenAsync("Shop").ConfigureAwait(false);
        var buying = Task.CompletedTask;
        await this.Player.RunPersistenceExclusiveAsync(async () =>
        {
            using (ExecutionContext.SuppressFlow())
            {
                buying = Task.Run(() => this.BuyAsync(Slot));
            }

            // Wait until BuyAsync has captured the shown offer and acquired StoreLock (parked on our persistence turn).
            Assert.That(() => this.Player.ShopStorage!.StoreLock.CurrentCount, Is.Zero.After(5000, 1));
            item.StorePrice = 499;
        }).ConfigureAwait(false);
        await buying.ConfigureAwait(false);
        Assert.That((this._buyer.Money, item.StorePrice), Is.EqualTo((500, (int?)499)));
    }

    private void TakeLogs()
    {
        this.Views.TakeLog();
        this._buyerViews.TakeLog();
    }

    private async Task AssertViewsAsync(string[] own, string[] others)
    {
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(own));
        Assert.That(this._buyerViews.TakeLog(), Is.EqualTo(others));
    }

    private async Task<Model.Item> OfferAsync(int slot, int? price, ItemDefinition? kind = null, Player? seller = null)
    {
        var item = await this.AddAsync((byte)slot, kind, storage: (seller ?? this.Player).ShopStorage).ConfigureAwait(false);
        item.StorePrice = price;
        return item;
    }

    private async Task OpenAsync(string name) => await new OpenStoreAction().OpenStoreAsync(this.Player, name).ConfigureAwait(false);

    private async Task BuyAsync(int slot) => await new BuyRequestAction().BuyItemAsync(this._buyer, this.Player, (byte)slot).AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

    [Guid("B5B2E2A2-7E3C-4C39-9C0A-6B0E6B5B8D12")]
    private sealed class SoldPlugIn : IItemSoldToOtherPlayerPlugIn
    {
        public List<(Player Seller, Item Item, Player Buyer)> Sales { get; } = [];

        public ValueTask ItemSoldAsync(Player seller, Item item, Player buyer)
        {
            this.Sales.Add((seller, item, buyer));
            return default;
        }
    }
}
