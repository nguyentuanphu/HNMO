// <copyright file="CashShopCatalogChangeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.ComponentModel;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameServer.RemoteView.CashShop;
using HNMO.Persistence;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests that a change of the cash shop catalog can't change what a player pays or gets.
/// </summary>
[TestFixture]
public class CashShopCatalogChangeTests
{
    private const int JewelPackage = 100;
    private const int JewelPrice = 11;
    private const int PotionPackage = 200;
    private const int PotionPrice = 21;
    private const int JewelCode = (14 * 512) + 13;
    private const string RecipientName = "Recipient";

    private readonly CashShopActions _actions = new();

    /// <summary>
    /// Every change which matters to the buyer refuses the purchase and takes no coins. After opening the shop
    /// again, the package can be bought.
    /// </summary>
    /// <param name="change">The change of the server owner.</param>
    [TestCase("price")]
    [TestCase("item")]
    [TestCase("level")]
    [TestCase("quantity")]
    [TestCase("numbers swapped")]
    public async Task ChangeAfterOpeningRefusesPurchaseAsync(string change)
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var configuration = player.GameContext.Configuration.CashShopConfiguration!;
        var jewel = GetPackage(configuration, JewelPackage);
        var product = jewel.Products.Single();
        switch (change)
        {
            case "price":
                product.Price = 60;
                break;
            case "item":
                product.ItemDefinition = GetPackage(configuration, PotionPackage).Products.Single().ItemDefinition;
                break;
            case "level":
                product.ItemLevel = 0;
                break;
            case "quantity":
                product.Quantity = 2;
                break;
            default:
                GetPackage(configuration, PotionPackage).PackageSequence = JewelPackage;
                jewel.PackageSequence = PotionPackage;
                break;
        }

        await this._actions.BuyAsync(player, JewelPackage, 0, CashShopCoinType.WCoinC).ConfigureAwait(false);

