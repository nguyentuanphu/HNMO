// <copyright file="ShopViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Views.PlayerShop;

/// <summary>Tests the views of the shops of players.</summary>
[TestFixture]
internal class ShopViewTests : ItemViewTestBase
{
    private const string SellerName = "53 65 6C 6C 65 72 00 00 00 00 ";
    private const string ShopName = "53 68 6F 70 ";

    /// <summary>What was asked for has the place of the second code.</summary>
    private const int ActionOffset = 4;

    /// <summary>SHOP-PRICE-06, and only extended clients know it.</summary>
    [Test]
    public async Task CurrenciesAsync()
    {
        Assert.That(this.Player.ViewPlugIns.GetPlugIn<IShowShopCurrenciesPlugIn>(), Is.Null);
        this.Player.ClientVersion = Extended;
        var jewel = this.Items.Define(14, 13);
        Assert.That(await this.ShowOneAsync<IShowShopCurrenciesPlugIn>(x => x.ShowShopCurrenciesAsync([jewel], [CashShopCoinType.GoblinPoints])).ConfigureAwait(false), Is.EqualTo(Hex("C1 09 3F 0A 02 0D E0 F2 FF")));
        Assert.That(await this.ShowOneAsync<IShowShopCurrenciesPlugIn>(x => x.ShowShopCurrenciesAsync([], [])).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 3F 0A 00")));
    }

    /// <summary>The items of a shop with 20 bytes each. What isn't sold for money is left out.</summary>
    [Test]
    public async Task ItemsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var seller = await this.SellerAsync().ConfigureAwait(false);
        string head = $"{Id(seller.Id)} {SellerName} {ShopName} {Zeros(32)}";
        var expected = Hex($"C2 00 5F 3F 05 01 {head} 02 CC {SmallSword} {Zeros(3)} E8 03 00 00 CF {SmallJewel} {Zeros(3)} 00 00 00 00");
        Assert.That(await this.ShowOneAsync<IShowShopItemListPlugIn>(x => x.ShowShopItemListAsync(seller, false)).ConfigureAwait(false), Is.EqualTo(expected));
        expected[ActionOffset] = 19;
        Assert.That(await this.ShowOneAsync<IShowShopItemListPlugIn>(x => x.ShowShopItemListAsync(seller, true)).ConfigureAwait(false), Is.EqualTo(expected));
    }

    /// <summary>Extended clients see every kind of price, and each item takes as many bytes as it needs.</summary>
    [Test]
    public async Task ExtendedItemsAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var feature = this.AllowCurrencies();
        var seller = await this.SellerAsync().ConfigureAwait(false);
        string head = $"{Id(seller.Id)} {SellerName} {ShopName} {Zeros(32)}";
        var items = $"E8 03 00 00 00 00 00 00 CC {ExtendedSword} 00 00 00 00 0D E0 0C 00 CD {ExtendedJewel} FA 00 00 00 F1 FF 00 00 CE {ExtendedJewel} {Zeros(8)} CF {ExtendedJewel}";
        var expected = Hex($"C2 00 6F 3F 05 01 {head} 04 {items}");
        Assert.That(await this.ShowOneAsync<IShowShopItemListPlugIn>(x => x.ShowShopItemListAsync(seller, false)).ConfigureAwait(false), Is.EqualTo(expected));
        expected[ActionOffset] = 19;
        Assert.That(await this.ShowOneAsync<IShowShopItemListPlugIn>(x => x.ShowShopItemListAsync(seller, true)).ConfigureAwait(false), Is.EqualTo(expected));

