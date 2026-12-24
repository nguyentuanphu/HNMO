// <copyright file="CashShopViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CashShop;
using HNMO.Network.Packets.ServerToClient;
using Item = HNMO.DataModel.Entities.CashShopStorageItem;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the view of the cash shop.</summary>
[TestFixture]
internal class CashShopViewTests : ViewTestBase
{
    /// <summary>CASHSHOP-01, the coins.</summary>
    [Test]
    public async Task PointsAsync()
    {
        var account = new Model.Account { WCoinC = 100, WCoinP = 20, GoblinPoints = 3 };
        var packet = await this.ShowOneAsync<ICashShopViewPlugIn>(x => x.ShowPointsAsync(account)).ConfigureAwait(false);
        Assert.That(packet[..5], Is.EqualTo(Hex("C1 2D D2 01 00")));
        Assert.That(Enumerable.Range(0, 5).Select(x => BitConverter.ToDouble(packet, 5 + (x * 8))), Is.EqualTo(new[] { 120d, 100, 20, 123, 3 }));
        (account.WCoinC, account.WCoinP) = (int.MaxValue, int.MaxValue);
        packet = await this.ShowOneAsync<ICashShopViewPlugIn>(x => x.ShowPointsAsync(account)).ConfigureAwait(false);
        Assert.That(BitConverter.ToDouble(packet, 5), Is.EqualTo(2d * int.MaxValue));
    }

    /// <summary>CASHSHOP-01, the versions: first the script, then the banner.</summary>
    [Test]
    public async Task VersionsAsync()
    {
        var configuration = new Model.CashShopConfiguration { ScriptSaleZone = 512, ScriptYear = 2012, ScriptYearId = 84, BannerSaleZone = 583, BannerYear = 2011, BannerYearId = 1 };
        var packets = await this.ShowAsync<ICashShopViewPlugIn>(x => x.ShowVersionsAsync(configuration)).ConfigureAwait(false);
        Assert.That(packets, Is.EqualTo(new[] { Hex("C1 0A D2 0C 00 02 DC 07 54 00"), Hex("C1 0A D2 15 47 02 DB 07 01 00") }));
    }