        GetView(player).Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.NotForSale), Times.Once);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(100));
        Assert.That(await GetStorageAsync(player).ConfigureAwait(false), Is.Empty);

        await this._actions.OpenAsync(player).ConfigureAwait(false);
        await this._actions.BuyAsync(player, JewelPackage, 0, CashShopCoinType.WCoinC).ConfigureAwait(false);
        GetView(player).Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.Success), Times.Once);
    }

    /// <summary>
    /// A change of another package doesn't disturb a purchase.
    /// </summary>
    [Test]
    public async Task ChangeOfOtherPackageDoesNotRefusePurchaseAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        GetPackage(player.GameContext.Configuration.CashShopConfiguration!, PotionPackage).Products.Single().Price = 1;

        await this._actions.BuyAsync(player, JewelPackage, 0, CashShopCoinType.WCoinC).ConfigureAwait(false);

        GetView(player).Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.Success), Times.Once);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(50));
    }

    /// <summary>
    /// A change while the purchase is already running is found as well.
    /// </summary>
    /// <param name="change">The change of the server owner.</param>
    [TestCase("price")]
    [TestCase("not for sale")]
    [TestCase("deleted")]
    public async Task ChangeDuringPurchaseIsRefusedAsync(string change)
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var configuration = player.GameContext.Configuration.CashShopConfiguration!;
        var package = GetPackage(configuration, JewelPackage);
        void Change()
        {
            switch (change)
            {
                case "price":
                    package.Products.Single().Price = 90;
                    break;
                case "not for sale":
                    package.IsForSale = false;
                    break;
                default:
                    configuration.Packages.Remove(package);
                    break;
            }
        }

        var plugIn = new Mock<ICashShopPackageBuyingPlugIn>();
        plugIn
            .Setup(p => p.PackageBuyingAsync(It.IsAny<Player>(), It.IsAny<CashShopPackage>(), It.IsAny<IReadOnlyCollection<CashShopProduct>>(), It.IsAny<string?>(), It.IsAny<CancelEventArgs>()))
            .Callback(Change)
            .Returns(ValueTask.CompletedTask);
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint(plugIn.Object);

        await this._actions.BuyAsync(player, JewelPackage, 0, CashShopCoinType.WCoinC).ConfigureAwait(false);

        GetView(player).Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.NotForSale), Times.Once);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(100));
    }

    /// <summary>
    /// A gift is refused as well, if the package was changed after the shop was opened.
    /// </summary>
    [Test]
    public async Task ChangeAfterOpeningRefusesGiftAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var recipientId = await CreateRecipientAsync(player).ConfigureAwait(false);
        GetPackage(player.GameContext.Configuration.CashShopConfiguration!, JewelPackage).Products.Single().Price = 60;

        await this._actions.GiftAsync(player, JewelPackage, 0, CashShopCoinType.WCoinC, RecipientName, "Hi").ConfigureAwait(false);

        GetView(player).Verify(v => v.ShowGiftResultAsync(CashShopGiftResult.NotForSale), Times.Once);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(100));
        Assert.That(await player.PersistenceContext.GetCashShopStorageItemsAsync(recipientId).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// The purchase is refused, if the client showed another item than the one which would be delivered.
    /// </summary>
    /// <param name="shownItemCode">The item code of the client.</param>
    /// <param name="expectedResult">The expected result.</param>
    [TestCase(JewelCode, CashShopBuyResult.Success)]
    [TestCase(JewelCode + 1, CashShopBuyResult.NotForSale)]
    [TestCase(null, CashShopBuyResult.Success)]
    public async Task ShownItemMustMatchAsync(int? shownItemCode, CashShopBuyResult expectedResult)
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);

        await this._actions.BuyAsync(player, JewelPackage, 0, CashShopCoinType.WCoinC, shownItemCode).ConfigureAwait(false);

        GetView(player).Verify(v => v.ShowBuyResultAsync(expectedResult), Times.Once);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(expectedResult == CashShopBuyResult.Success ? 50 : 100));
    }

    /// <summary>
    /// A number which belongs to two packages doesn't tell which one the player saw, so nothing is sold.
    /// </summary>
    [Test]
    public async Task DuplicatePackageNumberIsRefusedAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        GetPackage(player.GameContext.Configuration.CashShopConfiguration!, PotionPackage).PackageSequence = JewelPackage;
        await this._actions.OpenAsync(player).ConfigureAwait(false);

        await this._actions.BuyAsync(player, JewelPackage, 0, CashShopCoinType.WCoinC).ConfigureAwait(false);

        GetView(player).Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.NotForSale), Times.Once);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(100));
    }

    /// <summary>
    /// Two purchases at the same moment, with coins for one of them: one succeeds, and the coins never get negative.
    /// </summary>
    [Test]
    public async Task TwoPurchasesAtTheSameMomentAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.WCoinC = 50;

        await Task.WhenAll(
            Task.Run(async () => await this._actions.BuyAsync(player, JewelPackage, 0, CashShopCoinType.WCoinC).ConfigureAwait(false)),
            Task.Run(async () => await new CashShopActions().BuyAsync(player, JewelPackage, 0, CashShopCoinType.WCoinC).ConfigureAwait(false))).ConfigureAwait(false);

        GetView(player).Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.Success), Times.Once);
        GetView(player).Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.NotEnoughCoins), Times.Once);
        Assert.That(player.Account.WCoinC, Is.Zero);
        Assert.That(await GetStorageAsync(player).ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>
    /// The player gets what was bought, even if the product was changed, moved or deleted before it's used.
    /// </summary>
    /// <param name="change">The change of the server owner.</param>
    [TestCase("changed")]
    [TestCase("moved")]
    [TestCase("deleted")]
    public async Task WaitingPurchaseKeepsItsContentAsync(string change)
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        await this._actions.BuyAsync(player, JewelPackage, 0, CashShopCoinType.WCoinC).ConfigureAwait(false);
        var configuration = player.GameContext.Configuration.CashShopConfiguration!;
        var jewel = GetPackage(configuration, JewelPackage);
        var potion = GetPackage(configuration, PotionPackage).Products.Single();
        switch (change)
        {
            case "changed":
                jewel.Products.Single().ItemDefinition = potion.ItemDefinition;
                jewel.Products.Single().ItemLevel = 0;
                break;
            case "moved":
                (potion.PriceSequence, potion.ProductSequence) = (JewelPrice, 1);
                (jewel.Products.Single().PriceSequence, jewel.Products.Single().ProductSequence) = (PotionPrice, 2);
                break;
            default:
                configuration.Packages.Remove(jewel);
                break;
        }

        await this._actions.UseStorageItemAsync(player, 0, JewelPrice).ConfigureAwait(false);

        GetView(player).Verify(v => v.ShowUseResultAsync(CashShopUseResult.Success), Times.Once);
        var item = player.Inventory!.Items.Single();
        Assert.That((item.Definition!.Group, item.Definition.Number, item.Level), Is.EqualTo(((byte)14, (short)13, (byte)3)));
        Assert.That(await GetStorageAsync(player).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// A message which looks like the saved content of another item isn't accepted as content, neither in a new
    /// gift nor in one from before contents were saved. It's shown as the text which it is.
    /// </summary>
    [Test]
    public async Task TypedMessageIsNeverUsedAsContentAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var recipientId = await CreateRecipientAsync(player).ConfigureAwait(false);
        var typed = System.Text.Json.JsonSerializer.Serialize(new CashShopBoughtProduct("cash-shop-bought-product-v1", Guid.NewGuid(), 0, 0, 15, 255, TimeSpan.Zero, 0, null));

        await this._actions.GiftAsync(player, JewelPackage, 0, CashShopCoinType.WCoinC, RecipientName, typed).ConfigureAwait(false);

        var gift = (await player.PersistenceContext.GetCashShopStorageItemsAsync(recipientId).ConfigureAwait(false)).Single();
        Assert.That(CashShopBoughtProduct.Read(gift)!.ItemNumber, Is.EqualTo(13));
        Assert.That(CashShopBoughtProduct.GetGiftMessage(gift), Is.EqualTo(typed));

        var oldGift = new CashShopStorageItem { Id = Guid.NewGuid(), IsGift = true, ProductSequence = 1, PriceSequence = JewelPrice, GiftMessage = typed };
        Assert.That(CashShopBoughtProduct.Read(oldGift), Is.Null);
        Assert.That(CashShopBoughtProduct.GetGiftMessage(oldGift), Is.EqualTo(typed));
        Assert.That(CashShopBoughtProduct.GetProduct(oldGift, player.GameContext.Configuration)!.ItemDefinition!.Number, Is.EqualTo(13));
    }

    /// <summary>
    /// The client gets the message of the sender, not the saved content.
    /// </summary>
    [Test]
    public async Task ClientGetsOnlyTheMessageAsync()
    {
        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer();
        var gift = new CashShopStorageItem { Id = Guid.NewGuid(), ProductSequence = 1, PriceSequence = JewelPrice, IsGift = true, GiftSenderName = "Sender", GiftMessage = "Hello" };
        CashShopBoughtProduct.Attach(gift, CreateProduct(1, JewelPrice, 50, CreateItem(14, 13)));

        await new CashShopViewPlugIn(player).ShowStorageAsync([gift], 1, true).ConfigureAwait(false);

        Assert.That(output.ToArray()[(12 + 44)..(12 + 50)], Is.EqualTo("Hello\0"u8.ToArray()));
    }

    /// <summary>
    /// A saved content which was damaged isn't shown as a message, also after a server start put it into a new content.
    /// </summary>
    [Test]
    public async Task ClientNeverGetsADamagedContentAsync()
    {
        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer();
        var gift = new CashShopStorageItem { Id = Guid.NewGuid(), ProductSequence = 1, PriceSequence = JewelPrice, IsGift = true, GiftSenderName = "Sender", GiftMessage = "Hello" };
        var product = CreateProduct(1, JewelPrice, 50, CreateItem(14, 13));
        CashShopBoughtProduct.Attach(gift, product);
        gift.GiftMessage = gift.GiftMessage![..^10];

        await new CashShopViewPlugIn(player).ShowStorageAsync([gift], 1, true).ConfigureAwait(false);

        Assert.That(output.ToArray().AsSpan().IndexOf("cash-shop-bought"u8), Is.EqualTo(-1));
        Assert.That(output.ToArray()[12 + 44], Is.Zero);

        CashShopBoughtProduct.Attach(gift, product);
        Assert.That(CashShopBoughtProduct.Read(gift), Is.Not.Null);
        Assert.That(CashShopBoughtProduct.GetGiftMessage(gift), Is.Empty);
    }

    /// <summary>
    /// A message which a player typed is shown as typed, also when it starts like a saved content and isn't valid.
    /// </summary>
    /// <param name="typed">The message.</param>
    [TestCase("{\"Kind\":\"cash-shop-bought-product-v1\", hello")]
    [TestCase("{\"Kind\":\"cash-shop-bought-product-v1\",\"StorageItemId\":\"0a000000-0000-4000-8000-000000000000\",\"Item")]
    [TestCase("{\"Kind\":\"a text\"}")]
    [TestCase("{ :-) }")]
    public void MessageLikeAContentIsKept(string typed)
    {
        var old = new CashShopStorageItem { Id = Guid.NewGuid(), IsGift = true, GiftMessage = typed };
        Assert.That(CashShopBoughtProduct.GetGiftMessage(old), Is.EqualTo(typed));

        CashShopBoughtProduct.Attach(old, CreateProduct(1, JewelPrice, 50, CreateItem(14, 13)));
        Assert.That(CashShopBoughtProduct.GetGiftMessage(old), Is.EqualTo(typed));
    }

    /// <summary>
    /// Purchases from before contents were saved get their content once, and then keep it. An item whose product
    /// doesn't exist stays in the storage.
    /// </summary>
    [Test]
    public async Task EarlierPurchasesGetTheirContentAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var known = player.PersistenceContext.CreateNew<CashShopStorageItem>();
        (known.AccountId, known.ProductSequence, known.PriceSequence, known.GiftMessage, known.IsGift) = (player.Account!.GetId(), 1, JewelPrice, "Old text", true);
        var unknown = player.PersistenceContext.CreateNew<CashShopStorageItem>();
        (unknown.AccountId, unknown.ProductSequence, unknown.PriceSequence, unknown.AddedAt) = (player.Account!.GetId(), 9, 999, DateTime.UtcNow);
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
        var game = player.GameContext;

        var first = await CashShopWaitingPurchases.SaveContentsAsync(game.PersistenceContextProvider, game.Configuration, NullLogger.Instance).ConfigureAwait(false);
        game.Configuration.CashShopConfiguration!.Packages.Clear();
        var second = await CashShopWaitingPurchases.SaveContentsAsync(game.PersistenceContextProvider, game.Configuration, NullLogger.Instance).ConfigureAwait(false);

        Assert.That((first, second), Is.EqualTo((1, 0)));
        Assert.That(CashShopBoughtProduct.GetGiftMessage(known), Is.EqualTo("Old text"));
        Assert.That(CashShopBoughtProduct.GetProduct(known, game.Configuration)!.ItemLevel, Is.EqualTo(3));
        Assert.That(unknown.GiftMessage, Is.Null);
        Assert.That(await GetStorageAsync(player).ConfigureAwait(false), Has.Count.EqualTo(2));
    }

    /// <summary>
    /// New numbers are never used twice, also not after the entry with the highest number was deleted.
    /// </summary>
    [Test]
    public void NewNumbersAreNeverReused()
    {
        var now = DateTime.UtcNow;
        var first = CashShopCatalogNumbers.GetNew([10, 20], now);
        var afterDeletion = CashShopCatalogNumbers.GetNew([10, 20], now);
        var aboveHigher = CashShopCatalogNumbers.GetNew([afterDeletion + 1000], now);

        Assert.That(first, Is.GreaterThan(20));
        Assert.That(afterDeletion, Is.GreaterThan(first));
        Assert.That(aboveHigher, Is.GreaterThan(afterDeletion + 1000));
        Assert.That(CashShopCatalogNumbers.GetNew([], now), Is.GreaterThan(aboveHigher));
    }

    /// <summary>
    /// A saved number is locked, unless it was saved twice. Only new duplicates block a save.
    /// </summary>
    [Test]
    public void SavedNumbersAreLockedAndNewDuplicatesAreFound()
    {
        var configuration = CreateConfiguration([]);
        var oldDuplicate = CreatePackage(300, CreateProduct(3, 31, 10, CreateItem(14, 1)));
        configuration.Packages.Add(oldDuplicate);
        configuration.Packages.Add(CreatePackage(300, CreateProduct(4, 41, 10, CreateItem(14, 1))));
        var numbers = new CashShopCatalogNumbers(configuration);
        var jewel = GetPackage(configuration, JewelPackage);

        Assert.That(numbers.CanEdit(jewel), Is.False);
        Assert.That(numbers.CanEdit(jewel, jewel.Products.Single()), Is.False);
        Assert.That(numbers.CanEdit(oldDuplicate), Is.True);
        Assert.That(numbers.FindNewDuplicatePackage(configuration), Is.Null);
        Assert.That(numbers.FindNewDuplicatePrice(configuration), Is.Null);

        var added = CreatePackage(JewelPackage, CreateProduct(5, 51, 10, CreateItem(14, 1)));
        configuration.Packages.Add(added);
        jewel.Products.Add(CreateProduct(6, JewelPrice, 10, CreateItem(14, 1)));

        Assert.That(numbers.CanEdit(added), Is.True);
        Assert.That(numbers.CanEdit(jewel), Is.False);
        Assert.That(numbers.FindNewDuplicatePackage(configuration), Is.EqualTo(JewelPackage));
        Assert.That(numbers.FindNewDuplicatePrice(configuration)?.PriceSequence, Is.EqualTo(JewelPrice));
    }

    private static Mock<ICashShopViewPlugIn> GetView(Player player) => Mock.Get(player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>()!);

    private static CashShopPackage GetPackage(CashShopConfiguration configuration, int sequence) => configuration.Packages.Single(p => p.PackageSequence == sequence);

    private static async ValueTask<IReadOnlyList<CashShopStorageItem>> GetStorageAsync(Player player)
        => (await player.PersistenceContext.GetCashShopStorageItemsAsync(player.Account!.GetId()).ConfigureAwait(false)).ToList();

    private static async ValueTask<Guid> CreateRecipientAsync(Player player)
    {
        player.SelectedCharacter!.Name = "Sender";
        var account = player.PersistenceContext.CreateNew<Account>();
        account.LoginName = "recipient";
        var character = player.PersistenceContext.CreateNew<Character>();
        character.Name = RecipientName;
        account.Characters.Add(character);
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
        return account.GetId();
    }

    private static ItemDefinition CreateItem(byte group, short number) => new()
    {
        Group = group,
        Number = number,
        Name = new($"Item {group}-{number}"),
        Width = 1,
        Height = 1,
        Durability = 1,
    };

    private static CashShopProduct CreateProduct(int productSequence, int priceSequence, int price, ItemDefinition item) => new BasicModel.CashShopProduct
    {
        Id = Guid.NewGuid(),
        ProductSequence = productSequence,
        PriceSequence = priceSequence,
        Price = price,
        ItemDefinition = item,
        ItemLevel = 3,
        Quantity = 1,
    };

    private static CashShopPackage CreatePackage(int sequence, CashShopProduct product)
    {
        var package = new BasicModel.CashShopPackage
        {
            Id = Guid.NewGuid(),
            PackageSequence = sequence,
            CoinType = CashShopCoinType.WCoinC,
            IsForSale = true,
            IsGiftable = true,
        };
        package.Products.Add(product);
        return package;
    }

    private static CashShopConfiguration CreateConfiguration(ICollection<ItemDefinition> items)
    {
        var jewel = CreateItem(14, 13);
        var potion = CreateItem(14, 1);
        items.Add(jewel);
        items.Add(potion);
        var configuration = new BasicModel.CashShopConfiguration();
        configuration.Packages.Add(CreatePackage(JewelPackage, CreateProduct(1, JewelPrice, 50, jewel)));
        configuration.Packages.Add(CreatePackage(PotionPackage, CreateProduct(2, PotionPrice, 10, potion)));
        return configuration;
    }

    private async ValueTask<Player> CreatePlayerAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, true);
        player.GameContext.Configuration.CashShopConfiguration = CreateConfiguration(player.GameContext.Configuration.Items);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        player.Account!.WCoinC = 100;
        await this._actions.OpenAsync(player).ConfigureAwait(false);
        return player;
    }
}
