// <copyright file="CashShopShownPricesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Buffers.Binary;
using System.Text.Json;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameServer.MessageHandler.CashShop;
using HNMO.GameServer.RemoteView.CashShop;
using HNMO.Interfaces;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests that the game shows the prices which the server charges, and that nobody pays more than the game showed.
/// </summary>
[TestFixture]
public class CashShopShownPricesTests
{
    // Numbers and prices of the script file: 98 has the options 37 (100) and 38 (400), 162 is a bundle for 500.
    private const int OptionsPackage = 98;
    private const int FirstOption = 37;
    private const int FirstOptionPrice = 100;
    private const int SecondOption = 38;
    private const int SecondOptionPrice = 400;
    private const int BundlePackage = 162;
    private const int BundlePrice = 500;

    private readonly CashShopActions _actions = new();

    /// <summary>
    /// The prices are sent when the shop opens, and again only after a change. The changed price and coin are in them.
    /// </summary>
    [Test]
    public async Task OpenSendsThePricesOnceAsync()
    {
        var (player, lists) = await this.CreatePlayerAsync().ConfigureAwait(false);
        this._actions.ConfirmPrices(player, lists.Single().Number);
        await this._actions.OpenAsync(player).ConfigureAwait(false);
        Assert.That(lists, Has.Count.EqualTo(1));

        var package = GetPackage(player, OptionsPackage);
        package.Products.First().Price = 250;
        package.CoinType = CashShopCoinType.GoblinPoints;
        await this._actions.OpenAsync(player).ConfigureAwait(false);

        Assert.That(lists, Has.Count.EqualTo(2));
        Assert.That(lists[1].Prices, Is.EqualTo(new CashShopPrice[]
        {
            new(OptionsPackage, FirstOption, 250, CashShopCoinType.GoblinPoints),
            new(OptionsPackage, SecondOption, SecondOptionPrice, CashShopCoinType.GoblinPoints),
            new(BundlePackage, 0, BundlePrice, CashShopCoinType.WCoinC),
        }));
    }

    /// <summary>
    /// The host changes a price while the shop is open: nothing is bought, the new prices are sent, and the next try
    /// works without opening the shop again.
    /// </summary>
    [Test]
    public async Task NextTryAfterAChangeWorksAsync()
    {
        var (player, lists) = await this.CreatePlayerAsync().ConfigureAwait(false);
        this._actions.ConfirmPrices(player, lists.Single().Number);
        GetPackage(player, OptionsPackage).Products.First().Price = 250;

        await this.BuyAsync(player, FirstOption).ConfigureAwait(false);
        VerifyResult(player, CashShopBuyResult.NotForSale);
        VerifyNotice(player, nameof(PlayerMessage.CashShopPricesUpdated));
        Assert.That(player.Account!.WCoinC, Is.EqualTo(1000));
        Assert.That(lists, Has.Count.EqualTo(2));

        // The game didn't confirm the new prices yet, so it may still show the old one.
        await this.BuyAsync(player, FirstOption).ConfigureAwait(false);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(1000));

