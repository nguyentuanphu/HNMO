// <copyright file="ShopPaymentTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlayerShopCurrencies;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.Trades;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests purchases in personal stores which are paid with coins or items.</summary>
[TestFixture]
internal sealed class ShopPaymentTests : ActionTestBase
{
    private const byte Slot = 204;

    private readonly PlayerShopCurrenciesFeaturePlugIn _feature = new();
    private Player _buyer = null!;
    private PlayerViews _buyerViews = null!;
    private string[] _buyerLog = [];
    private Model.ItemDefinition _jewel = null!;
    private Model.ItemDefinition _bundle = null!;
    private Model.Item _item = null!;

    /// <summary>Makes a second player, the currencies and an item in the store.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        (this._buyer, this._buyerViews) = await this.EnterAsync("B").ConfigureAwait(false);
        (this._jewel, this._bundle) = (this.Kind(), this.Kind());
        (this._jewel.Group, this._jewel.Number, this._jewel.Name, this._jewel.Durability) = (14, 13, "Jewel of Bless", 50);
        (this._bundle.Group, this._bundle.Number, this._bundle.Name) = (12, 30, "Bundle");
        this.World.Configuration.JewelMixes.Add(new Model.JewelMix { Id = Guid.NewGuid(), Number = 1, SingleJewel = this.Kind(), MixedJewel = this.Kind() });
        this.World.Configuration.JewelMixes.Add(new Model.JewelMix { Id = Guid.NewGuid(), SingleJewel = this._jewel, MixedJewel = this._bundle });
        this._feature.Configuration = new() { PriceItems = [this._jewel], IsWCoinCAllowed = true, IsWCoinPAllowed = true, IsGoblinPointsAllowed = true };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(this._feature);
        this._item = await this.AddAsync(Slot, storage: this.Player.ShopStorage).ConfigureAwait(false);
        await this.AddAsync(Slot + 1, storage: this.Player.ShopStorage).ConfigureAwait(false);
        this.Player.ShopStorage!.StoreOpen = true;
    }

    /// <summary>Lets the second player leave.</summary>
    [TearDown]
    public async Task TearDownAsync() => await this._buyer.DisposeAsync().ConfigureAwait(false);

    /// <summary>The coins go from the one account to the other, and each has a receipt.</summary>
    /// <param name="coin">The type of the coins.</param>
    [Test]
    public async Task CoinsAsync([Values] CashShopCoinType coin)
    {
        this.SetCoins(coin, 100, 7);
        ShopPrice.Set(this._item, new(100, CoinType: coin));
        Assert.That(await this.BuyAsync().ConfigureAwait(false), Is.EqualTo("Success"));
        Assert.That((this._buyer.Account!.GetCoins(coin), this.Player.Account!.GetCoins(coin)), Is.EqualTo((0, 107)));
        Assert.That((this._item.ItemSlot, ShopPrice.Of(this._item), this._buyer.Money, this.Player.Money), Is.EqualTo((Bag, (ShopPrice?)null, 500, 500)));
        var name = coin switch
        {
            CashShopCoinType.WCoinC => "WCoin (C)",
            CashShopCoinType.WCoinP => "WCoin (P)",
            _ => "Goblin Points",
        };
        Assert.That(this._buyerLog, Has.One.EqualTo($"BlueNormal: You have paid 100 {name}."));
        Assert.That(this.Views.TakeLog(), Has.One.EqualTo($"BlueNormal: You have received 100 {name}."));
        Assert.That(await ReceiptsAsync(this._buyer).ConfigureAwait(false), Is.EqualTo(new[] { $"{coin} -100 PlayerStorePurchase A True" }));
        Assert.That(await ReceiptsAsync(this.Player).ConfigureAwait(false), Is.EqualTo(new[] { $"{coin} 100 PlayerStoreSale B True" }));
    }

    /// <summary>If the account of the seller has no room for the coins, they wait until there is some, and come only once, also after a new login.</summary>
    [Test]
    public async Task WaitingCoinsAsync()
    {
        this.SetCoins(CashShopCoinType.WCoinP, 100, int.MaxValue - 99);
        ShopPrice.Set(this._item, new(100, CoinType: CashShopCoinType.WCoinP));
        Assert.That(await this.BuyAsync().ConfigureAwait(false), Is.EqualTo("Success"));
        var account = this.Player.Account!;
        Assert.That((this._buyer.Account!.WCoinP, account.WCoinP), Is.EqualTo((0, int.MaxValue - 99)));
        Assert.That(this.Views.TakeLog(), Has.One.EqualTo("BlueNormal: 100 WCoin (P) of your sale wait until your account has room for them."));
        Assert.That(await ReceiptsAsync(this.Player).ConfigureAwait(false), Is.EqualTo(new[] { "WCoinP 100 PlayerStoreSale B False" }));

        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new CashShopFeaturePlugIn { Configuration = (CashShopSettings)new CashShopFeaturePlugIn().CreateDefaultConfig() });
        this.World.Configuration.CashShopConfiguration = new Model.CashShopConfiguration { Id = Guid.NewGuid() };
        this.World.Restrictions = PlayerRestrictions.Instance;
        this.World.FirstMap.Terrain.SafezoneMap[100, 100] = true;
        await LookAsync(this.Player).ConfigureAwait(false);
        Assert.That(account.WCoinP, Is.EqualTo(int.MaxValue - 99), "There is still no room.");
        account.WCoinP = 5;
        await LookAsync(this.Player).ConfigureAwait(false);
        await LookAsync(this.Player).ConfigureAwait(false);
        Assert.That(account.WCoinP, Is.EqualTo(105));
        Assert.That(await ReceiptsAsync(this.Player).ConfigureAwait(false), Is.EqualTo(new[] { "WCoinP 100 PlayerStoreSale B True" }));

        await this.Player.DisposeAsync().ConfigureAwait(false);
        var (again, _) = await this.World.LogInAsync().ConfigureAwait(false);
        await using var end = again.ConfigureAwait(false);
        again.Account = account;
        Assert.That(await again.EnterWorldAsync(this.World.Character()).ConfigureAwait(false), Is.True);
        await LookAsync(again).ConfigureAwait(false);
        Assert.That(account.WCoinP, Is.EqualTo(105));

        static async Task LookAsync(Player player)
        {
            var shop = new CashShopActions();
            await shop.OpenAsync(player).ConfigureAwait(false);
            await shop.ShowPointsAsync(player).ConfigureAwait(false);
        }
    }

    /// <summary>Without enough coins, nothing changes.</summary>
    /// <param name="ofBuyer">The coins of the buyer.</param>
    /// <param name="ofSeller">The coins of the seller.</param>
    /// <param name="isAllowed">Whether the coins are still allowed.</param>
    /// <param name="expected">The result.</param>
    /// <param name="message">What the buyer is told.</param>
    [TestCase(99, 0, true, "LackOfPriceCurrency", "BlueNormal: You don't have enough WCoin (C). You need 100.")]
    [TestCase(100, 0, false, "LackOfPriceCurrency", null)]
    public async Task NoCoinsAsync(int ofBuyer, int ofSeller, bool isAllowed, string expected, string? message)
    {
        this.SetCoins(CashShopCoinType.WCoinC, ofBuyer, ofSeller);
        this._feature.Configuration!.IsWCoinCAllowed = isAllowed;
        ShopPrice.Set(this._item, new(100, CoinType: CashShopCoinType.WCoinC));
        Assert.That(await this.BuyAsync().ConfigureAwait(false), Is.EqualTo(expected));
        await this.AssertNothingChangedAsync(100, ofBuyer, ofSeller).ConfigureAwait(false);
        Assert.That(this._buyerLog.Where(x => x.StartsWith("Blue", StringComparison.Ordinal)), Is.EqualTo(message is null ? Array.Empty<string>() : [message]));
    }

    /// <summary>The seller can have exactly as many coins as there is room for.</summary>
    [Test]
    public async Task FullAccountAsync()
    {
        this.SetCoins(CashShopCoinType.WCoinC, 100, int.MaxValue - 100);
        ShopPrice.Set(this._item, new(100, CoinType: CashShopCoinType.WCoinC));
        Assert.That(await this.BuyAsync().ConfigureAwait(false), Is.EqualTo("Success"));
        Assert.That(this.Player.Account!.WCoinC, Is.EqualTo(int.MaxValue));
    }

    /// <summary>If the database refuses, coins, items and receipts are as before.</summary>
    /// <param name="isPaidWithItems">Whether items are the price.</param>
    /// <param name="isSellerFull">Whether the coins would have to wait.</param>
    [Test]
    public async Task NotSavedAsync([Values] bool isPaidWithItems, [Values] bool isSellerFull)
    {
        var coins = isSellerFull ? int.MaxValue - 99 : 7;
        this.SetCoins(CashShopCoinType.WCoinC, 150, coins);
        var (whole, stack) = (await this.GiveAsync(20, 3).ConfigureAwait(false), await this.GiveAsync(30, 50).ConfigureAwait(false));
        ShopPrice.Set(this._item, isPaidWithItems ? new(10, this._jewel) : new(100, CoinType: CashShopCoinType.WCoinC));
        var saver = new WaitingSaver();
        saver.Answer.SetResult(TradeSaveResult.NotSaved);
        this.World.TradeSaver = saver;
        var stored = await this.CountStoredAsync().ConfigureAwait(false);
        Assert.That(await this.BuyAsync().ConfigureAwait(false), Is.EqualTo("NotAvailable"));
        Assert.That(await this.CountStoredAsync().ConfigureAwait(false), Is.EqualTo(stored));
        Assert.That(saver.Saving.Task.IsCompleted, Is.True);
        await this.AssertNothingChangedAsync(isPaidWithItems ? 10 : 100, 150, coins).ConfigureAwait(false);
        Assert.That((whole.ItemSlot, whole.Durability, stack.ItemSlot, stack.Durability), Is.EqualTo(((byte)20, 3d, (byte)30, 50d)));
        Assert.That(this._buyer.Inventory!.Items, Is.EquivalentTo(new[] { whole, stack }));
        Assert.That(this.Player.Inventory!.Items, Is.Empty);
    }

    /// <summary>If the money of one of them changes in the middle of the sale, both have what they had.</summary>
    /// <param name="isBuyer">Whether the buyer has too little. Otherwise the seller has too much.</param>
    [Test]
    public async Task MoneyChangesAsync([Values] bool isBuyer)
    {
        Assert.That(await this.Player.ShopStorage!.RemoveItemAsync(this._item).ConfigureAwait(false), Is.True);
        var item = new ChangingItem { Id = Guid.NewGuid(), Definition = this._item.Definition, Durability = 1 };
        Assert.That(await this.Player.ShopStorage.AddItemAsync(Slot, item).ConfigureAwait(false), Is.True);
        ShopPrice.Set(item, new(100));
        Assert.That(this._buyer.TryAddMoney(150 - this._buyer.Money), Is.True);
        Assert.That(this.Player.TryAddMoney(7 - this.Player.Money), Is.True);
        var highest = this.World.Configuration.MaximumInventoryMoney;
        item.Changing = () =>
        {
            item.Changing = null;
            Assert.That(isBuyer ? this._buyer.TryRemoveMoney(100) : this.Player.TryAddMoney(highest - 57), Is.True);
        };
        Assert.That(await this.BuyAsync().ConfigureAwait(false), Is.EqualTo("MoneyOverflowOrNotEnoughSpace"));
        Assert.That((this._buyer.Money, this.Player.Money), Is.EqualTo(isBuyer ? (50, 7) : (150, highest - 50)));
        Assert.That((this.Player.ShopStorage.GetItem(Slot), ShopPrice.Of(item)?.Amount), Is.EqualTo(((Item)item, (int?)100)));
    }

    /// <summary>The seller gets whole items and a part of a stack. What is worn, bound or something else stays.</summary>
    [Test]
    public async Task ItemsAsync()
    {
        var bound = await this.GiveAsync(12, 50).ConfigureAwait(false);
        this.Restrictions.Bound.Add(bound);
        var other = await this.AddAsync(13, storage: this._buyer.Inventory).ConfigureAwait(false);
        var bundle = await this.GiveAsync(40, 1, this._bundle).ConfigureAwait(false);
        bundle.Level = 1;
        var stack = await this.GiveAsync(30, 5).ConfigureAwait(false);
        var single = await this.GiveAsync(20, 1).ConfigureAwait(false);
        ShopPrice.Set(this._item, new(24, this._jewel));
        Assert.That(await this.BuyAsync().ConfigureAwait(false), Is.EqualTo("Success"));
        Assert.That(this._buyer.Inventory!.Items, Is.EquivalentTo(new[] { bound, other, stack, this._item }));
        Assert.That((stack.Durability, bound.Durability), Is.EqualTo((2d, 50d)));
        var got = this.Player.Inventory!.Items.OrderBy(x => x.ItemSlot).ToList();
        Assert.That(got.Select(x => (x.ItemSlot, x.Definition, x.Durability, x.Level)), Is.EqualTo(new[]
        {
            ((byte)12, (HNMO.DataModel.Configuration.Items.ItemDefinition?)this._jewel, 1d, (byte)0), ((byte)13, this._jewel, 3d, (byte)0), ((byte)14, this._bundle, 1d, (byte)1),
        }));
        Assert.That((got[0], got[2]), Is.EqualTo(((Item)single, (Item)bundle)));
        Assert.That(this._buyerLog, Has.One.EqualTo("removed 20").And.One.EqualTo("removed 40").And.One.EqualTo("durability 2"));
    }

    /// <summary>What can't be paid with the items changes nothing. "bound" is CUR-DP-03.</summary>
    /// <param name="reason">What is wrong.</param>
    /// <param name="expected">The result.</param>
    /// <param name="message">What the buyer is told.</param>
    [TestCase("bound", "LackOfPriceCurrency", "BlueNormal: You don't have enough Jewel of Bless. You need 15.")]
    [TestCase("bundles", "LackOfPriceCurrency", "BlueNormal: You can't pay exactly 15 Jewel of Bless with your items. Let Lahap unpack a bundle of jewels first.")]
    [TestCase("unknown bundle", "LackOfPriceCurrency", "BlueNormal: You don't have enough Jewel of Bless. You need 15.")]
    [TestCase("locked", "ItemBlock", null)]
    [TestCase("space", "MoneyOverflowOrNotEnoughSpace", "BlueNormal: The seller has no space left.")]
    [TestCase("space for a part", "MoneyOverflowOrNotEnoughSpace", "BlueNormal: The seller has no space left.")]
    public async Task NoItemsAsync(string reason, string expected, string? message)
    {
        var items = new List<Model.Item>();
        switch (reason)
        {
            case "bound":
                items.Add(await this.GiveAsync(12, 14).ConfigureAwait(false));
                items.Add(await this.GiveAsync(13, 1).ConfigureAwait(false));
                this.Restrictions.Bound.Add(items[1]);
                break;
            case "bundles" or "unknown bundle":
                items.Add(await this.GiveAsync(12, 1, this._bundle).ConfigureAwait(false));
                items[0].Level = reason == "bundles" ? (byte)2 : (byte)3;
                break;
            default:
                items.Add(await this.GiveAsync(12, 5).ConfigureAwait(false));
                items.Add(await this.GiveAsync(13, reason == "space for a part" ? 11 : 10).ConfigureAwait(false));
                break;
        }

        if (reason == "locked")
        {
            this.Restrictions.Locked.Add(RestrictedAction.Sell);
        }
        else if (reason.StartsWith("space", StringComparison.Ordinal))
        {
            for (var slot = Bag + 1; slot < 76; slot++)
            {
                await this.AddAsync((byte)slot).ConfigureAwait(false);
            }
        }

        var amounts = items.ConvertAll(x => (x.ItemSlot, x.Durability));
        var count = this.Player.Inventory!.Items.Count;
        ShopPrice.Set(this._item, new(15, this._jewel));
        Assert.That(await this.BuyAsync().ConfigureAwait(false), Is.EqualTo(expected));
        await this.AssertNothingChangedAsync(15, 0, 0).ConfigureAwait(false);
        Assert.That(items.ConvertAll(x => (x.ItemSlot, x.Durability)), Is.EqualTo(amounts));
        Assert.That(this._buyer.Inventory!.Items, Is.EquivalentTo(items));
        Assert.That(this.Player.Inventory.Items, Has.Count.EqualTo(count));
        if (reason != "locked")
        {
            Assert.That(this._buyerLog.Where(x => x.StartsWith("Blue", StringComparison.Ordinal)), Is.EqualTo(message is null ? Array.Empty<string>() : [message]));
        }
    }

    /// <summary>What can be worn is one piece, and what the buyer wears isn't taken.</summary>
    [Test]
    public async Task WornAsync()
    {
        var ring = this.Kind(10);
        (ring.Group, ring.Number, ring.Durability) = (13, 8, 50);
        this._feature.Configuration!.PriceItems.Add(ring);
        var worn = await this.GiveAsync(10, 50, ring).ConfigureAwait(false);
        var one = await this.GiveAsync(12, 50, ring).ConfigureAwait(false);
        ShopPrice.Set(this._item, new(2, ring));
        Assert.That(await this.BuyAsync().ConfigureAwait(false), Is.EqualTo("LackOfPriceCurrency"));
        ShopPrice.Set(this._item, new(1, ring));
        Assert.That(await this.BuyAsync().ConfigureAwait(false), Is.EqualTo("Success"));
        Assert.That(this._buyer.Inventory!.Items, Is.EquivalentTo(new[] { worn, this._item }));
        Assert.That((this.Player.Inventory!.Items.Single(), one.Durability), Is.EqualTo(((Item)one, 50d)));
    }

    private static async Task<IEnumerable<string>> ReceiptsAsync(Player player)
        => (await player.PersistenceContext.GetCashShopCoinHistoryAsync(((Model.Account)player.Account!).Id, 0, 10).ConfigureAwait(false))
            .Select(x => $"{x.CoinType} {x.Amount} {CashShopBalanceReceipt.Read(x.Reason)?.Action} {CashShopBalanceReceipt.Read(x.Reason)?.OtherCharacter} {x.AppliedAt is not null}");

    private async Task<int> CountStoredAsync() => (await this.Player.PersistenceContext.GetAsync<Item>().ConfigureAwait(false)).Count();

    private async Task AssertNothingChangedAsync(int price, int ofBuyer, int ofSeller)
    {
        Assert.That((this._buyer.Account!.WCoinC, this.Player.Account!.WCoinC), Is.EqualTo((ofBuyer, ofSeller)));
        Assert.That((this.Player.ShopStorage!.GetItem(Slot), ShopPrice.Of(this._item)?.Amount), Is.EqualTo(((Item)this._item, (int?)price)));
        Assert.That(await ReceiptsAsync(this._buyer).ConfigureAwait(false), Is.Empty);
        Assert.That(await ReceiptsAsync(this.Player).ConfigureAwait(false), Is.Empty);
    }

    private void SetCoins(CashShopCoinType coin, int ofBuyer, int ofSeller)
    {
        this._buyer.Account!.TryChangeCoins(coin, ofBuyer, out _);
        this.Player.Account!.TryChangeCoins(coin, ofSeller, out _);
    }

    private Task<Model.Item> GiveAsync(byte slot, int amount, Model.ItemDefinition? kind = null) => this.AddAsync(slot, kind ?? this._jewel, amount, this._buyer.Inventory);

    private async Task<string> BuyAsync()
    {
        this._buyerViews.TakeLog();
        this.Views.TakeLog();
        await new BuyRequestAction().BuyItemAsync(this._buyer, this.Player, Slot).AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await Task.Delay(20).ConfigureAwait(false);
        this._buyerLog = this._buyerViews.TakeLog();
        return this._buyerLog.Single(x => x.StartsWith("bought from A ", StringComparison.Ordinal)).Split(' ')[3];
    }

    /// <summary>Does something as soon as its price is taken away.</summary>
    private sealed class ChangingItem : Model.Item
    {
        public Action? Changing { get; set; }

        public override DataModel.Configuration.Items.ItemDefinition? StorePriceItemDefinition
        {
            get => base.StorePriceItemDefinition;
            set
            {
                base.StorePriceItemDefinition = value;
                this.Changing?.Invoke();
            }
        }
    }
}
