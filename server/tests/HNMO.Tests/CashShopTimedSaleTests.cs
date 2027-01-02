// <copyright file="CashShopTimedSaleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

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
using HNMO.Interfaces;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for timed cash shop package sale windows (R36).
/// </summary>
[TestFixture]
public class CashShopTimedSaleTests
{
    private const int PackageSeq = 98;
    private const int PriceSeq = 37;
    private const int ItemPrice = 100;

    private readonly CashShopActions _actions = new();

    /// <summary>Restores the default UTC clock after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        CashShopActions.UtcNow = static () => DateTime.UtcNow;
    }

    /// <summary>Both empty means always on sale, matching existing server behavior.</summary>
    [Test]
    public void EmptyWindowIsAlwaysOnSale()
    {
        var package = new BasicModel.CashShopPackage
        {
            Id = Guid.NewGuid(),
            PackageSequence = PackageSeq,
            CoinType = CashShopCoinType.WCoinC,
            IsForSale = true,
        };
        package.Products.Add(CreateProduct(22, PriceSeq, ItemPrice));
        var config = new BasicModel.CashShopConfiguration();
        config.Packages.Add(package);

        var now = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        Assert.That(package.HasValidSaleWindow(), Is.True);
        Assert.That(package.GetSaleWindowState(now), Is.EqualTo(CashShopSaleWindowState.Always));
        Assert.That(package.IsWithinSaleWindow(now), Is.True);

        var offered = CashShopPrice.GetOffered(config, _ => true, now);
        Assert.That(offered, Has.Count.EqualTo(1));
        Assert.That(offered[0].SaleEndUtc, Is.Null);
    }

    /// <summary>End before or equal to start is invalid and excluded from offered prices.</summary>
    [Test]
    public void InvalidWindowIsRefusedAndExcluded()
    {
        var t = new DateTime(2027, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var equal = CreateSinglePackageConfig(t, t);
        var reversed = CreateSinglePackageConfig(t.AddHours(2), t);

        Assert.That(equal.Packages.Single().HasValidSaleWindow(), Is.False);
        Assert.That(equal.Packages.Single().GetSaleWindowState(t), Is.EqualTo(CashShopSaleWindowState.Invalid));
        Assert.That(CashShopPrice.GetOffered(equal, _ => true, t), Is.Empty);

        Assert.That(reversed.Packages.Single().HasValidSaleWindow(), Is.False);
        Assert.That(reversed.Packages.Single().GetSaleWindowState(t), Is.EqualTo(CashShopSaleWindowState.Invalid));
        Assert.That(CashShopPrice.GetOffered(reversed, _ => true, t), Is.Empty);
    }

    /// <summary>Two seasons with different sale windows are evaluated independently.</summary>
    [Test]
    public void TwoSeasonsHaveIndependentSaleWindows()
    {
        var now = new DateTime(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc);
        var season6 = CreateSinglePackageConfig(now.AddHours(-1), now.AddHours(5));
        var season9 = CreateSinglePackageConfig(now.AddHours(2), now.AddHours(8));

        var s6Offered = CashShopPrice.GetOffered(season6, _ => true, now);
        var s9Offered = CashShopPrice.GetOffered(season9, _ => true, now);

        Assert.That(s6Offered, Has.Count.EqualTo(1));
        Assert.That(s6Offered[0].SaleEndUtc, Is.EqualTo(now.AddHours(5)));
        Assert.That(s9Offered, Is.Empty);
    }

    /// <summary>Buying before start, at the exact end instant, or after end deducts nothing and explains why.</summary>
    [Test]
    public async Task BuyEnforcesWindowBeforeDuringAtEndAndAfterAsync()
    {
        var start = new DateTime(2027, 1, 10, 10, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc);
        var (player, package) = await this.CreatePlayerAsync(start, end).ConfigureAwait(false);

        // Before start
        CashShopActions.UtcNow = () => start.AddSeconds(-1);
        await this._actions.BuyAsync(player, PackageSeq, PriceSeq, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(1000));
        VerifyResult(player, CashShopBuyResult.NotForSale);
        VerifyNotice(player, nameof(PlayerMessage.CashShopSaleNotStarted));

        // Open shop during window, then buy at the exact moment the sale ends
        CashShopActions.UtcNow = () => start.AddMinutes(30);
        await this._actions.OpenAsync(player).ConfigureAwait(false);

        CashShopActions.UtcNow = () => end;
        await this._actions.BuyAsync(player, PackageSeq, PriceSeq, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(player.Account.WCoinC, Is.EqualTo(1000));
        VerifyResult(player, CashShopBuyResult.NotForSale);
        VerifyNotice(player, nameof(PlayerMessage.CashShopSaleEnded));

        // After end
        CashShopActions.UtcNow = () => end.AddMinutes(5);
        await this._actions.BuyAsync(player, PackageSeq, PriceSeq, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(player.Account.WCoinC, Is.EqualTo(1000));
        VerifyResult(player, CashShopBuyResult.NotForSale);
        VerifyNotice(player, nameof(PlayerMessage.CashShopSaleEnded));

        // During window succeeds
        Assert.That(package.IsWithinSaleWindow(start), Is.True);
        CashShopActions.UtcNow = () => start;
        await this._actions.OpenAsync(player).ConfigureAwait(false);
        await this._actions.BuyAsync(player, PackageSeq, PriceSeq, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(player.Account.WCoinC, Is.EqualTo(1000 - ItemPrice));
        VerifyResult(player, CashShopBuyResult.Success);
    }

    /// <summary>Companion packet C2 F5 88 carries package sequence and remaining seconds (never wall clock), and clears when timers end.</summary>
    [Test]
    public async Task SaleTimersPacketSendsSecondsLeftAndClearsAsync()
    {
        var now = new DateTime(2027, 1, 10, 10, 0, 0, DateTimeKind.Utc);
        var end = now.AddSeconds(3600);
        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer();

        var plugin = new HNMO.GameServer.RemoteView.CashShop.ShowCashShopPricesExtendedPlugIn(player);
        await plugin.SendSaleTimersAsync(player.Connection!, [new CashShopPrice(PackageSeq, PriceSeq, ItemPrice, CashShopCoinType.WCoinC, end)], now).ConfigureAwait(false);
        var first = output.ToArray();
        Assert.That(first, Has.Length.EqualTo(15));
        Assert.That(first[0], Is.EqualTo(0xC2));
        Assert.That(first[3], Is.EqualTo(0xF5));
        Assert.That(first[4], Is.EqualTo(0x88));
        Assert.That(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(first.AsSpan(5, 2)), Is.EqualTo(1));
        Assert.That(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(first.AsSpan(7, 4)), Is.EqualTo((uint)PackageSeq));
        Assert.That(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(first.AsSpan(11, 4)), Is.EqualTo(3600u));

        // Clearing all timers emits count = 0 once (7 bytes), then stays silent while no timers exist.
        await plugin.SendSaleTimersAsync(player.Connection!, [new CashShopPrice(PackageSeq, PriceSeq, ItemPrice, CashShopCoinType.WCoinC, null)], now).ConfigureAwait(false);
        var afterClear = output.ToArray();
        Assert.That(afterClear, Has.Length.EqualTo(22));
        Assert.That(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(afterClear.AsSpan(15 + 5, 2)), Is.EqualTo(0));

        await plugin.SendSaleTimersAsync(player.Connection!, [new CashShopPrice(PackageSeq, PriceSeq, ItemPrice, CashShopCoinType.WCoinC, null)], now).ConfigureAwait(false);
        Assert.That(output.ToArray(), Has.Length.EqualTo(22));
    }

    private static BasicModel.CashShopConfiguration CreateSinglePackageConfig(DateTime? startUtc, DateTime? endUtc)
    {
        var package = new BasicModel.CashShopPackage
        {
            Id = Guid.NewGuid(),
            PackageSequence = PackageSeq,
            CoinType = CashShopCoinType.WCoinC,
            IsForSale = true,
            SaleStartUtc = startUtc,
            SaleEndUtc = endUtc,
        };
        package.Products.Add(CreateProduct(22, PriceSeq, ItemPrice));
        var config = new BasicModel.CashShopConfiguration();
        config.Packages.Add(package);
        return config;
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

    private async ValueTask<(Player Player, BasicModel.CashShopPackage Package)> CreatePlayerAsync(DateTime? startUtc, DateTime? endUtc)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, true);
        var config = CreateSinglePackageConfig(startUtc, endUtc);
        player.GameContext.Configuration.CashShopConfiguration = config;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        player.Account!.WCoinC = 1000;
        CashShopActions.UtcNow = () => startUtc?.AddMinutes(10) ?? DateTime.UtcNow;
        await this._actions.OpenAsync(player).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>()!).Invocations.Clear();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Invocations.Clear();
        return (player, (BasicModel.CashShopPackage)config.Packages.Single());
    }

    private static void VerifyResult(Player player, CashShopBuyResult expected)
    {
        var viewMock = Mock.Get(player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>()!);
        viewMock.Verify(v => v.ShowBuyResultAsync(expected), Times.Once);
        viewMock.Invocations.Clear();
    }

    private static void VerifyNotice(Player player, string messageKey)
    {
        var msgMock = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        var expected = PlayerMessage.ResourceManager.GetString(messageKey, player.Culture)!.Split('{')[0];
        msgMock.Verify(m => m.ShowMessageAsync(It.Is<string>(text => text.StartsWith(expected, StringComparison.Ordinal)), MessageType.BlueNormal), Times.Once);
        msgMock.Invocations.Clear();
    }
}
