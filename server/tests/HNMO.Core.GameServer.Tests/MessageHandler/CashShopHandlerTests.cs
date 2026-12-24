// <copyright file="CashShopHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameServer.RemoteView;
using HNMO.Core.PlugIns;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the packets about the cash shop.</summary>
[TestFixture]
internal class CashShopHandlerTests : HandlerTestBase
{
    private const string Open = "C1 D2 02 00";

    /// <summary>Makes a shop with a package for each type of coins. All have the price 100.</summary>
    [SetUp]
    public void SetUpShop()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, CashShopFeaturePlugIn>();
        var kind = ModelBuilder.Definition();
        (kind.Width, kind.Height, kind.Name, kind.Durability, kind.IsActive) = (1, 1, "thing", 1, true);
        var shop = new Model.CashShopConfiguration { Id = Guid.NewGuid() };
        foreach (var coinType in Enum.GetValues<CashShopCoinType>())
        {
            var package = new Model.CashShopPackage { Id = Guid.NewGuid(), PackageSequence = 1 + (int)coinType, CoinType = coinType, IsForSale = true, IsGiftable = true };
            package.Products.Add(new Model.CashShopProduct { Id = Guid.NewGuid(), ProductSequence = 0x0201, PriceSequence = 0x0102, Price = 100, ItemDefinition = kind });
            shop.Packages.Add(package);
        }

