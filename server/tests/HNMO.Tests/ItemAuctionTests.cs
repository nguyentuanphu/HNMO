// <copyright file="ItemAuctionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Unit tests for <see cref="ItemAuctionPlugIn"/> and <see cref="InMemoryAuctionStore"/>.</summary>
[TestFixture]
[NonParallelizable]
internal class ItemAuctionTests
{
    private static readonly byte BagStart = InventoryConstants.EquippableSlotsCount;

    [Test]
    public async Task PlaceBid_EnforcesMinStep_NoSelfBid_NoDoubleTopBid_AndLastMinuteExtensionAsync()
    {
        var store = new InMemoryAuctionStore();
        var now = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        var created = await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "a1",
                SellerLogin = "seller",
                SellerCharacter = "SellerChar",
                Currency = AuctionCurrency.Zen,
                StartPrice = 1000,
                CreatedAtUtc = now,
                EndsAtUtc = now.AddMinutes(1),
                Status = AuctionStatus.Active,
            },
            maxPerAccount: 5).ConfigureAwait(false);
        Assert.That(created, Is.EqualTo(AuctionCreateStatus.Success));

        var selfBid = await store.PlaceBidAsync("a1", "seller", "SellerChar", 1000, 100, 5, 120, now).ConfigureAwait(false);
        Assert.That(selfBid.Status, Is.EqualTo(AuctionBidStatus.SelfBidForbidden));

        var lowFirst = await store.PlaceBidAsync("a1", "b1", "Bidder1", 999, 100, 5, 120, now).ConfigureAwait(false);
        Assert.That(lowFirst.Status, Is.EqualTo(AuctionBidStatus.BidTooLow));
        Assert.That(lowFirst.RequiredMinimumBid, Is.EqualTo(1000));

        var firstBid = await store.PlaceBidAsync("a1", "b1", "Bidder1", 1000, 100, 5, 120, now).ConfigureAwait(false);
        Assert.That(firstBid.Status, Is.EqualTo(AuctionBidStatus.Success));
        Assert.That(firstBid.Auction!.EndsAtUtc, Is.EqualTo(now.AddSeconds(120)));

        var repeatSame = await store.PlaceBidAsync("a1", "b1", "Bidder1", 1500, 100, 5, 120, now).ConfigureAwait(false);
        Assert.That(repeatSame.Status, Is.EqualTo(AuctionBidStatus.AlreadyHighestBidder));

        var lowSecond = await store.PlaceBidAsync("a1", "b2", "Bidder2", 1050, 100, 5, 120, now).ConfigureAwait(false);
        Assert.That(lowSecond.Status, Is.EqualTo(AuctionBidStatus.BidTooLow));
        Assert.That(lowSecond.RequiredMinimumBid, Is.EqualTo(1100));

        var secondBid = await store.PlaceBidAsync("a1", "b2", "Bidder2", 1200, 100, 5, 120, now).ConfigureAwait(false);
        Assert.That(secondBid.Status, Is.EqualTo(AuctionBidStatus.Success));

        var refunds = await store.PeekPayoutsAsync("b1").ConfigureAwait(false);
        Assert.That(refunds, Has.Count.EqualTo(1));
        Assert.That(refunds[0].Amount, Is.EqualTo(1000));
        Assert.That(refunds[0].Reason, Is.EqualTo("OutbidRefund"));
    }

    [Test]
    public async Task CancelAuction_OnlyAllowedWithZeroBidsAsync()
    {
        var store = new InMemoryAuctionStore();
        var now = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "a2",
                SellerLogin = "seller",
                SellerCharacter = "SellerChar",
                Currency = AuctionCurrency.Zen,
                StartPrice = 500,
                CreatedAtUtc = now,
                EndsAtUtc = now.AddHours(1),
                Status = AuctionStatus.Active,
            },
            5).ConfigureAwait(false);

        var otherCancel = await store.CancelAuctionAsync("a2", "other", now).ConfigureAwait(false);
        Assert.That(otherCancel, Is.EqualTo(AuctionCancelStatus.NotSeller));

        var okCancel = await store.CancelAuctionAsync("a2", "seller", now).ConfigureAwait(false);
        Assert.That(okCancel, Is.EqualTo(AuctionCancelStatus.Success));
        Assert.That(await store.PeekDeliveriesAsync("seller").ConfigureAwait(false), Has.Count.EqualTo(1));

        await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "a3",
                SellerLogin = "seller",
                SellerCharacter = "SellerChar",
                Currency = AuctionCurrency.Zen,
                StartPrice = 500,
                CreatedAtUtc = now,
                EndsAtUtc = now.AddHours(1),
                Status = AuctionStatus.Active,
            },
            5).ConfigureAwait(false);
        await store.PlaceBidAsync("a3", "buyer", "BuyerChar", 500, 100, 5, 120, now).ConfigureAwait(false);

        var cancelWithBid = await store.CancelAuctionAsync("a3", "seller", now).ConfigureAwait(false);
        Assert.That(cancelWithBid, Is.EqualTo(AuctionCancelStatus.HasBids));
    }

    [Test]
    public async Task Claim_DeliversToGremoryCaseWhenBagIsFull_AndRespectsZenLimitAsync()
    {
        var store = new InMemoryAuctionStore();
        var plugIn = new ItemAuctionPlugIn
        {
            StoreOverride = store,
            Configuration = new AuctionConfiguration
            {
                SafeZoneOnly = false,
                ListingZenFee = 0,
                FeePercent = 10,
                GremoryExpiryDays = 7,
            },
        };

        var gameContext = GameContextTestHelper.CreateGameContext();
        var buyer = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        var seller = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        await buyer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await seller.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        var buyerAcc = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "buyer_acc" };
        buyer.Account = buyerAcc;
        var sellerAcc = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "seller_acc" };
        seller.Account = sellerAcc;
        buyer.GameContext.Configuration.MaximumInventoryMoney = 10_000;
        seller.GameContext.Configuration.MaximumInventoryMoney = 10_000;
        var jewel = buyer.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 13);
        if (jewel is null)
        {
            jewel = buyer.PersistenceContext.CreateNew<ItemDefinition>();
            jewel.Group = 14;
            jewel.Number = 13;
            jewel.Name = "Jewel of Bless";
            jewel.Width = 1;
            jewel.Height = 1;
            buyer.GameContext.Configuration.Items.Add(jewel);
        }

        // Fill buyer's bag completely so ClaimAsync falls back to Gremory Case.
        for (byte slot = BagStart; slot < InventoryConstants.FirstStoreItemSlotIndex; slot++)
        {
            if (buyer.Inventory!.GetItem(slot) is null)
            {
                var filler = buyer.PersistenceContext.CreateNew<Item>();
                filler.Definition = jewel;
                filler.ItemSlot = slot;
                await buyer.Inventory.AddItemAsync(slot, filler).ConfigureAwait(false);
            }
        }

        seller.TryAddMoney(9_500);
        var buyerLogin = buyer.Account!.LoginName;
        var sellerLogin = seller.Account!.LoginName;

        var now = DateTime.UtcNow;
        await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "fullbag1",
                SellerLogin = sellerLogin,
                SellerCharacter = seller.SelectedCharacter!.Name,
                Item = new AuctionItemDto
                {
                    Group = 14,
                    Number = 13,
                    Level = 0,
                    Durability = 1,
                    NameEn = "Jewel of Bless",
                    NameVi = "Ngọc Ước Nguyện",
                },
                Currency = AuctionCurrency.Zen,
                StartPrice = 1000,
                CreatedAtUtc = now.AddHours(-2),
                EndsAtUtc = now.AddSeconds(30),
                Status = AuctionStatus.Active,
            },
            5).ConfigureAwait(false);
        await store.PlaceBidAsync("fullbag1", buyerLogin, buyer.SelectedCharacter!.Name, 1000, 100, 5, 0, now.AddHours(-1)).ConfigureAwait(false);
        await store.SettleDueAuctionsAsync(now.AddMinutes(5), 10).ConfigureAwait(false);

        await plugIn.ClaimAsync(buyer).ConfigureAwait(false);

        Assert.That(await store.PeekDeliveriesAsync(buyerLogin).ConfigureAwait(false), Is.Empty);
        var gremoryItems = await GremoryCaseStore.ListAsync(
            buyer.GameContext.PersistenceContextProvider,
            buyer.GameContext.Configuration,
            HNMO.Persistence.ObjectExtensions.GetId(buyer.Account!),
            HNMO.Persistence.ObjectExtensions.GetId(buyer.SelectedCharacter!),
            NullLogger.Instance).ConfigureAwait(false);
        Assert.That(gremoryItems.Count, Is.GreaterThanOrEqualTo(1));

        await plugIn.ClaimAsync(seller).ConfigureAwait(false);

        // 9,500 + 900 > 10,000 Zen limit -> payout must stay pending.
        Assert.That(await store.PeekPayoutsAsync(sellerLogin).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(seller.Money, Is.EqualTo(9_500));

        // #935 deletion guard must block deletion while payout is pending.
        Assert.That(await store.HasOpenExposureForAccountAsync(sellerLogin).ConfigureAwait(false), Is.True);
        Assert.That(await store.HasOpenExposureForAccountAsync(buyerLogin).ConfigureAwait(false), Is.False);
    }
}
