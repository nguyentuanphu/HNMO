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
                Item = new AuctionItemDto { StorageId = Guid.NewGuid() },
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
                Item = new AuctionItemDto { StorageId = Guid.NewGuid() },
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
                Item = new AuctionItemDto { StorageId = Guid.NewGuid() },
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
    public async Task Claim_KeepsTheItemWaitingWhenBagIsFull_AndRespectsZenLimitAsync()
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

        // Fill buyer's bag completely so ClaimAsync has no room for the item.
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

        // Hold a real item in ItemStorage for the buyer to claim when bag is full.
        var heldStorage = buyer.PersistenceContext.CreateNew<ItemStorage>();
        var wonJewel = buyer.PersistenceContext.CreateNew<Item>();
        wonJewel.Definition = jewel;
        wonJewel.Durability = 1;
        heldStorage.Items.Add(wonJewel);
        await buyer.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
        var heldId = HNMO.Persistence.ObjectExtensions.GetId(heldStorage);

        seller.TryAddMoney(9_500);
        var buyerLogin = buyer.Account!.LoginName;
        var sellerLogin = seller.Account!.LoginName;

        var now = DateTime.UtcNow;
        var createStatus = await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "fullbag1",
                SellerLogin = sellerLogin,
                SellerCharacter = seller.SelectedCharacter!.Name,
                Item = new AuctionItemDto
                {
                    StorageId = heldId,
                    HeldByAccountId = HNMO.Persistence.ObjectExtensions.GetId(sellerAcc),
                    HeldByLogin = sellerLogin,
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
        Assert.That(createStatus, Is.EqualTo(AuctionCreateStatus.Success));
        await store.PlaceBidAsync("fullbag1", buyerLogin, buyer.SelectedCharacter!.Name, 1000, 100, 5, 0, now.AddHours(-1)).ConfigureAwait(false);
        await store.SettleDueAuctionsAsync(now.AddMinutes(5), 10).ConfigureAwait(false);

        await plugIn.ClaimAsync(buyer).ConfigureAwait(false);

        Assert.That(await store.PeekDeliveriesAsync(buyerLogin).ConfigureAwait(false), Has.Count.EqualTo(1), "it waits in the auction's own list");
        Assert.That((await buyer.PersistenceContext.GetByIdAsync<ItemStorage>(heldId).ConfigureAwait(false))?.Items, Has.Count.EqualTo(1));
        var gremoryItems = await GremoryCaseStore.ListAsync(
            buyer.GameContext.PersistenceContextProvider,
            buyer.GameContext.Configuration,
            HNMO.Persistence.ObjectExtensions.GetId(buyer.Account!),
            HNMO.Persistence.ObjectExtensions.GetId(buyer.SelectedCharacter!),
            NullLogger.Instance).ConfigureAwait(false);
        Assert.That(gremoryItems, Is.Empty);

        // With room in the bag, the next claim gives it.
        await buyer.Inventory!.RemoveItemAsync(buyer.Inventory.GetItem(BagStart)!).ConfigureAwait(false);
        await plugIn.ClaimAsync(buyer).ConfigureAwait(false);
        Assert.That(await store.PeekDeliveriesAsync(buyerLogin).ConfigureAwait(false), Is.Empty);
        Assert.That(buyer.Inventory.GetItem(BagStart), Is.SameAs(wonJewel));

        await plugIn.ClaimAsync(seller).ConfigureAwait(false);

        // 9,500 + 900 > 10,000 Zen limit -> payout must stay pending.
        Assert.That(await store.PeekPayoutsAsync(sellerLogin).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(seller.Money, Is.EqualTo(9_500));

        // #935 deletion guard must block deletion while payout is pending.
        Assert.That(await store.HasOpenExposureForAccountAsync(sellerLogin).ConfigureAwait(false), Is.True);
        Assert.That(await store.HasOpenExposureForAccountAsync(buyerLogin).ConfigureAwait(false), Is.False);
    }

    /// <summary>Verifies commit failures at create, bid, claim (Zen, item, full bag), lost outcome, and Classic Zen-only rule.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CommitFailures_RollBackCleanly_AndClassicAllowsZenOnlyAsync()
    {
        var store = new InMemoryAuctionStore();
        var plugIn = new ItemAuctionPlugIn
        {
            StoreOverride = store,
            Configuration = new AuctionConfiguration
            {
                SafeZoneOnly = false,
                ListingZenFee = 500,
                FeePercent = 10,
            },
            CommitForTests = (_, _) => ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Refused),
        };

        var gameContext = GameContextTestHelper.CreateGameContext();
        var seller = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        await seller.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await buyer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        seller.IsAlive = true;
        buyer.IsAlive = true;
        seller.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "fail_seller" };
        buyer.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "fail_buyer" };
        seller.SelectedCharacter!.Name = "FailSeller";
        buyer.SelectedCharacter!.Name = "FailBuyer";
        seller.TryAddMoney(5_000);
        buyer.TryAddMoney(5_000);

        var jewel = gameContext.Configuration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 13);
        if (jewel is null)
        {
            jewel = seller.PersistenceContext.CreateNew<ItemDefinition>();
            jewel.Group = 14;
            jewel.Number = 13;
            jewel.Name = "Jewel of Bless";
            jewel.Width = 1;
            jewel.Height = 1;
            gameContext.Configuration.Items.Add(jewel);
        }

        var item = seller.PersistenceContext.CreateNew<Item>();
        item.Definition = jewel;
        item.ItemSlot = BagStart;
        await seller.Inventory!.AddItemAsync(BagStart, item).ConfigureAwait(false);

        // No-CashShop / Classic realm must refuse WCoinC.
        Assert.That(await plugIn.CreateAuctionAsync(seller, BagStart, AuctionCurrency.WCoinC, 1000).ConfigureAwait(false), Is.False);

        // Save fails at create -> seller keeps item and 5,000 Zen, no auction created.
        Assert.That(await plugIn.CreateAuctionAsync(seller, BagStart, AuctionCurrency.Zen, 1000).ConfigureAwait(false), Is.False);
        Assert.That(seller.Money, Is.EqualTo(5_000));
        Assert.That(seller.Inventory.GetItem(BagStart), Is.Not.Null);
        Assert.That(await store.ListActiveAuctionsAsync().ConfigureAwait(false), Is.Empty);

        // Reject StorageId == Guid.Empty in store.
        Assert.That(
            await store.CreateAuctionAsync(
                new AuctionRecord
                {
                    Id = "no_storage",
                    SellerLogin = "fail_seller",
                    SellerCharacter = "Seller",
                    Item = new AuctionItemDto { StorageId = Guid.Empty },
                    StartPrice = 100,
                    CreatedAtUtc = DateTime.UtcNow,
                    EndsAtUtc = DateTime.UtcNow.AddHours(1),
                },
                5).ConfigureAwait(false),
            Is.EqualTo(AuctionCreateStatus.InvalidItem));

        // Now allow commit for create, then fail commit on bid.
        plugIn.CommitForTests = null;
        Assert.That(await plugIn.CreateAuctionAsync(seller, BagStart, AuctionCurrency.Zen, 1000).ConfigureAwait(false), Is.True);
        var active = (await store.ListActiveAuctionsAsync().ConfigureAwait(false)).Single();

        plugIn.CommitForTests = (_, _) => ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Refused);
        Assert.That(await plugIn.PlaceBidAsync(buyer, active.Id, 1000).ConfigureAwait(false), Is.False);
        Assert.That(buyer.Money, Is.EqualTo(5_000));
        Assert.That((await store.GetAuctionAsync(active.Id).ConfigureAwait(false))!.BidCount, Is.Zero);

        // Allow bid, settle offline, then fail Zen claim -> Zen reverted in memory, payout stays pending.
        plugIn.CommitForTests = null;
        Assert.That(await plugIn.PlaceBidAsync(buyer, active.Id, 1000).ConfigureAwait(false), Is.True);
        await store.SettleDueAuctionsAsync(DateTime.UtcNow.AddDays(10), 10).ConfigureAwait(false);

        plugIn.CommitForTests = (_, _) => ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Refused);
        await plugIn.ClaimAsync(seller).ConfigureAwait(false);
        Assert.That(seller.Money, Is.EqualTo(4_500));
        Assert.That(await store.PeekPayoutsAsync("fail_seller").ConfigureAwait(false), Has.Count.EqualTo(1));

        // Bid <= 0 must be refused before any store or money access.
        Assert.That(await plugIn.PlaceBidAsync(buyer, "nonexistent", 0).ConfigureAwait(false), Is.False);
        Assert.That(await plugIn.PlaceBidAsync(buyer, "nonexistent", -50).ConfigureAwait(false), Is.False);
        Assert.That(buyer.Money, Is.EqualTo(4_000));

        // Fail item claim -> delivery stays pending, item not in buyer bag, storage NOT deleted on SaveProgressAsync.
        await plugIn.ClaimAsync(buyer).ConfigureAwait(false);
        var pendingDel = await store.PeekDeliveriesAsync("fail_buyer").ConfigureAwait(false);
        Assert.That(pendingDel, Has.Count.EqualTo(1));
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var storageAfterRefusal = await buyer.PersistenceContext.GetByIdAsync<ItemStorage>(pendingDel[0].Item.StorageId).ConfigureAwait(false);
        Assert.That(storageAfterRefusal?.Items, Has.Count.EqualTo(1));

        // No room (fill buyer's bag) -> the item stays held, and nothing goes to the Gremory Case.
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

        await plugIn.ClaimAsync(buyer).ConfigureAwait(false);
        Assert.That(await store.PeekDeliveriesAsync("fail_buyer").ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var gremoryAfterRefusal = await GremoryCaseStore.ListAsync(
            buyer.GameContext.PersistenceContextProvider,
            buyer.GameContext.Configuration,
            HNMO.Persistence.ObjectExtensions.GetId(buyer.Account!),
            HNMO.Persistence.ObjectExtensions.GetId(buyer.SelectedCharacter!),
            NullLogger.Instance).ConfigureAwait(false);
        Assert.That(gremoryAfterRefusal, Is.Empty);
        var storageAfterGremoryRefusal = await buyer.PersistenceContext.GetByIdAsync<ItemStorage>(pendingDel[0].Item.StorageId).ConfigureAwait(false);
        Assert.That(storageAfterGremoryRefusal?.Items, Has.Count.EqualTo(1));

        // Lost outcome on claim -> AssetOperationCommitter disconnects without save (SavesDisabled).
        plugIn.CommitForTests = (p, req) =>
        {
            AssetOperationCommitter.MarkOutcomeLost(p, req);
            return ValueTask.FromResult<AssetCommitStatus?>(null);
        };
        await plugIn.ClaimAsync(seller).ConfigureAwait(false);
        Assert.That(seller.SavesDisabled, Is.True);
        Assert.That(await store.PeekPayoutsAsync("fail_seller").ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task CreateAuction_RefusesWhenItemRemovedFromSlotBeforeSaveAsync()
    {
        var innerStore = new InMemoryAuctionStore();
        var gameContext = GameContextTestHelper.CreateGameContext();
        var seller = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        await seller.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        seller.IsAlive = true;
        seller.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "hook_seller" };
        seller.SelectedCharacter!.Name = "HookSeller";
        seller.TryAddMoney(5_000);
        var startMoney = seller.Money;

        var jewel = gameContext.Configuration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 13);
        if (jewel is null)
        {
            jewel = seller.PersistenceContext.CreateNew<ItemDefinition>();
            jewel.Group = 14;
            jewel.Number = 13;
            jewel.Name = "Jewel of Bless";
            jewel.Width = 1;
            jewel.Height = 1;
            gameContext.Configuration.Items.Add(jewel);
        }

        var item = seller.PersistenceContext.CreateNew<Item>();
        item.Definition = jewel;
        item.ItemSlot = BagStart;
        await seller.Inventory!.AddItemAsync(BagStart, item).ConfigureAwait(false);

        var hookStore = new SerialHookAuctionStore(
            innerStore,
            async () => await seller.Inventory.RemoveItemAsync(item).ConfigureAwait(false));
        var plugIn = new ItemAuctionPlugIn
        {
            StoreOverride = hookStore,
            Configuration = new AuctionConfiguration { SafeZoneOnly = false, ListingZenFee = 500 },
        };

        var created = await plugIn.CreateAuctionAsync(seller, BagStart, AuctionCurrency.Zen, 1000, 1).ConfigureAwait(false);
        Assert.That(created, Is.False);
        Assert.That(seller.Money, Is.EqualTo(startMoney));
        Assert.That(await innerStore.ListActiveAuctionsAsync().ConfigureAwait(false), Is.Empty);
    }

    [Test]
    public async Task ClaimAsync_StopsAtFailedDeliveryAndDoesNotAttemptSecondDeliveryAsync()
    {
        var store = new InMemoryAuctionStore();
        var plugIn = new ItemAuctionPlugIn
        {
            StoreOverride = store,
            Configuration = new AuctionConfiguration { SafeZoneOnly = false, ListingZenFee = 0, FeePercent = 10 },
        };

        var gameContext = GameContextTestHelper.CreateGameContext();
        var seller = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        await seller.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await buyer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        seller.IsAlive = true;
        buyer.IsAlive = true;
        seller.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "stop_seller" };
        buyer.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "stop_buyer" };
        seller.SelectedCharacter!.Name = "StopSeller";
        buyer.SelectedCharacter!.Name = "StopBuyer";
        seller.TryAddMoney(5_000);
        buyer.TryAddMoney(10_000);

        var jewel = gameContext.Configuration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 13);
        if (jewel is null)
        {
            jewel = seller.PersistenceContext.CreateNew<ItemDefinition>();
            jewel.Group = 14;
            jewel.Number = 13;
            jewel.Name = "Jewel of Bless";
            jewel.Width = 1;
            jewel.Height = 1;
            gameContext.Configuration.Items.Add(jewel);
        }

        for (var i = 0; i < 2; i++)
        {
            var item = seller.PersistenceContext.CreateNew<Item>();
            item.Definition = jewel;
            item.ItemSlot = (byte)(BagStart + i);
            await seller.Inventory!.AddItemAsync(item.ItemSlot, item).ConfigureAwait(false);
            Assert.That(await plugIn.CreateAuctionAsync(seller, item.ItemSlot, AuctionCurrency.Zen, 1000, 1).ConfigureAwait(false), Is.True);
        }

        var active = await store.ListActiveAuctionsAsync().ConfigureAwait(false);
        Assert.That(active, Has.Count.EqualTo(2));
        foreach (var auction in active)
        {
            Assert.That(await plugIn.PlaceBidAsync(buyer, auction.Id, 1000).ConfigureAwait(false), Is.True);
        }

        await store.SettleDueAuctionsAsync(DateTime.UtcNow.AddDays(10), 10).ConfigureAwait(false);
        Assert.That(await store.PeekDeliveriesAsync("stop_buyer").ConfigureAwait(false), Has.Count.EqualTo(2));

        var commitCalls = 0;
        plugIn.CommitForTests = (_, _) =>
        {
            commitCalls++;
            return commitCalls == 1
                ? ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Refused)
                : ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Committed);
        };

        await plugIn.ClaimAsync(buyer).ConfigureAwait(false);
        Assert.That(commitCalls, Is.EqualTo(1));
        Assert.That(await store.PeekDeliveriesAsync("stop_buyer").ConfigureAwait(false), Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ClaimAsync_WhenHeldItemIsMissing_LeavesDeliveryOpen_AndDoesNotReportClaimedAsync()
    {
        var store = new InMemoryAuctionStore();
        var plugIn = new ItemAuctionPlugIn
        {
            StoreOverride = store,
            Configuration = new AuctionConfiguration { SafeZoneOnly = false, ListingZenFee = 0, FeePercent = 10 },
        };

        var gameContext = GameContextTestHelper.CreateGameContext();
        var seller = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        await seller.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await buyer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        seller.IsAlive = true;
        buyer.IsAlive = true;
        seller.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "gone_seller" };
        buyer.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "gone_buyer" };
        seller.SelectedCharacter!.Name = "GoneSeller";
        buyer.SelectedCharacter!.Name = "GoneBuyer";
        buyer.TryAddMoney(10_000);

        var jewel = gameContext.Configuration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 13);
        if (jewel is null)
        {
            jewel = seller.PersistenceContext.CreateNew<ItemDefinition>();
            jewel.Group = 14;
            jewel.Number = 13;
            jewel.Name = "Jewel of Bless";
            jewel.Width = 1;
            jewel.Height = 1;
            gameContext.Configuration.Items.Add(jewel);
        }

        var item = seller.PersistenceContext.CreateNew<Item>();
        item.Definition = jewel;
        item.ItemSlot = BagStart;
        await seller.Inventory!.AddItemAsync(BagStart, item).ConfigureAwait(false);
        Assert.That(await plugIn.CreateAuctionAsync(seller, BagStart, AuctionCurrency.Zen, 1000, 1).ConfigureAwait(false), Is.True);

        var active = (await store.ListActiveAuctionsAsync().ConfigureAwait(false)).Single();
        Assert.That(await plugIn.PlaceBidAsync(buyer, active.Id, 1000).ConfigureAwait(false), Is.True);
        await store.SettleDueAuctionsAsync(DateTime.UtcNow.AddDays(10), 10).ConfigureAwait(false);

        var deliveries = await store.PeekDeliveriesAsync("gone_buyer").ConfigureAwait(false);
        Assert.That(deliveries, Has.Count.EqualTo(1));
        var storage = await buyer.PersistenceContext.GetByIdAsync<ItemStorage>(deliveries[0].Item.StorageId).ConfigureAwait(false);
        Assert.That(storage, Is.Not.Null);
        await buyer.PersistenceContext.DeleteAsync(storage!).ConfigureAwait(false);
        await buyer.SaveProgressAsync().ConfigureAwait(false);

        await plugIn.ClaimAsync(buyer).ConfigureAwait(false);

        var remaining = await store.PeekDeliveriesAsync("gone_buyer").ConfigureAwait(false);
        Assert.That(remaining, Has.Count.EqualTo(1));
        Assert.That(remaining[0].GiveAttemptedAtUtc, Is.Not.Null);

        var messages = Moq.Mock.Get(buyer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Invocations
            .Where(i => i.Method.Name == nameof(IShowMessagePlugIn.ShowMessageAsync))
            .Select(i => (string)i.Arguments[0])
            .ToList();
        Assert.That(messages.Any(m => m.Contains("Claimed", StringComparison.OrdinalIgnoreCase)), Is.False);
        Assert.That(messages.Any(m => m.Contains(deliveries[0].Id, StringComparison.Ordinal)), Is.True);
    }

    private sealed class SerialHookAuctionStore(IAuctionStore inner, Func<Task> onHasActiveSerial) : IAuctionStore
    {
        public Task EnsureSchemaAsync(System.Threading.CancellationToken cancellationToken = default)
            => inner.EnsureSchemaAsync(cancellationToken);

        public Task<AuctionCreateStatus> CreateAuctionInTxAsync(System.Data.Common.DbConnection? connection, System.Data.Common.DbTransaction? transaction, AuctionRecord auction, int maxPerAccount, System.Threading.CancellationToken cancellationToken = default)
            => inner.CreateAuctionInTxAsync(connection, transaction, auction, maxPerAccount, cancellationToken);

        public async Task<bool> HasActiveAuctionWithSerialAsync(Guid serial, System.Threading.CancellationToken cancellationToken = default)
        {
            var exists = await inner.HasActiveAuctionWithSerialAsync(serial, cancellationToken).ConfigureAwait(false);
            await onHasActiveSerial().ConfigureAwait(false);
            return exists;
        }

        public Task<AuctionCreateStatus> CreateAuctionAsync(AuctionRecord auction, int maxPerAccount, System.Threading.CancellationToken cancellationToken = default)
            => inner.CreateAuctionAsync(auction, maxPerAccount, cancellationToken);

        public Task<AuctionRecord?> GetAuctionAsync(string auctionId, System.Threading.CancellationToken cancellationToken = default)
            => inner.GetAuctionAsync(auctionId, cancellationToken);

        public Task<IReadOnlyList<AuctionRecord>> ListActiveAuctionsAsync(int limit = 50, System.Threading.CancellationToken cancellationToken = default)
            => inner.ListActiveAuctionsAsync(limit, cancellationToken);

        public Task<IReadOnlyList<AuctionRecord>> ListRecentAuctionsAsync(int limit = 100, System.Threading.CancellationToken cancellationToken = default)
            => inner.ListRecentAuctionsAsync(limit, cancellationToken);

        public Task<AuctionBidResult> PlaceBidAsync(string auctionId, string bidderLogin, string bidderCharacter, int amount, int minStepAbsolute, int minStepPercent, int extensionSeconds, DateTime utcNow, System.Threading.CancellationToken cancellationToken = default)
            => inner.PlaceBidAsync(auctionId, bidderLogin, bidderCharacter, amount, minStepAbsolute, minStepPercent, extensionSeconds, utcNow, cancellationToken);

        public Task<AuctionBidResult> PlaceBidInTxAsync(System.Data.Common.DbConnection? connection, System.Data.Common.DbTransaction? transaction, string auctionId, string bidderLogin, string bidderCharacter, int amount, int minStepAbsolute, int minStepPercent, int extensionSeconds, DateTime utcNow, System.Threading.CancellationToken cancellationToken = default)
            => inner.PlaceBidInTxAsync(connection, transaction, auctionId, bidderLogin, bidderCharacter, amount, minStepAbsolute, minStepPercent, extensionSeconds, utcNow, cancellationToken);

        public Task<AuctionCancelStatus> CancelAuctionAsync(string auctionId, string sellerLogin, DateTime utcNow, System.Threading.CancellationToken cancellationToken = default)
            => inner.CancelAuctionAsync(auctionId, sellerLogin, utcNow, cancellationToken);

        public Task<int> SettleDueAuctionsAsync(DateTime utcNow, double feePercent, System.Threading.CancellationToken cancellationToken = default)
            => inner.SettleDueAuctionsAsync(utcNow, feePercent, cancellationToken);

        public Task<IReadOnlyList<AuctionDeliveryRecord>> PeekDeliveriesAsync(string recipientLogin, System.Threading.CancellationToken cancellationToken = default)
            => inner.PeekDeliveriesAsync(recipientLogin, cancellationToken);

        public Task<IReadOnlyList<AuctionDeliveryRecord>> ListPendingDeliveriesAsync(int limit = 100, System.Threading.CancellationToken cancellationToken = default)
            => inner.ListPendingDeliveriesAsync(limit, cancellationToken);

        public Task MarkDeliveryAttemptAsync(string deliveryId, DateTime utcNow, System.Threading.CancellationToken cancellationToken = default)
            => inner.MarkDeliveryAttemptAsync(deliveryId, utcNow, cancellationToken);

        public Task CompleteDeliveryAsync(string deliveryId, System.Threading.CancellationToken cancellationToken = default)
            => inner.CompleteDeliveryAsync(deliveryId, cancellationToken);

        public Task<bool> CompleteDeliveryInTxAsync(System.Data.Common.DbConnection? connection, System.Data.Common.DbTransaction? transaction, string deliveryId, string recipientLogin, System.Threading.CancellationToken cancellationToken = default)
            => inner.CompleteDeliveryInTxAsync(connection, transaction, deliveryId, recipientLogin, cancellationToken);

        public Task<IReadOnlyList<AuctionPayoutRecord>> PeekPayoutsAsync(string recipientLogin, System.Threading.CancellationToken cancellationToken = default)
            => inner.PeekPayoutsAsync(recipientLogin, cancellationToken);

        public Task<bool> CompletePayoutInTxAsync(System.Data.Common.DbConnection? connection, System.Data.Common.DbTransaction? transaction, string payoutId, string recipientLogin, System.Threading.CancellationToken cancellationToken = default)
            => inner.CompletePayoutInTxAsync(connection, transaction, payoutId, recipientLogin, cancellationToken);

        public Task<bool> HasOpenExposureForAccountAsync(string loginName, System.Threading.CancellationToken cancellationToken = default)
            => inner.HasOpenExposureForAccountAsync(loginName, cancellationToken);
    }
}