        feature.Configuration!.IsWCoinPAllowed = false;
        items = $"E8 03 00 00 00 00 00 00 CC {ExtendedSword} 00 00 00 00 0D E0 0C 00 CD {ExtendedJewel} {Zeros(8)} CF {ExtendedJewel}";
        var packet = await this.ShowOneAsync<IShowShopItemListPlugIn>(x => x.ShowShopItemListAsync(seller, false)).ConfigureAwait(false);
        Assert.That(packet[3..], Is.EqualTo(Hex($"3F 05 01 {head} 03 {items}")));
    }

    /// <summary>Whoever comes into the world is told the currencies, if there are any.</summary>
    [Test]
    public async Task CurrenciesAfterEnterAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var plugIn = new ShowShopCurrenciesAfterEnterWorldPlugIn();
        Task<List<byte[]>> ChangeAsync(State from, State to) => this.ShowAsync<IShowShopCurrenciesPlugIn>(_ => plugIn.PlayerStateChangedAsync(this.Player, from, to));
        Assert.That(await ChangeAsync(PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false), Is.Empty);
        this.AllowCurrencies();
        Assert.That(await ChangeAsync(PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false), Is.EqualTo(new[] { Hex("C1 09 3F 0A 02 0D E0 F1 FF") }));
        Assert.That(await ChangeAsync(PlayerState.NpcDialogOpened, PlayerState.EnteredWorld).ConfigureAwait(false), Is.Empty);
        Assert.That(await ChangeAsync(PlayerState.CharacterSelection, PlayerState.Disconnected).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A player who has left has no shop.</summary>
    /// <param name="version">The version of the client.</param>
    [TestCase("6.3")]
    [TestCase("106.3")]
    public async Task NoShopAsync(string version)
    {
        this.Player.ClientVersion = Version(version);
        Assert.That(await this.ShowAsync<IShowShopItemListPlugIn>(x => x.ShowShopItemListAsync(this.Player, false)).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A list of shops. Somebody without a shop keeps an empty place, and a name is cut if it's too long.</summary>
    [Test]
    public async Task ShopsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var seller = await this.SellerAsync().ConfigureAwait(false);
        var (nobody, _) = await this.World.LogInAsync().ConfigureAwait(false);
        this.Character.StoreName = new string('a', 35) + "\u1EA1";
        var expected = Hex($"C2 00 78 3F 00 03 {Id(seller.Id)} {ShopName} {Zeros(32)} {Zeros(38)} 02 00 {string.Concat(Enumerable.Repeat("61 ", 35))} 00");
        Assert.That(await this.ShowOneAsync<IShowShopsOfPlayersPlugIn>(x => x.ShowShopsOfPlayersAsync([seller, nobody, this.Player])).ConfigureAwait(false), Is.EqualTo(expected));
    }

    /// <summary>The owner gets an answer, and the others see the shop.</summary>
    [Test]
    public async Task OpenedAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var seller = await this.SellerAsync().ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IPlayerShopOpenedPlugIn>(x => x.PlayerShopOpenedAsync(this.Player)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 3F 02 01")));
        Assert.That(await this.ShowOneAsync<IPlayerShopOpenedPlugIn>(x => x.PlayerShopOpenFailedAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 3F 02 00")));
        Assert.That(await this.ShowOneAsync<IPlayerShopOpenedPlugIn>(x => x.PlayerShopOpenedAsync(seller)).ConfigureAwait(false), Is.EqualTo(Hex($"C2 00 2C 3F 00 01 {Id(seller.Id)} {ShopName} {Zeros(32)}")));
    }

    /// <summary>A closed shop closes its dialog too.</summary>
    [Test]
    public async Task ClosedAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var seller = await this.SellerAsync().ConfigureAwait(false);
        Assert.That(await this.ShowAsync<IPlayerShopClosedPlugIn>(x => x.PlayerShopClosedAsync(seller)).ConfigureAwait(false), Is.EqualTo(new[] { Hex($"C1 06 3F 12 {Id(seller.Id)}"), Hex($"C1 07 3F 03 01 {Id(seller.Id)}") }));
        Assert.That(await this.ShowAsync<IPlayerShopClosedPlugIn>(x => x.PlayerShopClosedAsync(this.Player)).ConfigureAwait(false), Is.EqualTo(new[] { Hex("C1 06 3F 12 02 00"), Hex("C1 07 3F 03 01 02 00") }));
    }

    private static string Id(ushort id) => $"{id >> 8:X2} {id & 0xFF:X2}";

    private static string Zeros(int count) => string.Concat(Enumerable.Repeat("00 ", count));

    private PlayerShopCurrenciesFeaturePlugIn AllowCurrencies()
    {
        var feature = new PlayerShopCurrenciesFeaturePlugIn { Configuration = new() { PriceItems = [this.Items.Define(14, 13)], IsWCoinPAllowed = true } };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<GameLogic.PlugIns.IFeaturePlugIn>(feature);
        return feature;
    }

    private Task<Player> SellerAsync() => this.OtherAsync(x =>
    {
        x.StoreName = "Shop";
        ShopPrice.Set(this.Sword(204, x.Inventory), new(1000));
        ShopPrice.Set(this.Jewel(205, x.Inventory), new(12, this.Items.Define(14, 13)));
        ShopPrice.Set(this.Jewel(206, x.Inventory), new(250, CoinType: CashShopCoinType.WCoinP));
        this.Jewel(207, x.Inventory);
    });
}
