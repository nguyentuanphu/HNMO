// <copyright file="MarketBoundHeldItemTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.Interfaces;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// K3: the market holds the real item from the listing on. An item bound meanwhile (the account editor can bind existing
/// items) is never sold: a buy is refused before any payment and the item goes back to the seller, and a delivery
/// holding one goes back to the seller too, without stopping the buyer's other deliveries.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class MarketBoundHeldItemTests
{
    private const byte BagSlot = 20;
    private string _file = null!;

    /// <summary>Uses a store file of its own and a clean tag store.</summary>
    [SetUp]
    public void SetUp()
    {
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-market-bound-{Guid.NewGuid():N}.json");
        GiftItemRegistry.ResetForTests();
    }

    /// <summary>Deletes the store file.</summary>
    [TearDown]
    public void TearDown()
    {
        GiftItemRegistry.ResetForTests();
        if (File.Exists(this._file))
        {
            File.Delete(this._file);
        }
    }

    /// <summary>
    /// The listed item is bound before the buy: the buyer keeps the Zen, the seller gets no payout, the listing is
    /// gone and the seller gets the item back. A free item is sold.
    /// </summary>
    /// <param name="bound">Whether the item is bound after it was listed.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AnItemBoundAfterListingIsNotSoldAsync(bool bound)
    {
        var (market, seller, buyer) = await this.CreateAsync().ConfigureAwait(false);
        var item = NewItem();
        Assert.That(await seller.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false), Is.True);
        await market.ListItemAsync(seller, BagSlot, MarketCurrency.Zen, 1_000).ConfigureAwait(false);
        var listingId = market.GetEngine().Store.Read(d => d.Listings.Single().Id);
        if (bound)
        {
            Bind(item);
        }

        buyer.Money = 10_000;
        await market.BuyAsync(buyer, listingId).ConfigureAwait(false);

        Assert.That(buyer.Money, Is.EqualTo(bound ? 10_000 : 9_000), "the buyer pays only for a free item");
        Assert.That(market.GetEngine().PeekZenPayouts("k3-seller"), bound ? Is.Empty : Is.Not.Empty, "the seller is paid only for a free item");
        Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, item)), Is.EqualTo(!bound));
        Assert.That(market.GetEngine().Store.Read(d => d.Listings.Count), Is.Zero);
        if (bound)
        {
            await market.ClaimAsync(seller).ConfigureAwait(false);
            Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.True, "back to the seller");
        }
    }

    /// <summary>
    /// A buyer's delivery holds an item bound while held: it goes back to the seller, and the buyer's next delivery
    /// (a free item) is still given in the same claim.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ABoundDeliveryGoesBackAndDoesNotBlockTheOthersAsync()
    {
        var (market, seller, buyer) = await this.CreateAsync().ConfigureAwait(false);
        var boundItem = NewItem();
        var freeItem = NewItem();
        Assert.That(await seller.Inventory!.AddItemAsync(BagSlot, boundItem).ConfigureAwait(false), Is.True);
        Assert.That(await seller.Inventory.AddItemAsync(BagSlot + 1, freeItem).ConfigureAwait(false), Is.True);
        var boundHeld = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, boundItem).ConfigureAwait(false);
        var freeHeld = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, freeItem).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Bind(boundItem);
        var sellerId = HNMO.Persistence.ObjectExtensions.GetId(seller.Account!);
        market.GetEngine().Store.Mutate(d =>
        {
            d.PendingDeliveries.Add(new MarketPendingDelivery { Id = "d-bound", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { StorageId = boundHeld!.Id, HeldByAccountId = sellerId, HeldByLogin = "k3-seller" }, Reason = "Purchase", CreatedAtUtc = DateTime.UtcNow });
            d.PendingDeliveries.Add(new MarketPendingDelivery { Id = "d-free", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { StorageId = freeHeld!.Id, HeldByAccountId = sellerId, HeldByLogin = "k3-seller" }, Reason = "Purchase", CreatedAtUtc = DateTime.UtcNow });
            return (true, true);
        });

        Assert.That(GiftItemRegistry.IsBound(boundItem.Serial), Is.True, "precondition: bound");
        Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, boundItem)), Is.False, "precondition: left the bag");
        await market.ClaimAsync(buyer).ConfigureAwait(false);

        Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, freeItem)), Is.True, "the other delivery is given");
        Assert.That(buyer.Inventory.Items.Any(i => ReferenceEquals(i, boundItem)), Is.False);
        Assert.That(market.GetEngine().PeekDeliveries("k3-buyer"), Is.Empty, "nothing is left blocking the buyer");

        await market.ClaimAsync(seller).ConfigureAwait(false);
        Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, boundItem)), Is.True, "the bound item went back");
    }

    private static void Bind(Item item)
        => GiftItemRegistry.Register(new GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));

    private static BasicModel.Item NewItem() => new()
    {
        Definition = new BasicModel.ItemDefinition { Name = "Test Sword", Width = 1, Height = 1, Durability = 10, IsTradable = true, IsPersonalStoreSellable = true, IsStorable = true },
        Durability = 1,
        Serial = Guid.NewGuid(),
    };

    private async Task<(MarketPlugIn Market, Player Seller, Player Buyer)> CreateAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.MaximumInventoryMoney = int.MaxValue;
        var seller = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        seller.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "k3-seller", RegistrationDate = DateTime.UtcNow.AddYears(-1) };
        buyer.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "k3-buyer", RegistrationDate = DateTime.UtcNow.AddYears(-1) };
        seller.SelectedCharacter!.Name = "K3Seller";
        buyer.SelectedCharacter!.Name = "K3Buyer";
        var market = new MarketPlugIn
        {
            Configuration = new MarketConfiguration { FileName = this._file, AccessFee = 0, BuyerAccessFee = 0, ListingZenFee = 0, SafeZoneOnly = false },
        };
        return (market, seller, buyer);
    }
}