    /// <summary>Clients before Season 6 have no cash shop.</summary>
    [Test]
    public async Task OpenAsync()
    {
        Assert.That(await this.ShowOneAsync<ICashShopViewPlugIn>(x => x.ShowOpenResultAsync(true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 D2 02 01")));
        Assert.That(await this.ShowOneAsync<ICashShopViewPlugIn>(x => x.ShowOpenResultAsync(false)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 D2 02 00")));
        this.Player.ClientVersion = Extended;
        Assert.That(this.Player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>(), Is.Not.Null);
        this.Player.ClientVersion = Classic;
        Assert.That(this.Player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>(), Is.Null);
    }

    /// <summary>The results of buying.</summary>
    /// <param name="result">The result.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(CashShopBuyResult.Success, 0)]
    [TestCase(CashShopBuyResult.NotEnoughCoins, 1)]
    [TestCase(CashShopBuyResult.StorageFull, 2)]
    [TestCase(CashShopBuyResult.NotForSale, 4)]
    [TestCase(CashShopBuyResult.PackageNotFound, 5)]
    [TestCase(CashShopBuyResult.InvalidPriceOption, 6)]
    [TestCase(CashShopBuyResult.RefusedByPlugIn, 6)]
    [TestCase(CashShopBuyResult.WrongCoinType, 9)]
    [TestCase(CashShopBuyResult.SaveFailed, 255)]
    public async Task BuyAsync(CashShopBuyResult result, int expected)
        => Assert.That(await this.ShowOneAsync<ICashShopViewPlugIn>(x => x.ShowBuyResultAsync(result)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 9, 0xD2, 3, (byte)expected, 0, 0, 0, 0]));

    /// <summary>The results of a gift.</summary>
    /// <param name="result">The result.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(CashShopGiftResult.Success, 0)]
    [TestCase(CashShopGiftResult.NotEnoughCoins, 1)]
    [TestCase(CashShopGiftResult.RecipientStorageFull, 2)]
    [TestCase(CashShopGiftResult.RecipientNotFound, 3)]
    [TestCase(CashShopGiftResult.NotForSale, 5)]
    [TestCase(CashShopGiftResult.PackageNotFound, 5)]
    [TestCase(CashShopGiftResult.InvalidPriceOption, 6)]
    [TestCase(CashShopGiftResult.NotGiftable, 7)]
    [TestCase(CashShopGiftResult.RecipientIsOwnAccount, 3)]
    [TestCase(CashShopGiftResult.RefusedByPlugIn, 7)]
    [TestCase(CashShopGiftResult.WrongCoinType, 10)]
    [TestCase(CashShopGiftResult.SaveFailed, 255)]
    public async Task GiftAsync(CashShopGiftResult result, int expected)
        => Assert.That(await this.ShowOneAsync<ICashShopViewPlugIn>(x => x.ShowGiftResultAsync(result)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 17, 0xD2, 4, (byte)expected, .. new byte[12]]));

    /// <summary>The results of using an item.</summary>
    /// <param name="result">The result.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(CashShopUseResult.Success, 0)]
    [TestCase(CashShopUseResult.ItemNotFound, 1)]
    [TestCase(CashShopUseResult.InventoryFull, 21)]
    [TestCase(CashShopUseResult.CannotUse, 22)]
    [TestCase(CashShopUseResult.SaveFailed, 255)]
    public async Task UseAsync(CashShopUseResult result, int expected)
        => Assert.That(await this.ShowOneAsync<ICashShopViewPlugIn>(x => x.ShowUseResultAsync(result)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 5, 0xD2, 0x0B, (byte)expected]));

    /// <summary>A page has 9 items at most. Each item keeps its place among all items of the account.</summary>
    /// <param name="page">The wanted page.</param>
    /// <param name="isGift">Whether gifts are wanted.</param>
    /// <param name="shown">The expected page.</param>
    /// <param name="total">The expected number of all these items.</param>
    /// <param name="indexes">The expected places.</param>
    [TestCase(1, false, 1, 10, 0, 2, 4, 6, 8, 10, 11, 12, 13)]
    [TestCase(2, false, 2, 10, 14)]
    [TestCase(0, false, 1, 10, 0, 2, 4, 6, 8, 10, 11, 12, 13)]
    [TestCase(9, false, 2, 10, 14)]
    [TestCase(1, true, 1, 5, 1, 3, 5, 7, 9)]
    public async Task StorageAsync(int page, bool isGift, int shown, int total, params int[] indexes)
    {
        var items = Enumerable.Range(0, 15).Select(x => new Item { IsGift = x < 10 && x % 2 == 1, ProductSequence = 100 + x, PriceSequence = 200 + x }).ToList();
        var packets = await this.ShowAsync<ICashShopViewPlugIn>(x => x.ShowStorageAsync(items, page, isGift)).ConfigureAwait(false);
        Assert.That(packets[0], Is.EqualTo((byte[])[0xC1, 12, 0xD2, 6, (byte)total, 0, (byte)indexes.Length, 0, (byte)shown, 0, (byte)(isGift ? 1 : 2), 0]));
        Assert.That(packets.Skip(1).Select(x => (int)BitConverter.ToUInt32(x, 4)), Is.EqualTo(indexes));
        Assert.That(packets.Skip(1), Is.All.Matches<byte[]>(x => (x.Length, x[3]) == (isGift ? (244, 0x0E) : (33, 0x0D))));
    }

    /// <summary>Nine items are one page, and no items too.</summary>
    /// <param name="count">The number of items.</param>
    /// <param name="pages">The expected number of pages.</param>
    [TestCase(0, 1)]
    [TestCase(9, 1)]
    [TestCase(18, 2)]
    public async Task PagesAsync(int count, int pages)
    {
        var items = Enumerable.Range(0, count).Select(_ => new Item()).ToList();
        CashShopStorageListResponseRef packet = (await this.ShowAsync<ICashShopViewPlugIn>(x => x.ShowStorageAsync(items, 1, false)).ConfigureAwait(false))[0];
        Assert.That((packet.TotalItemCount, packet.TotalPages, packet.PageIndex), Is.EqualTo(((ushort)count, (ushort)pages, (ushort)1)));
    }

    /// <summary>The bytes of an item and of a gift, whose texts are cut if they are too long.</summary>
    [Test]
    public async Task ItemsAsync()
    {
        const string Start = "00 00 00 00 05 00 00 00 00 00 00 00 04 03 00 00 05 00 00 00 00 00 00 00 00 00 00 00 50";
        var item = new Item { ProductSequence = 0x0304, PriceSequence = 5 };
        var packets = await this.ShowAsync<ICashShopViewPlugIn>(x => x.ShowStorageAsync([item], 1, false)).ConfigureAwait(false);
        Assert.That(packets[1], Is.EqualTo(Hex("C1 21 D2 0D" + Start)));
        (item.IsGift, item.GiftSenderName, item.GiftMessage) = (true, "Friend", "Hello");
        packets = await this.ShowAsync<ICashShopViewPlugIn>(x => x.ShowStorageAsync([item], 1, true)).ConfigureAwait(false);
        Assert.That(packets[1], Is.EqualTo((byte[])[.. Hex("C1 F4 D2 0E" + Start), .. "Friend"u8, 0, 0, 0, 0, 0, .. "Hello"u8, .. new byte[195]]));
        (item.GiftSenderName, item.GiftMessage) = ("VeryLongName", new string('a', 198) + "\u1EA1");
        CashShopGiftStorageItemRef gift = (await this.ShowAsync<ICashShopViewPlugIn>(x => x.ShowStorageAsync([item], 1, true)).ConfigureAwait(false))[1];
        Assert.That((gift.SenderName, gift.Message), Is.EqualTo(("VeryLongNa", new string('a', 198))));
        (item.GiftSenderName, item.GiftMessage) = (null, null);
        gift = (await this.ShowAsync<ICashShopViewPlugIn>(x => x.ShowStorageAsync([item], 1, true)).ConfigureAwait(false))[1];
        Assert.That((gift.SenderName, gift.Message), Is.EqualTo((string.Empty, string.Empty)));
    }
}
