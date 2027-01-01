// <copyright file="AuctionEscrowHardCasesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Hard-case conservation and concurrency tests for Item Auction and Escrow contracts.</summary>
[TestFixture]
internal sealed class AuctionEscrowHardCasesTests
{
    private const long ListingFee = 10_000L;

    /// <summary>Two simultaneous equal bids result in exactly one active high bid, one full refund, and exact Zen and item conservation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentBidsSameAmountExactlyOneWinsAndFundsAreConservedAsync()
    {
        var store = new JsonStateStore();
        var world = new PlayerWorld();
        var def = MakeWeaponDef();
        world.Configuration.Items.Add(def);
        var cfg = CreateAuctionConfig();
        var service = new ItemAuctionService(store, cfg);

        var seller = await EnterPlayerAsync(world, "seller", "Seller", money: 50_000).ConfigureAwait(false);
        var bidder1 = await EnterPlayerAsync(world, "bidder1", "BidderOne", money: 50_000).ConfigureAwait(false);
        var bidder2 = await EnterPlayerAsync(world, "bidder2", "BidderTwo", money: 50_000).ConfigureAwait(false);
        try
        {
            var sword = MakeItem(def, level: 9);
            var originId = sword.EnsureSerial();
            Assert.That(await seller.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);

            var auctionId = (await service.CreateAuctionAsync(seller, 12, "Zen", 1_000, durationHours: 1).ConfigureAwait(false)).AuctionId!;
            AssertConservation(store, cfg, originId, expectedTotalZen: 150_000 - ListingFee, seller, bidder1, bidder2);

            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var bid1Task = Task.Run(async () =>
            {
                await start.Task.ConfigureAwait(false);
                return await service.PlaceBidAsync(bidder1, auctionId, 1_000).ConfigureAwait(false);
            });
            var bid2Task = Task.Run(async () =>
            {
                await start.Task.ConfigureAwait(false);
                return await service.PlaceBidAsync(bidder2, auctionId, 1_000).ConfigureAwait(false);
            });
            start.SetResult();
            var results = await Task.WhenAll(bid1Task, bid2Task).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(results.Count(r => r.Success), Is.EqualTo(1));
                Assert.That(results.Count(r => r.Error is "outbidRefunded" or "bidTooLow"), Is.EqualTo(1));
                var auction = store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.Auctions.Single();
                Assert.That(auction.BidCount, Is.EqualTo(1));
                Assert.That(auction.CurrentBid, Is.EqualTo(1_000));
            });

            AssertConservation(store, cfg, originId, expectedTotalZen: 150_000 - ListingFee, seller, bidder1, bidder2);

            world.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
            Assert.That(service.SettleEndedAuctions(world.Clock.UtcNow), Is.EqualTo(1));

            _ = await service.ClaimPendingAsync(seller).ConfigureAwait(false);
            _ = await service.ClaimPendingAsync(bidder1).ConfigureAwait(false);
            _ = await service.ClaimPendingAsync(bidder2).ConfigureAwait(false);

