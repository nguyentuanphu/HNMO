// <copyright file="Batch59ItemAuctionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #59 Piece 6: Item Auction configuration, lifecycle, safety guards, failure recovery, and 15-second settlement.</summary>
[TestFixture]
internal sealed class Batch59ItemAuctionTests
{
    [TearDown]
    public void ResetCulture() => PlayerMessage.Culture = null;

    [Test]
    public void DefaultConfigurationAndDurationAndIncrementRules()
    {
        var cfg = new ItemAuctionConfiguration();
        Assert.Multiple(() =>
        {
            Assert.That(cfg.Enabled, Is.False);
            Assert.That(cfg.AllowZen, Is.True);
            Assert.That(cfg.AllowWCoinC, Is.True);
            Assert.That(cfg.AllowWCoinP, Is.False);
            Assert.That(cfg.AllowGoblinPoints, Is.False);
            Assert.That(cfg.SaleFeePercent, Is.EqualTo(5.0));
            Assert.That(cfg.ListingZenFee, Is.EqualTo(10_000L));
            Assert.That(cfg.MaxActiveAuctionsPerAccount, Is.EqualTo(5));
            Assert.That(cfg.MinDurationHours, Is.EqualTo(1));
            Assert.That(cfg.MaxDurationHours, Is.EqualTo(168));
            Assert.That(cfg.DefaultDurationHours, Is.EqualTo(24));
            Assert.That(cfg.MinBidIncrementPercent, Is.EqualTo(5.0));
            Assert.That(cfg.MinBidIncrementAbsolute, Is.EqualTo(100L));
            Assert.That(cfg.AntiSnipeExtensionSeconds, Is.EqualTo(120));
            Assert.That(cfg.SafeZoneOnly, Is.True);
            Assert.That(cfg.ShowSellerName, Is.False);
            Assert.That(cfg.IsClosing, Is.False);
            Assert.That(cfg.ClampDurationHours(null), Is.EqualTo(24));
            Assert.That(cfg.ClampDurationHours(0), Is.EqualTo(1));
            Assert.That(cfg.ClampDurationHours(999), Is.EqualTo(168));
            Assert.That(cfg.ComputeMinimumNextBid(0, 500, 0), Is.EqualTo(500));
            Assert.That(cfg.ComputeMinimumNextBid(500, 500, 1), Is.EqualTo(600), "Absolute step 100 beats 5% of 500 (25).");
            Assert.That(cfg.ComputeMinimumNextBid(10_000, 500, 1), Is.EqualTo(10_500), "5% of 10,000 (500) beats absolute step 100.");
            Assert.That(cfg.ComputeSaleFee(10_000), Is.EqualTo((500L, 9_500L)));
        });
    }

    [Test]
    public async Task CreateBidOutbidRefundAntiSnipeSettleAndClaimAsync()
    {
        var stateStore = new JsonStateStore();
        var world = new PlayerWorld();
        var cfg = new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, FileName = HnmoSaveFolder.DefaultStateFileName };
        var service = new ItemAuctionService(stateStore, cfg);
        ItemAuctionService.ConfigureForContext(world, service);

        var def = MakeWeaponDef();
        world.Configuration.Items.Add(def);

        var seller = await EnterPlayerAsync(world, "seller", "Seller", money: 50_000).ConfigureAwait(false);
        var bidder1 = await EnterPlayerAsync(world, "bidder1", "BidderOne", money: 50_000).ConfigureAwait(false);
        var bidder2 = await EnterPlayerAsync(world, "bidder2", "BidderTwo", money: 50_000).ConfigureAwait(false);