        this.World.Configuration.CashShopConfiguration = shop;
        (this.Account.WCoinC, this.Account.WCoinP, this.Account.GoblinPoints) = (1000, 1000, 1000);
    }

    /// <summary>VP-CASH-01 to VP-CASH-03, and an unknown type of coins. Each package only takes its own type.</summary>
    /// <param name="coinIndex">The number of the client.</param>
    /// <param name="package">The package.</param>
    /// <param name="isBought">Whether it's bought.</param>
    [TestCase("FC010000", 1, true)]
    [TestCase("FD010000", 2, true)]
    [TestCase("00000000", 3, true)]
    [TestCase("FD010000", 1, false)]
    [TestCase("01000000", 3, false)]
    public async Task BuyAsync(string coinIndex, int package, bool isBought)
    {
        await this.EnterShopAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.SendAsync(Open).ConfigureAwait(false), Is.EqualTo(new[] { Hex("C1 05 D2 02 01") }));
        var answers = await this.SendAsync($"C1 D2 03 0{package}000000 00000000 02010000 0000 {coinIndex} 00").ConfigureAwait(false);
        Assert.That(answers.Select(x => x[3]), Is.EqualTo(isBought ? new byte[] { 3, 1 } : [3]));
        Assert.That(answers[0][4], isBought ? Is.Zero : Is.Not.Zero);
        var coins = new[] { this.Account.WCoinC, this.Account.WCoinP, this.Account.GoblinPoints };
        Assert.That(coins.Select((x, i) => x == (isBought && i == package - 1 ? 900 : 1000)), Is.All.True);
    }

    /// <summary>The coins, and that the closed shop sells nothing.</summary>
    [Test]
    public async Task PointsAndCloseAsync()
    {
        await this.EnterShopAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.SendAsync("C1 D2 01").ConfigureAwait(false), Is.Empty);
        await this.SendAsync(Open).ConfigureAwait(false);
        var points = (await this.SendAsync("C1 D2 01").ConfigureAwait(false)).Single();
        Assert.That((points.Length, points[2], points[3], BitConverter.ToDouble(points, 13)), Is.EqualTo((45, (byte)0xD2, (byte)1, 1000d)));
        Assert.That(await this.SendAsync("C1 D2 02 01").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.SendAsync("C1 D2 03 01000000 00000000 02010000 0000 FC010000 00").ConfigureAwait(false), Is.Empty);
        Assert.That(this.Account.WCoinC, Is.EqualTo(1000));
    }

    /// <summary>VP-CASH-04: the letter G asks for the gifts, everything else for what the player has bought. The highest page is the last one.</summary>
    [Test]
    public async Task StorageAsync()
    {
        await this.EnterShopAsync(SeasonSix).ConfigureAwait(false);
        await this.SendAsync(Open).ConfigureAwait(false);
        this.AddToStorage(false);
        this.AddToStorage(true);
        this.AddToStorage(true);
        foreach (var (type, count, code) in new[] { ("53", 1, 0x0D), ("47", 2, 0x0E), ("00", 1, 0x0D) })
        {
            foreach (var page in new[] { "01000000", "FFFFFFFF" })
            {
                foreach (var end in new[] { string.Empty, "00" })
                {
                    var answers = await this.SendAsync($"C1 D2 05 {page} {type} {end}").ConfigureAwait(false);
                    Assert.That(answers.Select(x => (int)x[3]), Is.EqualTo(Enumerable.Repeat(code, count).Prepend(6)));
                    Assert.That((answers[0][4], answers[0][8]), Is.EqualTo(((byte)count, (byte)1)));
                }
            }
        }
    }

    /// <summary>What the storage has shown can be taken out with the same numbers.</summary>
    [Test]
    public async Task UseAsync()
    {
        await this.EnterShopAsync(SeasonSix).ConfigureAwait(false);
        await this.SendAsync(Open).ConfigureAwait(false);
        this.AddToStorage(false);
        Assert.That(await this.SendAsync("C1 D2 0B 01000000 02010000 0000 50").ConfigureAwait(false), Has.One.Matches<byte[]>(x => x[2] == 0xD2 && x[3] == 0x0B && x[4] != 0));
        Assert.That(this.Player.Inventory!.Items, Is.Empty);
        Assert.That(await this.SendAsync("C1 D2 0B 00000000 02010000 0000 50").ConfigureAwait(false), Has.One.EqualTo(Hex("C1 05 D2 0B 00")));
        Assert.That(this.Player.Inventory.Items.Count(), Is.EqualTo(1));
    }

    /// <summary>A gift needs the name and the text at their places.</summary>
    [Test]
    public async Task GiftAsync()
    {
        await this.EnterShopAsync(SeasonSix).ConfigureAwait(false);
        var friend = new Model.Account { Id = Guid.NewGuid(), LoginName = "friend" };
        var character = this.World.Character();
        character.Name = "Friend";
        friend.Characters.Add(character);
        this.Player.PersistenceContext.Attach(friend);
        await this.SendAsync(Open).ConfigureAwait(false);
        var answers = await this.SendAsync($"C1 D2 04 01000000 00000000 02010000 00000000 0000 FC010000 00 {Text("Friend", 11)} {Text("Hi", 200)}").ConfigureAwait(false);
        Assert.That(answers.Select(x => x[3]), Is.EqualTo(new byte[] { 4, 1 }));
        Assert.That(answers[0][4], Is.Zero);
        var gift = (await this.Player.PersistenceContext.GetCashShopStorageItemsAsync(friend.Id).ConfigureAwait(false)).Single();
        Assert.That((gift.IsGift, gift.GiftMessage, gift.PriceSequence, this.Account.WCoinC), Is.EqualTo((true, "Hi", 0x0102, 900)));
    }

    /// <summary>Season 9 has the shop, too. The classic realm has none, and the Arena refuses everything.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="isOpen">Whether the shop opens.</param>
    [TestCase(RealmKind.SeasonNine, true)]
    [TestCase(RealmKind.Classic, false)]
    [TestCase(RealmKind.Arena, false)]
    public async Task RealmsAsync(RealmKind realm, bool isOpen)
    {
        this.World.Realm = realm;
        if (realm == RealmKind.Classic)
        {
            this.World.PlugInManager.DeactivatePlugIn<CashShopFeaturePlugIn>();
        }

        await this.EnterShopAsync(Extended).ConfigureAwait(false);
        Assert.That((await this.SendAsync(Open).ConfigureAwait(false)).Where(x => x[2] == 0xD2), Is.EqualTo(realm == RealmKind.Arena ? [] : new[] { Hex($"C1 05 D2 02 0{(isOpen ? 1 : 0)}") }));
        Assert.That((await this.SendAsync("C1 D2 01").ConfigureAwait(false)).Count(x => x[2] == 0xD2), Is.EqualTo(isOpen ? 1 : 0));
    }

    private async Task EnterShopAsync(ClientVersion version)
    {
        await this.EnterAsync(version).ConfigureAwait(false);
        this.Player.CurrentMap!.Terrain.SafezoneMap[this.Player.Position.X, this.Player.Position.Y] = true;
    }

    private void AddToStorage(bool isGift)
    {
        var item = this.Player.PersistenceContext.CreateNew<CashShopStorageItem>();
        (item.AccountId, item.ProductSequence, item.PriceSequence, item.IsGift) = (((Model.Account)this.Account).Id, 0x0201, 0x0102, isGift);
    }
}
