// <copyright file="ShopPriceCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlayerShopCurrencies;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.ChatCommands;
using HNMO.GameLogic.Views.PlayerShop;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for prices in items and coins, and for the command which sets them.</summary>
[TestFixture]
internal sealed class ShopPriceCommandTests : ChatCommandTestBase
{
    private const byte First = 204;

    private readonly PlayerShopCurrenciesFeaturePlugIn _feature = new();
    private readonly TestRestrictions _restrictions = new();
    private Model.ItemDefinition _bless = null!;
    private Model.ItemDefinition _horn = null!;

    /// <summary>A price is set in every allowed currency, and removed with 0. Then the prices are listed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SetAndListAsync()
    {
        this.UseSettings(true);
        Assert.That(await this.WriteAsync(this.Bob, "/shopprice").ConfigureAwait(false), Is.EqualTo("BlueNormal: There are no items in your shop."));
        var last = await this.OfferAsync(this.Bob, First + 31).ConfigureAwait(false);
        var first = await this.OfferAsync(this.Bob, First).ConfigureAwait(false);
        var second = await this.OfferAsync(this.Bob, First + 1).ConfigureAwait(false);
        foreach (var (text, item, price, expected) in new (string Text, Item Item, ShopPrice? Price, string Expected)[]
        {
            ("1 10 bless", first, new(10, this._bless), "Horn now costs 10 Jewel of Bless."),
            ("1 1000 BLESS", first, new(1000, this._bless), "Horn now costs 1000 Jewel of Bless."),
            ("1 11 job", first, new(11, this._bless), "Horn now costs 11 Jewel of Bless."),
            ("2 6 WCC", second, new(6, CoinType: CashShopCoinType.WCoinC), "Horn now costs 6 WCoin (C)."),
            ("2 6 wcp", second, new(6, CoinType: CashShopCoinType.WCoinP), "Horn now costs 6 WCoin (P)."),
            ("2 6 gp", second, new(6, CoinType: CashShopCoinType.GoblinPoints), "Horn now costs 6 Goblin Points."),
            ("2 3 13/2", second, new(3, this._horn), "Horn now costs 3 Big Horn."),
            ("2 5000 wcoinc", second, new(5000, CoinType: CashShopCoinType.WCoinC), "Horn now costs 5000 WCoin (C)."),
            ("2 5 wcoinp", second, new(5, CoinType: CashShopCoinType.WCoinP), "Horn now costs 5 WCoin (P)."),
            ("2 5 goblin", second, new(5, CoinType: CashShopCoinType.GoblinPoints), "Horn now costs 5 Goblin Points."),
            ("32 7", last, new(7), "Horn now costs 7 Zen."),
            ("32 2000000000 zen", last, new(2_000_000_000), "Horn now costs 2000000000 Zen."),
            ("1 0", first, null, "Horn has no price anymore."),
        })
        {
            Assert.That(await this.WriteAsync(this.Bob, "/shopprice " + text).ConfigureAwait(false), Is.EqualTo("BlueNormal: " + expected));
            Assert.That(ShopPrice.Of(item), Is.EqualTo(price));
        }

        Assert.That(
            await this.WriteAsync(this.Bob, "/shopprice").ConfigureAwait(false),
            Is.EqualTo("BlueNormal: 1: Horn - no price|BlueNormal: 2: Horn - 5 Goblin Points|BlueNormal: 32: Horn - 2000000000 Zen"));
    }

    /// <summary>Whatever is wrong, the price stays.</summary>
    /// <param name="text">What the player writes.</param>
    /// <param name="expected">What it's told.</param>
    /// <returns>The task.</returns>
    [TestCase("1", "Use it like this: /shopprice")]
    [TestCase("1 -1", "Use it like this: /shopprice")]
    [TestCase("1 5 soul", "There is no currency soul. You can use: zen, bless, 13/2, wcoinc, wcoinp, goblin")]
    [TestCase("-1 5", "There is no item in slot -1 of your shop.")]
    [TestCase("0 5", "1: Horn - 1 Zen")]
    [TestCase("2 5", "There is no item in slot 2 of your shop.")]
    [TestCase("33 5", "There is no item in slot 33 of your shop.")]
    [TestCase("1 1001 bless", "The price can be 1000 Jewel of Bless at most.")]
    [TestCase("1 5001 wcoinp", "The price can be 5000 WCoin (P) at most.")]
    [TestCase("level", "Your level is too low for your own shop.")]
    [TestCase("bound", "The price of this item can't be changed now.")]
    [TestCase("open", "Close your shop before you change prices.")]
    public async Task RefusalAsync(string text, string expected)
    {
        this.UseSettings(true);
        var item = await this.OfferAsync(this.Bob, First).ConfigureAwait(false);
        ShopPrice.Set(item, new(1));
        switch (text)
        {
            case "level":
                this.Bob.Attributes![Stats.Level] = 5;
                break;
            case "bound":
                this._restrictions.Bound.Add(item);
                break;
            case "open":
                this.Bob.ShopStorage!.StoreOpen = true;
                break;
        }

        var answer = await this.WriteAsync(this.Bob, "/shopprice " + (text.Contains('1', StringComparison.Ordinal) || text.Contains(' ', StringComparison.Ordinal) ? text : "1 5")).ConfigureAwait(false);
        Assert.That(answer, Does.StartWith("BlueNormal: " + expected).And.Not.Contain("|"));
        Assert.That(ShopPrice.Of(item), Is.EqualTo(new ShopPrice(1)));
    }