        try
        {
            var sword = MakeItem(def, level: 9);
            var originId = sword.EnsureSerial();
            Assert.That(await seller.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);

            var createRes = await service.CreateAuctionAsync(seller, 12, "Zen", 1_000, durationHours: 1).ConfigureAwait(false);
            Assert.That(createRes.Success, Is.True);
            var auctionId = createRes.AuctionId!;

            Assert.Multiple(() =>
            {
                Assert.That(seller.Inventory.GetItem(12), Is.Null);
                Assert.That(seller.Money, Is.EqualTo(40_000));
                Assert.That(service.GetPublicListings()[0].SellerLogin, Is.Empty, "Seller name hidden when ShowSellerName is false.");
            });

            cfg.ShowSellerName = true;
            var publicWithNames = service.GetPublicListings()[0];
            Assert.Multiple(() =>
            {
                Assert.That(publicWithNames.SellerLogin, Is.Empty, "Account login must never be exposed publicly.");
                Assert.That(publicWithNames.SellerCharacterName, Is.EqualTo("Seller"));
            });

            // Self-bid refused.
            Assert.That((await service.PlaceBidAsync(seller, auctionId, 1_000).ConfigureAwait(false)).Error, Is.EqualTo("selfBid"));

            // Bidder 1 opens with 1,000.
            Assert.That((await service.PlaceBidAsync(bidder1, auctionId, 1_000).ConfigureAwait(false)).Success, Is.True);
            Assert.That(bidder1.Money, Is.EqualTo(49_000));
            Assert.That((await service.PlaceBidAsync(bidder1, auctionId, 1_200).ConfigureAwait(false)).Error, Is.EqualTo("alreadyHighest"));
            Assert.That((await service.PlaceBidAsync(bidder2, auctionId, 1_050).ConfigureAwait(false)).Error, Is.EqualTo("bidTooLow"));
            Assert.That((await service.CancelAuctionAsync(seller, auctionId).ConfigureAwait(false)).Error, Is.EqualTo("hasBids"));

            // Advance into last 60 seconds -> Bidder 2 triggers anti-snipe extension to now + 120s and queues refund for Bidder 1.
            world.Clock.Advance(TimeSpan.FromMinutes(59).TotalMilliseconds);
            var bidTime = world.Clock.UtcNow;
            Assert.That((await service.PlaceBidAsync(bidder2, auctionId, 1_100).ConfigureAwait(false)).Success, Is.True);
            Assert.That(service.GetPublicListings()[0].EndsAtUtc, Is.EqualTo(bidTime.AddSeconds(120)));

            // Advance past extended end -> settle!
            world.Clock.Advance(TimeSpan.FromSeconds(125).TotalMilliseconds);
            Assert.That(service.SettleEndedAuctions(world.Clock.UtcNow), Is.EqualTo(1));

            // Full bag keeps won item waiting (never expires).
            var filler = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 99, Width = 8, Height = 8, Durability = 1 };
            var fillerItem = MakeItem(filler, level: 0);
            Assert.That(await bidder2.Inventory!.AddItemAsync(12, fillerItem).ConfigureAwait(false), Is.True);
            var blockedClaim = await service.ClaimPendingAsync(bidder2).ConfigureAwait(false);
            Assert.That(blockedClaim.ClaimedItems, Is.Zero);
            Assert.That(stateStore.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingDeliveries, Has.Exactly(1).Items);