            var (saleFee, netProceeds) = cfg.ComputeSaleFee(1_000);
            AssertConservation(store, cfg, originId, expectedTotalZen: 150_000 - ListingFee - saleFee, seller, bidder1, bidder2);
            var winningLogin = store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.Auctions.Single().HighestBidderLogin!;
            var winner = string.Equals(winningLogin, "bidder1", StringComparison.Ordinal) ? bidder1 : bidder2;
            var loser = ReferenceEquals(winner, bidder1) ? bidder2 : bidder1;
            Assert.Multiple(() =>
            {
                Assert.That(winner.Inventory!.Items.Single().Serial, Is.EqualTo(originId));
                Assert.That(winner.Money, Is.EqualTo(49_000));
                Assert.That(loser.Inventory!.Items, Is.Empty);
                Assert.That(loser.Money, Is.EqualTo(50_000));
                Assert.That(seller.Inventory!.Items, Is.Empty);
                Assert.That(seller.Money, Is.EqualTo(40_000 + netProceeds));
            });
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
            await bidder1.DisposeAsync().ConfigureAwait(false);
            await bidder2.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Concurrent bids with different amounts conserve both Zen and WCoinC across repeated interleavings.</summary>
    /// <param name="currency">The auction currency (<c>Zen</c> or <c>WCoinC</c>).</param>
    /// <returns>The task.</returns>
    [TestCase("Zen")]
    [TestCase("WCoinC")]
    public async Task ConcurrentBidsDifferentAmountsConserveCurrencyAndItemAsync(string currency)
    {
        var isZen = string.Equals(currency, "Zen", StringComparison.Ordinal);
        var rounds = isZen ? 5 : 1;
        for (var round = 0; round < rounds; round++)
        {
            var store = new JsonStateStore();
            var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
            var def = MakeWeaponDef();
            world.Configuration.Items.Add(def);
            var cfg = CreateAuctionConfig();
            var service = new ItemAuctionService(store, cfg);

            var seller = await EnterPlayerAsync(world, "seller", "Seller", money: 50_000, wCoinC: 10_000).ConfigureAwait(false);
            var bidder1 = await EnterPlayerAsync(world, "bidder1", "BidderOne", money: 50_000, wCoinC: 10_000).ConfigureAwait(false);
            var bidder2 = await EnterPlayerAsync(world, "bidder2", "BidderTwo", money: 50_000, wCoinC: 10_000).ConfigureAwait(false);
            try
            {
                var sword = MakeItem(def, level: 7);
                var originId = sword.EnsureSerial();
                Assert.That(await seller.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);

                var auctionId = (await service.CreateAuctionAsync(seller, 12, currency, 1_000, durationHours: 1).ConfigureAwait(false)).AuctionId!;

                var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var b1 = Task.Run(async () =>
                {
                    await start.Task.ConfigureAwait(false);
                    return await service.PlaceBidAsync(bidder1, auctionId, 1_000).ConfigureAwait(false);
                });
                var b2 = Task.Run(async () =>
                {
                    await start.Task.ConfigureAwait(false);
                    return await service.PlaceBidAsync(bidder2, auctionId, 1_200).ConfigureAwait(false);
                });
                start.SetResult();
                _ = await Task.WhenAll(b1, b2).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

                world.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
                Assert.That(service.SettleEndedAuctions(world.Clock.UtcNow), Is.EqualTo(1));
                _ = await service.ClaimPendingAsync(seller).ConfigureAwait(false);
                _ = await service.ClaimPendingAsync(bidder1).ConfigureAwait(false);
                _ = await service.ClaimPendingAsync(bidder2).ConfigureAwait(false);

                var auction = store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.Auctions.Single();
                var (saleFee, netProceeds) = cfg.ComputeSaleFee(auction.CurrentBid);
                Assert.That(auction.CurrentBid, Is.EqualTo(1_200));
                Assert.That(auction.HighestBidderLogin, Is.EqualTo("bidder2"));

                if (isZen)
                {
                    AssertConservation(store, cfg, originId, expectedTotalZen: 150_000 - ListingFee - saleFee, seller, bidder1, bidder2);
                    Assert.That(seller.Money, Is.EqualTo(40_000 + netProceeds));
                    Assert.That(bidder1.Money, Is.EqualTo(50_000));
                    Assert.That(bidder2.Money, Is.EqualTo(48_800));
                }
                else
                {
                    AssertConservation(store, cfg, originId, expectedTotalZen: 150_000 - ListingFee, seller, bidder1, bidder2);
                    Assert.That(seller.Account!.WCoinC + bidder1.Account!.WCoinC + bidder2.Account!.WCoinC, Is.EqualTo(30_000 - saleFee));
                    Assert.That(seller.Account.WCoinC, Is.EqualTo(10_000 + netProceeds));
                    Assert.That(bidder1.Account.WCoinC, Is.EqualTo(10_000));
                    Assert.That(bidder2.Account.WCoinC, Is.EqualTo(8_800));
                }
            }
            finally
            {
                await seller.DisposeAsync().ConfigureAwait(false);
                await bidder1.DisposeAsync().ConfigureAwait(false);
                await bidder2.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Cancelling an auction with an active bid is refused and preserves both item escrow and bidder funds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CancelWithBidPresentIsRefusedAndPreservesItemAndFundsAsync()
    {
        var store = new JsonStateStore();
        var world = new PlayerWorld();
        var def = MakeWeaponDef();
        world.Configuration.Items.Add(def);
        var cfg = CreateAuctionConfig();
        var service = new ItemAuctionService(store, cfg);

        var seller = await EnterPlayerAsync(world, "seller", "Seller", money: 50_000).ConfigureAwait(false);
        var bidder = await EnterPlayerAsync(world, "bidder", "Bidder", money: 50_000).ConfigureAwait(false);
        try
        {
            var sword = MakeItem(def, level: 8);
            var originId = sword.EnsureSerial();
            Assert.That(await seller.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);
            var auctionId = (await service.CreateAuctionAsync(seller, 12, "Zen", 2_000, durationHours: 1).ConfigureAwait(false)).AuctionId!;
            Assert.That((await service.PlaceBidAsync(bidder, auctionId, 2_000).ConfigureAwait(false)).Success, Is.True);

            var cancel1 = await service.CancelAuctionAsync(seller, auctionId).ConfigureAwait(false);
            var cancel2 = await service.CancelAuctionAsync(seller, auctionId).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(cancel1.Success, Is.False);
                Assert.That(cancel1.Error, Is.EqualTo("hasBids"));
                Assert.That(cancel2.Success, Is.False);
                Assert.That(cancel2.Error, Is.EqualTo("hasBids"));
                Assert.That(seller.Inventory.Items, Is.Empty);
                Assert.That(bidder.Inventory!.Items, Is.Empty);
                Assert.That(bidder.Money, Is.EqualTo(48_000));
            });

            AssertConservation(store, cfg, originId, expectedTotalZen: 100_000 - ListingFee, seller, bidder);

            world.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
            Assert.That(service.SettleEndedAuctions(world.Clock.UtcNow), Is.EqualTo(1));
            _ = await service.ClaimPendingAsync(bidder).ConfigureAwait(false);
            _ = await service.ClaimPendingAsync(seller).ConfigureAwait(false);

            var (saleFee, netProceeds) = cfg.ComputeSaleFee(2_000);
            AssertConservation(store, cfg, originId, expectedTotalZen: 100_000 - ListingFee - saleFee, seller, bidder);
            Assert.Multiple(() =>
            {
                Assert.That(bidder.Inventory!.Items.Single().Serial, Is.EqualTo(originId));
                Assert.That(seller.Money, Is.EqualTo(40_000 + netProceeds));
            });
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
            await bidder.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Competing cancel and bid calls always yield either a cancelled auction with refunded bidder or an active/settled auction with one sale.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentCancelAndBidNeverLoseItemOrBidderFundsAsync()
    {
        for (var round = 0; round < 5; round++)
        {
            var store = new JsonStateStore();
            var world = new PlayerWorld();
            var def = MakeWeaponDef();
            world.Configuration.Items.Add(def);
            var cfg = CreateAuctionConfig();
            var service = new ItemAuctionService(store, cfg);

            var seller = await EnterPlayerAsync(world, "seller", "Seller", money: 50_000).ConfigureAwait(false);
            var bidder = await EnterPlayerAsync(world, "bidder", "Bidder", money: 50_000).ConfigureAwait(false);
            try
            {
                var sword = MakeItem(def, level: 6);
                var originId = sword.EnsureSerial();
                Assert.That(await seller.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);
                var auctionId = (await service.CreateAuctionAsync(seller, 12, "Zen", 1_000, durationHours: 1).ConfigureAwait(false)).AuctionId!;

                var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var cancelTask = Task.Run(async () =>
                {
                    await start.Task.ConfigureAwait(false);
                    return await service.CancelAuctionAsync(seller, auctionId).ConfigureAwait(false);
                });
                var bidTask = Task.Run(async () =>
                {
                    await start.Task.ConfigureAwait(false);
                    return await service.PlaceBidAsync(bidder, auctionId, 1_000).ConfigureAwait(false);
                });
                start.SetResult();
                var results = await Task.WhenAll(cancelTask, bidTask).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

                world.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
                _ = service.SettleEndedAuctions(world.Clock.UtcNow);
                _ = await service.ClaimPendingAsync(seller).ConfigureAwait(false);
                _ = await service.ClaimPendingAsync(bidder).ConfigureAwait(false);

                var auction = store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.Auctions.Single();
                if (auction.Status == ItemAuctionStatus.Cancelled)
                {
                    Assert.That(results[0].Success, Is.True);
                    AssertConservation(store, cfg, originId, expectedTotalZen: 100_000 - ListingFee, seller, bidder);
                    Assert.Multiple(() =>
                    {
                        Assert.That(seller.Inventory.Items.Single().Serial, Is.EqualTo(originId));
                        Assert.That(bidder.Inventory!.Items, Is.Empty);
                        Assert.That(bidder.Money, Is.EqualTo(50_000));
                    });
                }
                else
                {
                    var (saleFee, netProceeds) = cfg.ComputeSaleFee(1_000);
                    Assert.That(auction.Status, Is.EqualTo(ItemAuctionStatus.Settled));
                    AssertConservation(store, cfg, originId, expectedTotalZen: 100_000 - ListingFee - saleFee, seller, bidder);
                    Assert.Multiple(() =>
                    {
                        Assert.That(bidder.Inventory!.Items.Single().Serial, Is.EqualTo(originId));
                        Assert.That(seller.Inventory.Items, Is.Empty);
                        Assert.That(seller.Money, Is.EqualTo(40_000 + netProceeds));
                    });
                }
            }
            finally
            {
                await seller.DisposeAsync().ConfigureAwait(false);
                await bidder.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Full bag and full Zen capacity keep deliveries and payouts safely pending until space is freed, then deliver exactly once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullBagAndFullZenPayoutStayPendingSafelyWithoutLossOrDuplicationAsync()
    {
        var store = new JsonStateStore();
        var world = new PlayerWorld();
        var def = MakeWeaponDef();
        var fillerDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 98, Width = 8, Height = 8, Durability = 1 };
        world.Configuration.Items.Add(def);
        world.Configuration.Items.Add(fillerDef);
        var cfg = CreateAuctionConfig();
        var service = new ItemAuctionService(store, cfg);

        var seller = await EnterPlayerAsync(world, "seller", "Seller", money: 50_000).ConfigureAwait(false);
        var winner = await EnterPlayerAsync(world, "winner", "Winner", money: 50_000).ConfigureAwait(false);
        try
        {
            var sword = MakeItem(def, level: 10);
            var originId = sword.EnsureSerial();
            Assert.That(await seller.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);
            var auctionId = (await service.CreateAuctionAsync(seller, 12, "Zen", 1_000, durationHours: 1).ConfigureAwait(false)).AuctionId!;
            Assert.That((await service.PlaceBidAsync(winner, auctionId, 1_000).ConfigureAwait(false)).Success, Is.True);

            world.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
            Assert.That(service.SettleEndedAuctions(world.Clock.UtcNow), Is.EqualTo(1));

            // Full bag blocks item delivery without losing the pending delivery.
            var filler = MakeItem(fillerDef, level: 0);
            Assert.That(await winner.Inventory!.AddItemAsync(12, filler).ConfigureAwait(false), Is.True);
            var blockedItem = await service.ClaimPendingAsync(winner).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(blockedItem.ClaimedItems, Is.Zero);
                Assert.That(store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingDeliveries, Has.Exactly(1).Items);
            });

            // Free space -> delivers exact single copy once.
            Assert.That(await winner.Inventory.RemoveItemAsync(filler).ConfigureAwait(false), Is.True);
            var delivered = await service.ClaimPendingAsync(winner).ConfigureAwait(false);
            var replayItem = await service.ClaimPendingAsync(winner).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(delivered.ClaimedItems, Is.EqualTo(1));
                Assert.That(replayItem.ClaimedItems, Is.Zero);
                Assert.That(winner.Inventory.Items.Single().Serial, Is.EqualTo(originId));
            });

            // Full Zen bag blocks payout safely without losing it.
            var maxMoney = world.Configuration.MaximumInventoryMoney;
            var addedToCap = maxMoney - 100 - seller.Money;
            Assert.That(seller.TryAddMoney(addedToCap), Is.True);
            var blockedZen = await service.ClaimPendingAsync(seller).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(blockedZen.ClaimedZen, Is.Zero);
                Assert.That(store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingPayouts, Has.Exactly(1).Items);
            });

            // Spend 1,000 Zen -> exact net payout (950) delivered once.
            Assert.That(seller.TryRemoveMoney(1_000), Is.True);
            var paid = await service.ClaimPendingAsync(seller).ConfigureAwait(false);
            var replayPaid = await service.ClaimPendingAsync(seller).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(paid.ClaimedZen, Is.EqualTo(950));
                Assert.That(replayPaid.ClaimedZen, Is.Zero);
                Assert.That(seller.Money, Is.EqualTo(maxMoney - 150));
                Assert.That(store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingPayouts, Is.Empty);
            });
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
            await winner.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Settlement and winner claim succeed while seller is offline; seller receives net proceeds once upon logging back in.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SellerOfflineDuringSettlementAndClaimIsPaidOnceOnLaterLoginAsync()
    {
        var store = new JsonStateStore();
        var world = new PlayerWorld();
        var def = MakeWeaponDef();
        world.Configuration.Items.Add(def);
        var cfg = CreateAuctionConfig();
        var service = new ItemAuctionService(store, cfg);
        ItemAuctionService.ConfigureForContext(world, service);

        var seller = await EnterPlayerAsync(world, "offlineSeller", "OfflineSeller", money: 50_000).ConfigureAwait(false);
        var winner = await EnterPlayerAsync(world, "winner", "Winner", money: 50_000).ConfigureAwait(false);
        var sellerCharacter = seller.SelectedCharacter!;
        Player? sellerBack = null;
        try
        {
            var sword = MakeItem(def, level: 9);
            var originId = sword.EnsureSerial();
            Assert.That(await seller.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);
            var auctionId = (await service.CreateAuctionAsync(seller, 12, "Zen", 2_000, durationHours: 1).ConfigureAwait(false)).AuctionId!;
            Assert.That((await service.PlaceBidAsync(winner, auctionId, 2_000).ConfigureAwait(false)).Success, Is.True);

            var sellerMoneyAtLogout = seller.Money;
            await seller.DisposeAsync().ConfigureAwait(false);

            // Settle and deliver item while seller is offline.
            world.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
            Assert.That(service.SettleEndedAuctions(world.Clock.UtcNow), Is.EqualTo(1));
            var winnerClaim = await service.ClaimPendingAsync(winner).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(winnerClaim.ClaimedItems, Is.EqualTo(1));
                Assert.That(winner.Inventory!.Items.Single().Serial, Is.EqualTo(originId));
                var pending = store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingPayouts.Single();
                Assert.That(pending.RecipientLogin, Is.EqualTo("offlineSeller"));
                Assert.That(pending.Amount, Is.EqualTo(1_900));
            });

            // Seller logs in later -> login claim pays net proceeds exactly once.
            (sellerBack, _) = await world.EnterAsync(sellerCharacter).ConfigureAwait(false);
            sellerBack.Account!.LoginName = "offlineSeller";
            await ItemAuctionService.ClaimOnLoginAsync(sellerBack).ConfigureAwait(false);
            await ItemAuctionService.ClaimOnLoginAsync(sellerBack).ConfigureAwait(false);

            var (saleFee, netProceeds) = cfg.ComputeSaleFee(2_000);
            AssertConservation(store, cfg, originId, expectedTotalZen: 100_000 - ListingFee - saleFee, sellerBack, winner);
            Assert.Multiple(() =>
            {
                Assert.That(sellerBack.Money, Is.EqualTo(sellerMoneyAtLogout + netProceeds));
                Assert.That(store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingPayouts, Is.Empty);
            });
        }
        finally
        {
            if (sellerBack is not null)
            {
                await sellerBack.DisposeAsync().ConfigureAwait(false);
            }

            await winner.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Constructing fresh service instances after crashes between Save 1 and Save 2 yields exact single delivery and exact single payout.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestartMidDeliveryAndMidPayoutOverFreshServiceNeverDuplicatesOrLosesAsync()
    {
        var store = new JsonStateStore();
        var world = new PlayerWorld();
        var def = MakeWeaponDef();
        world.Configuration.Items.Add(def);
        var cfg = CreateAuctionConfig();

        var service1 = new ItemAuctionService(store, cfg);
        var seller = await EnterPlayerAsync(world, "seller", "Seller", money: 50_000).ConfigureAwait(false);
        var winner = await EnterPlayerAsync(world, "winner", "Winner", money: 50_000).ConfigureAwait(false);
        try
        {
            var sword = MakeItem(def, level: 11);
            var originId = sword.EnsureSerial();
            Assert.That(await seller.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);
            var auctionId = (await service1.CreateAuctionAsync(seller, 12, "Zen", 3_000, durationHours: 1).ConfigureAwait(false)).AuctionId!;
            Assert.That((await service1.PlaceBidAsync(winner, auctionId, 3_000).ConfigureAwait(false)).Success, Is.True);
            world.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
            Assert.That(service1.SettleEndedAuctions(world.Clock.UtcNow), Is.EqualTo(1));

            // Crash right between winner delivery Save 1 (DB + AssetOperation receipt) and Save 2 (state removal).
            store.ThrowOnUpdatePredicate = next => next.PendingDeliveries.Count == 0;
            Assert.ThrowsAsync<IOException>(async () => await service1.ClaimPendingAsync(winner).ConfigureAwait(false));

            // Fresh service instance #2 recovers winner delivery without creating a duplicate item.
            store.ThrowOnUpdatePredicate = null;
            var service2 = new ItemAuctionService(store, cfg);
            var winnerReplay = await service2.ClaimPendingAsync(winner).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(winnerReplay.ClaimedItems, Is.Zero);
                Assert.That(winner.Inventory!.Items.Single().Serial, Is.EqualTo(originId));
                Assert.That(store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingDeliveries, Is.Empty);
            });

            // Crash right between seller payout Save 1 (Zen + AssetOperation receipt) and Save 2 (state removal).
            store.ThrowOnUpdatePredicate = next => next.PendingPayouts.Count == 0;
            Assert.ThrowsAsync<IOException>(async () => await service2.ClaimPendingAsync(seller).ConfigureAwait(false));

            // Fresh service instance #3 recovers seller payout without paying twice.
            store.ThrowOnUpdatePredicate = null;
            var service3 = new ItemAuctionService(store, cfg);
            var sellerReplay = await service3.ClaimPendingAsync(seller).ConfigureAwait(false);
            var (saleFee, netProceeds) = cfg.ComputeSaleFee(3_000);
            AssertConservation(store, cfg, originId, expectedTotalZen: 100_000 - ListingFee - saleFee, seller, winner);
            Assert.Multiple(() =>
            {
                Assert.That(sellerReplay.ClaimedZen, Is.Zero);
                Assert.That(seller.Money, Is.EqualTo(40_000 + netProceeds));
                Assert.That(store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingPayouts, Is.Empty);
            });
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
            await winner.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Escrow contracts guard terminal states, enforce the 24-hour dispute boundary, and keep concurrent release/unmatched-fund operations idempotent.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EscrowTerminalStateGuardsAndConcurrentTransitionsConserveContractStateAsync()
    {
        var store = new JsonStateStore();
        var plugin = new EscrowContractsPlugIn
        {
            Configuration = new EscrowConfiguration { FileName = "escrow-hard.json" },
            StateStore = store,
        };

        var t0 = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var sword = MakeItem(MakeWeaponDef(), level: 9);
        var serial = sword.EnsureSerial();
        var created = plugin.CreateContract(sword, "seller", "buyer", "Zen", 5_000, t0, t0.AddHours(24));
        Assert.Multiple(() =>
        {
            Assert.That(created.ItemSerial, Is.EqualTo(serial));
            Assert.That(created.ItemLevel, Is.EqualTo((byte)9));
            Assert.That(created.Status, Is.EqualTo(EscrowContractsPlugIn.EscrowContractStatus.Pending));
        });

        // Concurrent MarkPaid calls preserve first PaidUtc.
        var paidResults = await Task.WhenAll(
            Task.Run(() => plugin.MarkPaid(created.Id, t0.AddMinutes(5))),
            Task.Run(() => plugin.MarkPaid(created.Id, t0.AddMinutes(10)))).ConfigureAwait(false);
        var firstPaidUtc = paidResults[0]!.PaidUtc;
        Assert.That(paidResults[1]!.PaidUtc, Is.EqualTo(firstPaidUtc));

        // Concurrent ReleaseIdempotent releases at most once.
        var relResults = await Task.WhenAll(
            Enumerable.Range(0, 6).Select(i => Task.Run(() => plugin.ReleaseIdempotent(created.Id, t0.AddMinutes(20 + i))))).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(relResults.Count(r => r.NewlyReleased), Is.EqualTo(1));
            Assert.That(relResults.Select(r => r.Contract!.ReleasedUtc).Distinct().Count(), Is.EqualTo(1));
        });

        // Terminal Released contract refuses MarkPaid, MarkHeld, TryOpenDispute, and ResolveDisputeAsync.
        var afterMarkPaid = plugin.MarkPaid(created.Id, t0.AddHours(2))!;
        var afterMarkHeld = plugin.MarkHeld(created.Id, t0.AddHours(2))!;
        var disputeOpened = plugin.TryOpenDispute(created.Id, t0.AddHours(2));
        var resolveAttempt = await plugin.ResolveDisputeAsync(created.Id, "Should fail", t0.AddHours(3)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(afterMarkPaid.Status, Is.EqualTo(EscrowContractsPlugIn.EscrowContractStatus.Released));
            Assert.That(afterMarkPaid.PaidUtc, Is.EqualTo(firstPaidUtc));
            Assert.That(afterMarkHeld.Status, Is.EqualTo(EscrowContractsPlugIn.EscrowContractStatus.Released));
            Assert.That(afterMarkHeld.HeldUtc, Is.Null);
            Assert.That(disputeOpened, Is.False);
            Assert.That(resolveAttempt, Is.False);
        });

        // Disputed contract resolves exactly once; second resolve cannot overwrite note or timestamp.
        var c2 = plugin.CreateContract(MakeItem(MakeWeaponDef(), level: 7), "seller", "buyer", "Zen", 2_000, t0, t0.AddHours(24));
        store.Update<EscrowContractsPlugIn.EscrowState>("escrow-hard.json", EscrowContractsPlugIn.SectionKey, s =>
        {
            s!.OpenContracts.Single(c => c.Id == c2.Id).ReservationLapsedUtc = t0.AddHours(1);
            return s;
        });
        Assert.That(plugin.TryOpenDispute(c2.Id, t0.AddHours(25)), Is.False);
        Assert.That(plugin.TryOpenDispute(c2.Id, t0.AddHours(24).AddMinutes(59)), Is.True);
        Assert.That(await plugin.ResolveDisputeAsync(c2.Id, "First note", t0.AddHours(26)).ConfigureAwait(false), Is.True);
        Assert.That(await plugin.ResolveDisputeAsync(c2.Id, "Overwrite attempt", t0.AddHours(27)).ConfigureAwait(false), Is.False);
        var resolvedC2 = store.Read<EscrowContractsPlugIn.EscrowState>("escrow-hard.json", EscrowContractsPlugIn.SectionKey)!.OpenContracts.Single(c => c.Id == c2.Id);
        Assert.Multiple(() =>
        {
            Assert.That(resolvedC2.ResolutionNote, Is.EqualTo("First note"));
            Assert.That(resolvedC2.ResolvedUtc, Is.EqualTo(t0.AddHours(26)));
        });

        // Concurrent unmatched-fund recording with same reference creates exactly one entry.
        var unmatched = await Task.WhenAll(
            Enumerable.Range(0, 6).Select(i => Task.Run(() => plugin.RecordUnmatchedFund("ref-dup", "buyer", 500, "Zen", t0.AddMinutes(i))))).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(unmatched.Select(u => u.Id).Distinct().Count(), Is.EqualTo(1));
            Assert.That(store.Read<EscrowContractsPlugIn.EscrowState>("escrow-hard.json", EscrowContractsPlugIn.SectionKey)!.UnmatchedFunds, Has.Exactly(1).Items);
        });
    }

    private static ItemAuctionConfiguration CreateAuctionConfig()
        => new() { Enabled = true, SafeZoneOnly = false, FileName = HnmoSaveFolder.DefaultStateFileName };

    private static Model.ItemDefinition MakeWeaponDef()
        => new() { Id = Guid.NewGuid(), Group = 0, Number = 14, Width = 1, Height = 1, Name = "Dragon Sword", Durability = 50, IsTradable = true };

    private static Item MakeItem(Model.ItemDefinition def, byte level)
    {
        var item = ModelBuilder.Item(def);
        item.Level = level;
        item.Durability = def.Durability;
        return item;
    }

    private static async Task<Player> EnterPlayerAsync(PlayerWorld world, string login, string name, int money = 0, int wCoinC = 0)
    {
        world.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var character = world.Character();
        character.Name = name;
        character.Inventory!.Money = money;
        var (player, _) = await world.EnterAsync(character).ConfigureAwait(false);
        player.Account!.LoginName = login;
        player.Account.WCoinC = wCoinC;
        world.Players.Add(player);
        return player;
    }

    private static void AssertConservation(JsonStateStore store, ItemAuctionConfiguration cfg, Guid originId, long expectedTotalZen, params Player[] players)
    {
        var state = store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey) ?? new ItemAuctionState();
        var itemCount = players.Sum(p => p.Inventory!.Items.Count(i => i.Serial == originId))
            + state.Auctions.Count(a => a.Status == ItemAuctionStatus.Active && a.OriginId == originId)
            + state.PendingDeliveries.Count(d => d.OriginId == originId);
        var totalZen = players.Sum(p => (long)p.Money)
            + state.Auctions.Where(a => a.Status == ItemAuctionStatus.Active && string.Equals(a.Currency, "Zen", StringComparison.OrdinalIgnoreCase)).Sum(a => a.CurrentBid)
            + state.PendingPayouts.Where(p => string.Equals(p.Currency, "Zen", StringComparison.OrdinalIgnoreCase)).Sum(p => p.Amount);
        Assert.Multiple(() =>
        {
            Assert.That(itemCount, Is.EqualTo(1), "Item with matching OriginId must exist exactly once.");
            Assert.That(totalZen, Is.EqualTo(expectedTotalZen), "Total Zen across wallets, active bids, and pending payouts must balance.");
        });
    }

    private sealed class JsonStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Lock _lock = new();
        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public Func<ItemAuctionState, bool>? ThrowOnUpdatePredicate { get; set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            lock (this._lock)
            {
                var key = (fileName ?? string.Empty, sectionKey);
                return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            }
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            lock (this._lock)
            {
                var key = (fileName ?? string.Empty, sectionKey);
                var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
                var next = mutator(existing);
                if (next is ItemAuctionState auctionState && this.ThrowOnUpdatePredicate?.Invoke(auctionState) is true)
                {
                    throw new IOException("Simulated store failure between saves.");
                }

                this._raw[key] = JsonSerializer.Serialize(next, Options);
                return next;
            }
        }
    }
}