        this._actions.ConfirmPrices(player, lists[^1].Number);
        await this.BuyAsync(player, FirstOption).ConfigureAwait(false);
        VerifyResult(player, CashShopBuyResult.Success);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(750));
    }

    /// <summary>
    /// The host changes the coin while the shop is open: the player gets the right coin with the new prices.
    /// </summary>
    [Test]
    public async Task ChangedCoinIsSentAgainAsync()
    {
        var (player, lists) = await this.CreatePlayerAsync().ConfigureAwait(false);
        this._actions.ConfirmPrices(player, lists.Single().Number);
        GetPackage(player, OptionsPackage).CoinType = CashShopCoinType.WCoinP;

        await this.BuyAsync(player, FirstOption).ConfigureAwait(false);

        Assert.That(player.Account!.WCoinC, Is.EqualTo(1000));
        Assert.That(lists, Has.Count.EqualTo(2));
        Assert.That(lists[1].Prices[0].CoinType, Is.EqualTo(CashShopCoinType.WCoinP));
        VerifyNotice(player, nameof(PlayerMessage.CashShopPricesUpdated));
    }

    /// <summary>
    /// A gift is refused and explained in the same way.
    /// </summary>
    [Test]
    public async Task GiftAfterAChangeIsRefusedAsync()
    {
        var (player, lists) = await this.CreatePlayerAsync().ConfigureAwait(false);
        this._actions.ConfirmPrices(player, lists.Single().Number);
        GetPackage(player, OptionsPackage).Products.First().Price = 250;
        var recipient = player.PersistenceContext.CreateNew<Account>();
        recipient.LoginName = "recipient";
        var recipientCharacter = player.PersistenceContext.CreateNew<Character>();
        recipientCharacter.Name = "Somebody";
        recipient.Characters.Add(recipientCharacter);
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        await this._actions.GiftAsync(player, OptionsPackage, FirstOption, CashShopCoinType.WCoinC, "Somebody", string.Empty).ConfigureAwait(false);

        Assert.That(player.Account!.WCoinC, Is.EqualTo(1000));
        Assert.That(lists, Has.Count.EqualTo(2));
        VerifyNotice(player, nameof(PlayerMessage.CashShopPricesUpdated));
    }

    /// <summary>
    /// A game which can't show the server's prices shows the ones of its script: a higher price is refused with a
    /// notice, a lower one is charged.
    /// </summary>
    /// <param name="price">The price of the host.</param>
    /// <param name="isBought">If set to <c>true</c>, the item is bought.</param>
    [TestCase(FirstOptionPrice, true)]
    [TestCase(FirstOptionPrice - 60, true)]
    [TestCase(FirstOptionPrice + 1, false)]
    public async Task GameWithoutServerPricesAsync(int price, bool isBought)
    {
        var (player, _) = await this.CreatePlayerAsync(false, price).ConfigureAwait(false);

        await this.BuyAsync(player, FirstOption).ConfigureAwait(false);

        VerifyResult(player, isBought ? CashShopBuyResult.Success : CashShopBuyResult.NotForSale);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(isBought ? 1000 - price : 1000));
        if (!isBought)
        {
            VerifyNotice(player, nameof(PlayerMessage.CashShopHigherPriceThanShown));
        }
    }

    /// <summary>
    /// A game which didn't confirm the prices, for example because a part got lost, shows the script's as well.
    /// </summary>
    [Test]
    public async Task UnconfirmedHigherPriceIsRefusedAsync()
    {
        var (player, lists) = await this.CreatePlayerAsync(true, FirstOptionPrice + 1).ConfigureAwait(false);

        await this.BuyAsync(player, FirstOption).ConfigureAwait(false);
        VerifyResult(player, CashShopBuyResult.NotForSale);
        Assert.That(lists, Has.Count.EqualTo(2));

        this._actions.ConfirmPrices(player, lists[1].Number);
        await this.BuyAsync(player, FirstOption).ConfigureAwait(false);
        VerifyResult(player, CashShopBuyResult.Success);
    }

    /// <summary>
    /// The server doesn't send lists without end to a game which never confirms one, and a wrong number confirms nothing.
    /// </summary>
    [Test]
    public async Task GameWhichNeverConfirmsAsync()
    {
        var (player, lists) = await this.CreatePlayerAsync(true, FirstOptionPrice + 1).ConfigureAwait(false);
        this._actions.ConfirmPrices(player, 4711);
        for (var i = 0; i < 10; i++)
        {
            await this.BuyAsync(player, FirstOption).ConfigureAwait(false);
        }

        Assert.That(lists, Has.Count.EqualTo(4));
        Assert.That(player.Account!.WCoinC, Is.EqualTo(1000));
        VerifyNotice(player, nameof(PlayerMessage.CashShopPricesUpdated), 3);
        VerifyNotice(player, nameof(PlayerMessage.CashShopHigherPriceThanShown), 7);
    }

    /// <summary>
    /// The script's prices are known for each option and for bundles, but not for a host's own script version.
    /// </summary>
    [Test]
    public void ScriptPrices()
    {
        var configuration = new CashShopConfiguration { ScriptSaleZone = 512, ScriptYear = 2012, ScriptYearId = 84 };
        Assert.That(PriceOf(OptionsPackage, FirstOption), Is.EqualTo(FirstOptionPrice));
        Assert.That(PriceOf(OptionsPackage, SecondOption), Is.EqualTo(SecondOptionPrice));
        Assert.That(PriceOf(BundlePackage, 0), Is.EqualTo(BundlePrice));
        Assert.That(PriceOf(4711, 0), Is.Null);
        configuration.ScriptYearId = 85;
        Assert.That(PriceOf(BundlePackage, 0), Is.Null);

        int? PriceOf(int package, int option) => CashShopScriptPrices.TryGet(configuration, package, option, out var price) ? price : null;
    }

    /// <summary>
    /// The messages with a changed price and coin, which the tests of both games read (cash-shop-prices.json).
    /// </summary>
    [Test]
    public async Task MessagesForBothGamesAsync()
    {
        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer();
        var configuration = CreateConfiguration(250);
        configuration.Packages.First().CoinType = CashShopCoinType.WCoinP;

        await new ShowCashShopPricesExtendedPlugIn(player).ShowPricesAsync(7, CashShopPrice.GetOffered(configuration)).ConfigureAwait(false);

        var messages = Split(output.ToArray());
        Assert.That(messages, Has.Count.EqualTo(1));
        Assert.That(messages[0], Has.Length.EqualTo(15 + (3 * 16)));
        Assert.That(messages[0][..5], Is.EqualTo(new byte[] { 0xC2, 0, 15 + (3 * 16), 0xD2, 0x16 }));
        DesktopAnswerFiles.Check("cash-shop-prices", JsonSerializer.Serialize(new { messages = messages.Select(Convert.ToHexString) }));
    }

    /// <summary>
    /// Many prices are split into several messages. Each tells how many there are in all, so a missing part is noticed.
    /// </summary>
    [Test]
    public async Task ManyPricesAreSplitAsync()
    {
        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer();
        var prices = Enumerable.Range(1, 450).Select(i => new CashShopPrice(i, 0, i * 10, CashShopCoinType.WCoinC)).ToList();

        await new ShowCashShopPricesExtendedPlugIn(player).ShowPricesAsync(1, prices).ConfigureAwait(false);

        var parts = Split(output.ToArray()).Select(m => (Total: ReadShort(m, 9), First: ReadShort(m, 11), Count: ReadShort(m, 13))).ToList();
        Assert.That(parts, Is.EqualTo(new[] { (450, 0, 200), (450, 200, 200), (450, 400, 50) }));

        static int ReadShort(byte[] message, int at) => BinaryPrimitives.ReadUInt16LittleEndian(message.AsSpan(at));
    }

    /// <summary>
    /// The confirmation of the game is read, and a cut one is ignored.
    /// </summary>
    [Test]
    public async Task ConfirmationIsReadAsync()
    {
        var (player, lists) = await this.CreatePlayerAsync(true, 250).ConfigureAwait(false);
        var handler = new CashShopPricesShownHandlerPlugIn();
        await handler.HandlePacketAsync(player, new byte[] { 0xC1, 5, 0xD2, 0x16, 1 }).ConfigureAwait(false);
        await handler.HandlePacketAsync(player, new byte[] { 0xC1, 8, 0xD2, 0x16, (byte)lists.Single().Number, 0, 0, 0 }).ConfigureAwait(false);

        await this.BuyAsync(player, FirstOption).ConfigureAwait(false);

        VerifyResult(player, CashShopBuyResult.Success);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(750));
    }

    /// <summary>
    /// A package marked not for sale is omitted from the active prices catalog sent to the game.
    /// </summary>
    [Test]
    public async Task HiddenPackageIsOmittedFromShownPricesAsync()
    {
        var (player, lists) = await this.CreatePlayerAsync().ConfigureAwait(false);
        GetPackage(player, BundlePackage).IsForSale = false;
        lists.Clear();
        this._actions.Close(player);

        await this._actions.OpenAsync(player).ConfigureAwait(false);

        Assert.That(lists, Has.Count.EqualTo(1));
        Assert.That(lists[0].Prices.Select(p => p.PackageSequence), Does.Not.Contain(BundlePackage));
        Assert.That(lists[0].Prices.Select(p => p.PackageSequence), Does.Contain(OptionsPackage));
    }

    private static List<byte[]> Split(byte[] data)
    {
        var messages = new List<byte[]>();
        for (var at = 0; at < data.Length;)
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at + 1));
            messages.Add(data[at..(at + length)]);
            at += length;
        }

        return messages;
    }

    private static void VerifyResult(Player player, CashShopBuyResult result)
        => Mock.Get(player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>()!).Verify(v => v.ShowBuyResultAsync(result), Times.Once);

    private static void VerifyNotice(Player player, string key, int times = 1)
    {
        var expected = PlayerMessage.ResourceManager.GetString(key, player.Culture)!.Split('{')[0];
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(text => text.StartsWith(expected, StringComparison.Ordinal)), MessageType.BlueNormal), Times.Exactly(times));
    }

    private static CashShopPackage GetPackage(Player player, int sequence)
        => player.GameContext.Configuration.CashShopConfiguration!.Packages.Single(p => p.PackageSequence == sequence);

    private static CashShopConfiguration CreateConfiguration(int firstOptionPrice)
    {
        var configuration = new BasicModel.CashShopConfiguration { ScriptSaleZone = 512, ScriptYear = 2012, ScriptYearId = 84 };
        var options = new BasicModel.CashShopPackage { Id = Guid.NewGuid(), PackageSequence = OptionsPackage, CoinType = CashShopCoinType.WCoinC, IsForSale = true, IsGiftable = true };
        options.Products.Add(CreateProduct(22, FirstOption, firstOptionPrice));
        options.Products.Add(CreateProduct(22, SecondOption, SecondOptionPrice));
        var bundle = new BasicModel.CashShopPackage { Id = Guid.NewGuid(), PackageSequence = BundlePackage, CoinType = CashShopCoinType.WCoinC, IsForSale = true, IsBundle = true, Price = BundlePrice };
        bundle.Products.Add(CreateProduct(115, 0, 0));
        configuration.Packages.Add(options);
        configuration.Packages.Add(bundle);
        return configuration;
    }

    private static CashShopProduct CreateProduct(int productSequence, int priceSequence, int price) => new BasicModel.CashShopProduct
    {
        Id = Guid.NewGuid(),
        ProductSequence = productSequence,
        PriceSequence = priceSequence,
        Price = price,
        ItemDefinition = new ItemDefinition { Group = 14, Number = 13, Name = new("Item"), Width = 1, Height = 1, Durability = 1 },
        Quantity = 1,
    };

    private ValueTask BuyAsync(Player player, int option) => this._actions.BuyAsync(player, OptionsPackage, option, CashShopCoinType.WCoinC);

    private async ValueTask<(Player Player, List<(uint Number, IReadOnlyList<CashShopPrice> Prices)> Lists)> CreatePlayerAsync(bool showsServerPrices = true, int firstOptionPrice = FirstOptionPrice)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var lists = new List<(uint, IReadOnlyList<CashShopPrice>)>();
        if (showsServerPrices)
        {
            Mock.Get(player.ViewPlugIns.GetPlugIn<IShowCashShopPricesPlugIn>()!)
                .Setup(v => v.ShowPricesAsync(It.IsAny<uint>(), It.IsAny<IReadOnlyList<CashShopPrice>>()))
                .Callback((uint number, IReadOnlyList<CashShopPrice> prices) => lists.Add((number, prices)))
                .Returns(ValueTask.CompletedTask);
        }
        else
        {
            ((MockViewPlugInContainer)player.ViewPlugIns).Remove<IShowCashShopPricesPlugIn>();
        }

        player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, true);
        player.GameContext.Configuration.CashShopConfiguration = CreateConfiguration(firstOptionPrice);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        player.Account!.WCoinC = 1000;
        await this._actions.OpenAsync(player).ConfigureAwait(false);
        return (player, lists);
    }
}