            // Free slot -> Bidder 2 claims item with original OriginId intact.
            Assert.That(await bidder2.Inventory.RemoveItemAsync(fillerItem).ConfigureAwait(false), Is.True);
            var wonClaim = await service.ClaimPendingAsync(bidder2).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(wonClaim.ClaimedItems, Is.EqualTo(1));
                Assert.That(bidder2.Inventory.Items.Single().Serial, Is.EqualTo(originId));
            });

            // Bidder 1 claims full refund (1,000), seller claims net proceeds (1,100 - 5% = 1,045).
            var refundClaim = await service.ClaimPendingAsync(bidder1).ConfigureAwait(false);
            var sellerClaim = await service.ClaimPendingAsync(seller).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(refundClaim.ClaimedZen, Is.EqualTo(1_000));
                Assert.That(bidder1.Money, Is.EqualTo(50_000));
                Assert.That(sellerClaim.ClaimedZen, Is.EqualTo(1_045));
                Assert.That(seller.Money, Is.EqualTo(41_045));
            });
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
            await bidder1.DisposeAsync().ConfigureAwait(false);
            await bidder2.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task RestrictionsAndSeasonCurrenciesAndClosingModeWorkAsync()
    {
        var stateStore = new JsonStateStore();
        var def = MakeWeaponDef();
        var questDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 23, Width = 1, Height = 1, IsQuestItem = true, Durability = 1 };

        // Arena blocks WCoinC.
        var arenaWorld = new PlayerWorld { Realm = RealmKind.Arena };
        arenaWorld.Configuration.Items.Add(def);
        var arenaService = new ItemAuctionService(stateStore, new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, FileName = "arena.json" });
        var arenaPlayer = await EnterPlayerAsync(arenaWorld, "a1", "ArenaHero", money: 50_000, wCoinC: 5_000).ConfigureAwait(false);
        await arenaPlayer.Inventory!.AddItemAsync(12, MakeItem(def, 1)).ConfigureAwait(false);
        Assert.That((await arenaService.CreateAuctionAsync(arenaPlayer, 12, "WCoinC", 100).ConfigureAwait(false)).Error, Is.EqualTo("currencyDisabled"));
        await arenaPlayer.DisposeAsync().ConfigureAwait(false);

        // Classic blocks WCoinC when cash-shop feature is unavailable (GetSettings is null).
        var classicWorld = new PlayerWorld { Realm = RealmKind.Classic };
        classicWorld.Configuration.Items.Add(def);
        var classicService = new ItemAuctionService(stateStore, new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, FileName = "classic.json" });
        var classicPlayer = await EnterPlayerAsync(classicWorld, "c1", "ClassicHero", money: 50_000, wCoinC: 5_000).ConfigureAwait(false);
        await classicPlayer.Inventory!.AddItemAsync(12, MakeItem(def, 1)).ConfigureAwait(false);
        Assert.That((await classicService.CreateAuctionAsync(classicPlayer, 12, "WCoinC", 100).ConfigureAwait(false)).Error, Is.EqualTo("currencyDisabled"));
        await classicPlayer.DisposeAsync().ConfigureAwait(false);

        // SeasonSix: WCoinC allowed, WCoinP/GoblinPoints off by default; quest/bound/banned/cooldown/closing checks.
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        world.Configuration.Items.Add(def);
        world.Configuration.Items.Add(questDef);
        var cfg = new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, BannedItems = ["14:99"], FileName = "s6.json" };
        var service = new ItemAuctionService(stateStore, cfg);
        var seller = await EnterPlayerAsync(world, "s1", "Seller", money: 50_000, wCoinC: 5_000).ConfigureAwait(false);
        var buyer = await EnterPlayerAsync(world, "b1", "Buyer", money: 50_000, wCoinC: 5_000).ConfigureAwait(false);
        try
        {
            await seller.Inventory!.AddItemAsync(12, MakeItem(questDef, 0)).ConfigureAwait(false);
            Assert.That((await service.CreateAuctionAsync(seller, 12, "Zen", 100).ConfigureAwait(false)).Error, Is.EqualTo("questItem"));

            var normal = MakeItem(def, 5);
            await seller.Inventory.AddItemAsync(13, normal).ConfigureAwait(false);
            Assert.That((await service.CreateAuctionAsync(seller, 13, "WCoinP", 100).ConfigureAwait(false)).Error, Is.EqualTo("currencyDisabled"));
            Assert.That((await service.CreateAuctionAsync(seller, 13, "GoblinPoints", 100).ConfigureAwait(false)).Error, Is.EqualTo("currencyDisabled"));

            service.IsItemCooldownProtected = (_, _) => true;
            Assert.That((await service.CreateAuctionAsync(seller, 13, "WCoinC", 100).ConfigureAwait(false)).Error, Is.EqualTo("cooldownProtected"));
            service.IsItemCooldownProtected = null;

            var created = await service.CreateAuctionAsync(seller, 13, "WCoinC", 1_000, durationHours: 1).ConfigureAwait(false);
            Assert.That(created.Success, Is.True);
            Assert.That((await service.PlaceBidAsync(buyer, created.AuctionId!, 1_000).ConfigureAwait(false)).Success, Is.True);
            Assert.That(buyer.Account!.WCoinC, Is.EqualTo(4_000));

            // Closing mode blocks new listings & new bids while settlement & claims still succeed!
            cfg.IsClosing = true;
            PlayerMessage.Culture = CultureInfo.GetCultureInfo("vi-VN");
            Assert.That((await service.CreateAuctionAsync(seller, 12, "Zen", 100).ConfigureAwait(false)).Error, Is.EqualTo("closing"));
            Assert.That((await service.PlaceBidAsync(buyer, created.AuctionId!, 2_000).ConfigureAwait(false)).Error, Is.EqualTo("closing"));

            world.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
            Assert.That(service.SettleEndedAuctions(world.Clock.UtcNow), Is.EqualTo(1));
            Assert.That((await service.ClaimPendingAsync(buyer).ConfigureAwait(false)).ClaimedItems, Is.EqualTo(1));
            var sellerClaim = await service.ClaimPendingAsync(seller).ConfigureAwait(false);
            Assert.That(sellerClaim.ClaimedCoins[CashShopCoinType.WCoinC], Is.EqualTo(950));
            Assert.That(seller.Account!.WCoinC, Is.EqualTo(5_950));
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
            await buyer.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task FailureRollbackUncertainCommitMissingAndBoundAndCleanupWarningAsync()
    {
        var stateStore = new JsonStateStore();
        var logger = new CapturingLogger();
        var def = MakeWeaponDef();
        var world = new PlayerWorld();
        world.Configuration.Items.Add(def);
        var cfg = new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, FileName = HnmoSaveFolder.DefaultStateFileName };
        var service = new ItemAuctionService(stateStore, cfg, logger);

        var p1 = await EnterPlayerAsync(world, "p1", "One", money: 50_000).ConfigureAwait(false);
        try
        {
            var item = MakeItem(def, 7);
            await p1.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);

            // Definitive save failure rolls back item and Zen listing fee.
            service.SavePlayerWithOutcome = (_, _) => ValueTask.FromResult(MarketSaveOutcome.DefinitiveFailure);
            Assert.That((await service.CreateAuctionAsync(p1, 12, "Zen", 1_000).ConfigureAwait(false)).Error, Is.EqualTo("saveFailed"));
            Assert.Multiple(() =>
            {
                Assert.That(p1.Inventory.GetItem(12), Is.SameAs(item));
                Assert.That(p1.Money, Is.EqualTo(50_000));
            });

            // Cancel zero-bid auction returns item immediately.
            service.SavePlayerWithOutcome = (_, _) => ValueTask.FromResult(MarketSaveOutcome.Saved);
            var created = await service.CreateAuctionAsync(p1, 12, "Zen", 1_000).ConfigureAwait(false);
            Assert.That(created.Success, Is.True);
            var cancelled = await service.CancelAuctionAsync(p1, created.AuctionId!).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(cancelled.Success, Is.True);
                Assert.That(cancelled.ClaimedItems, Is.EqualTo(1));
                Assert.That(p1.Inventory.Items, Has.Exactly(1).Items);
            });

            // Missing held item + bound item belonging to another account flag staff review.
            var boundItem = MakeItem(def, 7, Guid.NewGuid());
            GiftItemRegistry.Instance.Bind(boundItem);
            var boundSerial = boundItem.Serial!.Value;
            var boundSnap = MarketItemSnapshot.Capture(boundItem);
            var cleanupStorageId = Guid.NewGuid();
            service.HeldStorageCleaner = _ => throw new InvalidOperationException("Simulated cleanup error");
            stateStore.Update<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey, _ => new ItemAuctionState
            {
                PendingDeliveries =
                [
                    new ItemAuctionPendingDelivery { ReferenceId = "miss1", AuctionId = "a1", RecipientLogin = "p1", ItemSnapshot = null },
                    new ItemAuctionPendingDelivery { ReferenceId = "bnd1", AuctionId = "a2", RecipientLogin = "p1", OriginalHolderLogin = "someoneElse", OriginId = boundSerial, ItemSnapshot = boundSnap },
                    new ItemAuctionPendingDelivery { ReferenceId = "ok1", AuctionId = "a3", RecipientLogin = "p1", OriginalHolderLogin = "p1", HeldStorageId = cleanupStorageId, ItemSnapshot = MarketItemSnapshot.Capture(MakeItem(def, 8)) },
                ],
            });

            var reviewClaim = await service.ClaimPendingAsync(p1).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(reviewClaim.ReviewFlagged, Is.EqualTo(2));
                Assert.That(reviewClaim.ClaimedItems, Is.EqualTo(1), "Post-commit cleanup failure must never undo the committed claim.");
                Assert.That(logger.WarningCount, Is.GreaterThanOrEqualTo(3));
                var after = stateStore.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!;
                Assert.That(after.PendingDeliveries.Single(d => d.ReferenceId == "miss1").NeedsStaffReview, Is.True);
                Assert.That(after.PendingDeliveries.Single(d => d.ReferenceId == "bnd1").NeedsStaffReview, Is.True);
                Assert.That(after.PendingDeliveries.Any(d => d.ReferenceId == "ok1"), Is.False);
            });

            // Uncertain commit halts further claim processing for that account.
            stateStore.Update<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey, s =>
            {
                s!.PendingPayouts.Add(new ItemAuctionPendingPayout { ReferenceId = "pay1", AuctionId = "a4", RecipientLogin = "p1", Currency = "Zen", Amount = 500 });
                s.PendingPayouts.Add(new ItemAuctionPendingPayout { ReferenceId = "pay2", AuctionId = "a5", RecipientLogin = "p1", Currency = "Zen", Amount = 500 });
                return s;
            });
            service.SavePlayerWithOutcome = (_, _) => ValueTask.FromResult(MarketSaveOutcome.Unknown);
            var uncertain = await service.ClaimPendingAsync(p1).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(uncertain.Success, Is.False);
                Assert.That(uncertain.Error, Is.EqualTo("saveUnknown"));
                Assert.That(stateStore.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingPayouts, Has.Exactly(2).Items);
            });
        }
        finally
        {
            await p1.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task PeriodicSettlementTimerRunsEveryFifteenSecondsAndStopsCleanlyAsync()
    {
        var stateStore = new JsonStateStore();
        var world = new PlayerWorld();
        var def = MakeWeaponDef();
        world.Configuration.Items.Add(def);
        var cfg = new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, FileName = HnmoSaveFolder.DefaultStateFileName };
        var service = new ItemAuctionService(stateStore, cfg);

        await using var game = new ServerGame(world, 0, RealmKind.SeasonSix);
        ItemAuctionService.ConfigureForContext(game, service);

        stateStore.Update<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey, _ => new ItemAuctionState
        {
            Auctions =
            [
                new ItemAuctionRecord
                {
                    Id = "tick-1",
                    SellerLogin = "seller",
                    Currency = "Zen",
                    StartingPrice = 100,
                    ItemSnapshot = MarketItemSnapshot.Capture(MakeItem(def, 1)),
                    EndsAtUtc = world.Clock.UtcNow.AddSeconds(10),
                    Status = ItemAuctionStatus.Active,
                },
            ],
        });

        game.ResumePeriodicTasks();
        Assert.That(() => world.Clock.IsWaiting(TimeSpan.FromSeconds(15).TotalMilliseconds), Is.True.After(2000, 10));
        world.Clock.Advance(TimeSpan.FromSeconds(15).TotalMilliseconds);

        Assert.That(() => service.GetPublicListings(includeClosed: true).Single().Status, Is.EqualTo(ItemAuctionStatus.ExpiredNoBids).After(2000, 10));
        game.StopPeriodicTasks();
    }

    [Test]
    public async Task StopBetweenPayoutAndFinalizeDoesNotDoublePayOrDoubleDeliverAsync()
    {
        var stateStore = new JsonStateStore();
        var def = MakeWeaponDef();
        var world = new PlayerWorld();
        world.Configuration.Items.Add(def);
        var cfg = new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, FileName = HnmoSaveFolder.DefaultStateFileName };
        var service = new ItemAuctionService(stateStore, cfg);
        var winner = await EnterPlayerAsync(world, "winner", "Winner", money: 1_000).ConfigureAwait(false);
        try
        {
            var deliveryOp = Guid.CreateVersion7();
            var payoutOp = Guid.CreateVersion7();
            var swordSnap = MarketItemSnapshot.Capture(MakeItem(def, 9, Guid.NewGuid()));
            stateStore.Update<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey, _ => new ItemAuctionState
            {
                PendingDeliveries =
                [
                    new ItemAuctionPendingDelivery { ReferenceId = "d-stop", OperationId = deliveryOp, AuctionId = "a-stop", RecipientLogin = "winner", OriginalHolderLogin = "seller", ItemSnapshot = swordSnap, OriginId = swordSnap.Serial },
                ],
                PendingPayouts =
                [
                    new ItemAuctionPendingPayout { ReferenceId = "p-stop", OperationId = payoutOp, AuctionId = "a-stop", RecipientLogin = "winner", Currency = "Zen", Amount = 5_000, Reason = "outbidRefund" },
                ],
            });

            // 1. Stop right between delivery Save 1 (DB + AssetOperation receipt) and Save 2 (StateStore removal).
            stateStore.ThrowOnUpdatePredicate = next => next.PendingDeliveries.Count == 0;
            Assert.ThrowsAsync<IOException>(async () => await service.ClaimPendingAsync(winner).ConfigureAwait(false));

            // 2. Clear delivery fault, add payout fault -> delivery receipt skips re-delivery; payout Save 1 commits then Save 2 throws!
            stateStore.ThrowOnUpdatePredicate = next => next.PendingPayouts.Count == 0;
            Assert.ThrowsAsync<IOException>(async () => await service.ClaimPendingAsync(winner).ConfigureAwait(false));

            // 3. Clear fault and replay ClaimPendingAsync: BOTH receipts exist, so neither item nor Zen is delivered twice!
            stateStore.ThrowOnUpdatePredicate = null;
            var replay = await service.ClaimPendingAsync(winner).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(replay.ClaimedItems, Is.Zero);
                Assert.That(replay.ClaimedZen, Is.Zero);
                Assert.That(winner.Inventory!.Items, Has.Exactly(1).Items);
                Assert.That(winner.Money, Is.EqualTo(6_000));
                var after = stateStore.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!;
                Assert.That(after.PendingDeliveries, Is.Empty);
                Assert.That(after.PendingPayouts, Is.Empty);
            });
        }
        finally
        {
            await winner.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task StopBetweenPendingCreateAndSellerSaveRecoversCleanlyAsync()
    {
        var stateStore = new JsonStateStore();
        var def = MakeWeaponDef();
        var world = new PlayerWorld();
        world.Configuration.Items.Add(def);
        var cfg = new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, FileName = HnmoSaveFolder.DefaultStateFileName };
        var service = new ItemAuctionService(stateStore, cfg);
        var seller = await EnterPlayerAsync(world, "seller", "Seller", money: 50_000).ConfigureAwait(false);
        try
        {
            // Sub-case A: pending create written, seller NEVER saved -> recovery aborts cleanly.
            var uncommittedOp = Guid.CreateVersion7();
            stateStore.Update<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey, _ => new ItemAuctionState
            {
                PendingCreates =
                [
                    new ItemAuctionPendingCreate { OperationId = uncommittedOp, AuctionId = "uncommitted-1", SellerLogin = "seller", SellerCharacterName = "Seller", Currency = "Zen", StartingPrice = 1_000 },
                ],
            });
            Assert.That(await service.RecoverPendingOperationsAsync(seller).ConfigureAwait(false), Is.EqualTo(1));
            Assert.Multiple(() =>
            {
                var afterAbort = stateStore.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!;
                Assert.That(afterAbort.PendingCreates, Is.Empty);
                Assert.That(afterAbort.Auctions, Is.Empty);
            });

            // Sub-case B: seller committed with receipt, Step 3 finalize failed -> recovery activates auction once.
            var sword = MakeItem(def, 7);
            await seller.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false);
            stateStore.ThrowOnUpdatePredicate = next => next.Auctions.Count > 0;
            var createRes = await service.CreateAuctionAsync(seller, 12, "Zen", 1_000).ConfigureAwait(false);
            Assert.That(createRes.Error, Is.EqualTo("finalizePending"));
            Assert.That(stateStore.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingCreates, Has.Exactly(1).Items);

            stateStore.ThrowOnUpdatePredicate = null;
            Assert.That(await service.RecoverPendingOperationsAsync(seller).ConfigureAwait(false), Is.EqualTo(1));
            Assert.Multiple(() =>
            {
                var afterRecover = stateStore.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!;
                Assert.That(afterRecover.PendingCreates, Is.Empty);
                Assert.That(afterRecover.Auctions, Has.Exactly(1).Items);
                Assert.That(afterRecover.Auctions[0].Status, Is.EqualTo(ItemAuctionStatus.Active));
            });
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task StopBetweenPendingBidAndBidderSaveRecoversCleanlyAsync()
    {
        var stateStore = new JsonStateStore();
        var def = MakeWeaponDef();
        var world = new PlayerWorld();
        world.Configuration.Items.Add(def);
        var cfg = new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, FileName = HnmoSaveFolder.DefaultStateFileName };
        var service = new ItemAuctionService(stateStore, cfg);
        var seller = await EnterPlayerAsync(world, "seller", "Seller", money: 50_000).ConfigureAwait(false);
        var bidder1 = await EnterPlayerAsync(world, "bidder1", "BidderOne", money: 50_000).ConfigureAwait(false);
        var bidder2 = await EnterPlayerAsync(world, "bidder2", "BidderTwo", money: 50_000).ConfigureAwait(false);
        try
        {
            await seller.Inventory!.AddItemAsync(12, MakeItem(def, 9)).ConfigureAwait(false);
            var auctionId = (await service.CreateAuctionAsync(seller, 12, "Zen", 1_000).ConfigureAwait(false)).AuctionId!;
            Assert.That((await service.PlaceBidAsync(bidder1, auctionId, 1_000).ConfigureAwait(false)).Success, Is.True);

            // Sub-case A: pending bid written, bidder NEVER saved -> recovery aborts cleanly.
            stateStore.Update<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey, s =>
            {
                s!.PendingBids.Add(new ItemAuctionPendingBid { OperationId = Guid.CreateVersion7(), AuctionId = auctionId, BidderLogin = "bidder2", BidderCharacterName = "BidderTwo", Currency = "Zen", BidAmount = 2_000 });
                return s;
            });
            Assert.That(await service.RecoverPendingOperationsAsync(bidder2).ConfigureAwait(false), Is.EqualTo(1));
            Assert.Multiple(() =>
            {
                var afterAbort = stateStore.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!;
                Assert.That(afterAbort.PendingBids, Is.Empty);
                Assert.That(afterAbort.Auctions[0].BidCount, Is.EqualTo(1));
                Assert.That(afterAbort.PendingPayouts, Is.Empty);
            });

            // Sub-case B: bidder2 committed with receipt, Step 3 finalize failed -> recovery applies bid once + queues outbid refund once.
            stateStore.ThrowOnUpdatePredicate = next => next.Auctions[0].BidCount == 2;
            var bidRes = await service.PlaceBidAsync(bidder2, auctionId, 2_000).ConfigureAwait(false);
            Assert.That(bidRes.Error, Is.EqualTo("finalizePending"));
            Assert.That(stateStore.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingBids, Has.Exactly(1).Items);

            stateStore.ThrowOnUpdatePredicate = null;
            Assert.That(await service.RecoverPendingOperationsAsync(bidder2).ConfigureAwait(false), Is.EqualTo(1));
            Assert.Multiple(() =>
            {
                var afterRecover = stateStore.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!;
                Assert.That(afterRecover.PendingBids, Is.Empty);
                Assert.That(afterRecover.Auctions[0].BidCount, Is.EqualTo(2));
                Assert.That(afterRecover.Auctions[0].CurrentBid, Is.EqualTo(2_000));
                Assert.That(afterRecover.PendingPayouts, Has.Exactly(1).Items);
                Assert.That(afterRecover.PendingPayouts[0].RecipientLogin, Is.EqualTo("bidder1"));
                Assert.That(afterRecover.PendingPayouts[0].Amount, Is.EqualTo(1_000));
            });
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
            await bidder1.DisposeAsync().ConfigureAwait(false);
            await bidder2.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task PublicListingsNeverExposeAccountLoginsAndCoinPayoutFailureAndPriceCapWorkAsync()
    {
        var stateStore = new JsonStateStore();
        var def = MakeWeaponDef();
        var world = new PlayerWorld();
        world.Configuration.Items.Add(def);
        var cfg = new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, ShowSellerName = false, FileName = HnmoSaveFolder.DefaultStateFileName };
        var service = new ItemAuctionService(stateStore, cfg);
        var seller = await EnterPlayerAsync(world, "secretSellerLogin", "SellerChar", money: 50_000, wCoinC: int.MaxValue).ConfigureAwait(false);
        var bidder = await EnterPlayerAsync(world, "secretBidderLogin", "BidderChar", money: 50_000).ConfigureAwait(false);
        try
        {
            var sword = MakeItem(def, 6);
            await seller.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false);

            // Starting price above currency cap is refused with zero item/fee taken.
            Assert.That((await service.CreateAuctionAsync(seller, 12, "Zen", 2_000_000_001L).ConfigureAwait(false)).Error, Is.EqualTo("priceTooHigh"));
            Assert.That((await service.CreateAuctionAsync(seller, 12, "WCoinC", (long)int.MaxValue + 1).ConfigureAwait(false)).Error, Is.EqualTo("priceTooHigh"));
            Assert.Multiple(() =>
            {
                Assert.That(seller.Inventory.GetItem(12), Is.SameAs(sword));
                Assert.That(seller.Money, Is.EqualTo(50_000));
            });

            var auctionId = (await service.CreateAuctionAsync(seller, 12, "Zen", 1_000).ConfigureAwait(false)).AuctionId!;
            Assert.That((await service.PlaceBidAsync(bidder, auctionId, 1_000).ConfigureAwait(false)).Success, Is.True);

            // ShowSellerName = false -> hides logins AND character names for both seller and bidder.
            var hidden = service.GetPublicListings()[0];
            Assert.Multiple(() =>
            {
                Assert.That(hidden.SellerLogin, Is.Empty);
                Assert.That(hidden.HighestBidderLogin, Is.Empty);
                Assert.That(hidden.SellerCharacterName, Is.Empty);
                Assert.That(hidden.HighestBidderCharacterName, Is.Empty);
            });

            // ShowSellerName = true -> shows character names, STILL hides both account logins.
            cfg.ShowSellerName = true;
            var shown = service.GetPublicListings()[0];
            Assert.Multiple(() =>
            {
                Assert.That(shown.SellerLogin, Is.Empty);
                Assert.That(shown.HighestBidderLogin, Is.Empty);
                Assert.That(shown.SellerCharacterName, Is.EqualTo("SellerChar"));
                Assert.That(shown.HighestBidderCharacterName, Is.EqualTo("BidderChar"));
            });

            // Coin payout failure (int.MaxValue overflow) emits EN/VI notice and retains pending payout.
            stateStore.Update<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey, s =>
            {
                s!.PendingPayouts.Add(new ItemAuctionPendingPayout { ReferenceId = "coin-overflow", OperationId = Guid.CreateVersion7(), AuctionId = auctionId, RecipientLogin = "secretSellerLogin", Currency = "WCoinC", Amount = 500 });
                return s;
            });

            var sellerViews = (PlayerViews)seller.ViewPlugIns;
            PlayerMessage.Culture = CultureInfo.InvariantCulture;
            sellerViews.TakeLog();
            _ = await service.ClaimPendingAsync(seller).ConfigureAwait(false);
            Assert.That(sellerViews.TakeLog().Any(x => x.Contains(ItemAuctionService.CoinPayoutFailedMessageEn, StringComparison.Ordinal)), Is.True);

            PlayerMessage.Culture = CultureInfo.GetCultureInfo("vi-VN");
            sellerViews.TakeLog();
            _ = await service.ClaimPendingAsync(seller).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(sellerViews.TakeLog().Any(x => x.Contains(ItemAuctionService.CoinPayoutFailedMessageVi, StringComparison.Ordinal)), Is.True);
                Assert.That(stateStore.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.PendingPayouts.Any(p => p.ReferenceId == "coin-overflow"), Is.True);
            });
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
            await bidder.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static Model.ItemDefinition MakeWeaponDef()
        => new() { Id = Guid.NewGuid(), Group = 0, Number = 14, Width = 1, Height = 1, Name = "Dragon Sword", Durability = 50, IsTradable = true };

    private static Item MakeItem(Model.ItemDefinition def, byte level, Guid? serial = null)
    {
        var item = ModelBuilder.Item(def);
        item.Level = level;
        item.Serial = serial;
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
        Assert.That(player.Money, Is.EqualTo(money));

        world.Players.Add(player);
        return player;
    }

    private sealed class CapturingLogger : ILogger
    {
        public int WarningCount { get; private set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                this.WarningCount++;
            }
        }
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