    /// <summary>What isn't allowed can't be chosen, and a store with such a price can't open.</summary>
    /// <param name="isOn">Whether the feature is on, but without any currency.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlyMoneyAsync([Values] bool isOn)
    {
        if (isOn)
        {
            this._feature.Configuration = (PlayerShopCurrenciesConfiguration)this._feature.CreateDefaultConfig();
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(this._feature);
        }

        var item = await this.OfferAsync(this.Bob, First).ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Bob, "/shopprice 1 5 bless").ConfigureAwait(false), Is.EqualTo("BlueNormal: There is no currency bless. You can use: zen"));
        var action = new SetItemPriceAction();
        foreach (var (price, name) in new[] { (new ShopPrice(5, this._bless), "Jewel of Bless"), (new ShopPrice(5, CoinType: CashShopCoinType.WCoinC), "WCoin (C)") })
        {
            Assert.That(await action.TrySetPriceAsync(this.Bob, First, price).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Failed));
            Assert.That(Log(this.Bob), Is.EqualTo($"BlueNormal: Shops on this server can't use {name}."));
            ShopPrice.Set(item, price);
            await new OpenStoreAction().OpenStoreAsync(this.Bob, "Shop").ConfigureAwait(false);
            Assert.That(this.Bob.ShopStorage!.StoreOpen, Is.False);
            Assert.That(Log(this.Bob), Does.EndWith($"BlueNormal: Shops on this server can't use {name}."));
            ShopPrice.Set(item, null);
        }
    }

    /// <summary>A store with allowed prices opens. Nothing costs 0 items or coins.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenAsync()
    {
        this.UseSettings(true);
        var action = new SetItemPriceAction();
        ShopPrice.Set(await this.OfferAsync(this.Bob, First + 1).ConfigureAwait(false), new(1));
        ShopPrice.Set(await this.OfferAsync(this.Bob, First + 2).ConfigureAwait(false), new(1, this._horn));
        await this.OfferAsync(this.Bob, First).ConfigureAwait(false);
        Assert.That(await action.TrySetPriceAsync(this.Bob, First, new(0, this._bless)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Failed));
        Assert.That(await action.TrySetPriceAsync(this.Bob, First, new(0, CoinType: CashShopCoinType.WCoinC)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Failed));
        Assert.That(await action.TrySetPriceAsync(this.Bob, First, new(1, CoinType: CashShopCoinType.WCoinC)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Success));
        await new OpenStoreAction().OpenStoreAsync(this.Bob, "Shop").ConfigureAwait(false);
        Assert.That(this.Bob.ShopStorage!.StoreOpen, Is.True);
    }

    /// <summary>Each coin is allowed by itself, and an item is known by its numbers.</summary>
    [Test]
    public void Allowed()
    {
        this.UseSettings(false);
        var settings = this._feature.Configuration!;
        foreach (var coin in Enum.GetValues<CashShopCoinType>())
        {
            (settings.IsWCoinCAllowed, settings.IsWCoinPAllowed, settings.IsGoblinPointsAllowed) = (coin == CashShopCoinType.WCoinC, coin == CashShopCoinType.WCoinP, coin == CashShopCoinType.GoblinPoints);
            Assert.That(Enum.GetValues<CashShopCoinType>().Where(x => ShopPrices.IsAllowed(this.World, new(1, CoinType: x))), Is.EqualTo(new[] { coin }));
        }

        var same = ModelBuilder.Definition();
        (same.Group, same.Number) = (14, 13);
        Assert.That(ShopPrices.IsAllowed(this.World, new(1, same)), Is.True);
        same.Number = 14;
        Assert.That(ShopPrices.IsAllowed(this.World, new(1, same)), Is.False);
        (same.Group, same.Number) = (12, 13);
        Assert.That(ShopPrices.IsAllowed(this.World, new(1, same)), Is.False);
    }

    /// <summary>The packet has only two bytes for the number of items.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HighestAmountAsync()
    {
        this.UseSettings(true);
        (this._feature.Configuration!.MaximumItemAmount, this._feature.Configuration.MaximumCoinAmount) = (100_000, 100_000);
        await this.OfferAsync(this.Bob, First).ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Bob, "/shopprice 1 65536 bless").ConfigureAwait(false), Is.EqualTo("BlueNormal: The price can be 65535 Jewel of Bless at most."));
        Assert.That(await this.WriteAsync(this.Bob, "/shopprice 1 65536 wcoinc").ConfigureAwait(false), Is.EqualTo("BlueNormal: Horn now costs 65536 WCoin (C)."));
    }

    /// <inheritdoc />
    protected override void Prepare()
    {
        this.World.Restrictions = this._restrictions;
        this.Add<ShopPriceChatCommandPlugIn>();
        (this._bless, this._horn) = (ModelBuilder.Definition(), ModelBuilder.Definition());
        (this._bless.Group, this._bless.Number, this._bless.Name) = (14, 13, "Jewel of Bless");
        (this._horn.Group, this._horn.Number, this._horn.Name) = (13, 2, "Big Horn");
    }

    /// <inheritdoc />
    protected override void Prepare(Model.Character character)
        => character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 50) { Id = Guid.NewGuid() });

    private void UseSettings(bool areCoinsAllowed)
    {
        this._feature.Configuration = new()
        {
            PriceItems = [this._bless, this._horn],
            IsWCoinCAllowed = areCoinsAllowed,
            IsWCoinPAllowed = areCoinsAllowed,
            IsGoblinPointsAllowed = areCoinsAllowed,
            MaximumCoinAmount = 5000,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(this._feature);
    }

    private async Task<Item> OfferAsync(Player player, int slot)
    {
        var definition = ModelBuilder.Definition();
        (definition.Width, definition.Height, definition.Name) = (1, 1, "Horn");
        var item = ModelBuilder.Item(definition);
        Assert.That(await player.ShopStorage!.AddItemAsync((byte)slot, item).ConfigureAwait(false), Is.True);
        Log(player);
        return item;
    }
}
