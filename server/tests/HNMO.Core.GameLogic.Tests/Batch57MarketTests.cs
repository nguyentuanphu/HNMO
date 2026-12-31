// <copyright file="Batch57MarketTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Covers every row of the Item Market stop/recovery table, closing mode, and season coin-shop guards.</summary>
[TestFixture]
internal sealed class Batch57MarketTests
{
    [Test]
    public async Task Row01_ListingRefusedBeforeItemOrFeeChangesAsync()
    {
        var (world, store, market, def) = CreateMarket(listingFee: 100);
        var (seller, views) = await EnterPlayerAsync(world, "seller", zen: 50).ConfigureAwait(false);
        await AddBagItemAsync(seller, def, 12).ConfigureAwait(false);

        var (ok, err) = await market.CreateListingAtSlotAsync(seller, 12, "Zen", 500).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(err, Is.EqualTo("notEnoughZen"));
            Assert.That(seller.Money, Is.EqualTo(50));
            Assert.That(seller.Inventory!.GetItem(12), Is.Not.Null);
            Assert.That(ReadState(store, market).Listings, Is.Empty);
        });
        _ = views.TakeLog();
        await seller.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Row02_ListingUnknownOutcomeFreezesPendingSaveWithoutRollbackAsync()
    {
        var (world, store, market, def) = CreateMarket(listingFee: 100);
        market.SavePlayerWithOutcome = (_, _) => ValueTask.FromResult(MarketSaveOutcome.Unknown);
        var (seller, views) = await EnterPlayerAsync(world, "seller", zen: 500).ConfigureAwait(false);
        await AddBagItemAsync(seller, def, 12).ConfigureAwait(false);
        views.TakeLog();

        var (ok, err) = await market.CreateListingAtSlotAsync(seller, 12, "Zen", 1000).ConfigureAwait(false);
        var state = ReadState(store, market);
        var log = views.TakeLog();

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(err, Is.EqualTo("listingPending"));
            Assert.That(seller.Inventory!.GetItem(12), Is.Null);
            Assert.That(seller.Money, Is.EqualTo(400));
            Assert.That(state.Listings, Has.Count.EqualTo(1));
            Assert.That(state.Listings[0].Status, Is.EqualTo(MarketListingStatus.PendingSave));
            Assert.That(log.Any(x => x.Contains("pending confirmation", StringComparison.OrdinalIgnoreCase)), Is.True);
        });
        await seller.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Row03_ListingDefinitiveFailureRestoresBagRefundsFeeAndRemovesListingAsync()
    {
        var (world, store, market, def) = CreateMarket(listingFee: 100);
        market.SavePlayerWithOutcome = (_, _) => ValueTask.FromResult(MarketSaveOutcome.DefinitiveFailure);
        var (seller, _) = await EnterPlayerAsync(world, "seller", zen: 500).ConfigureAwait(false);
        await AddBagItemAsync(seller, def, 12).ConfigureAwait(false);

        var (ok, err) = await market.CreateListingAtSlotAsync(seller, 12, "Zen", 1000).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(err, Is.EqualTo("saveFailed"));
            Assert.That(seller.Inventory!.GetItem(12), Is.Not.Null);
            Assert.That(seller.Money, Is.EqualTo(500));
            Assert.That(ReadState(store, market).Listings, Is.Empty);
        });
        await seller.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Row04_PendingPurchaseWithoutPaymentReceiptRestoresListingToActiveAsync()
    {
        var (world, store, market, def) = CreateMarket();
        var listing = SeedListing(store, market, world.Clock.UtcNow, "seller", def, "Zen", 500, status: MarketListingStatus.PendingPurchase, pendingRef: "p-ref-4");
        store.Update<MarketPlugIn.MarketState>(market.Configuration!.FileName, MarketPlugIn.SectionKey, s =>
        {
            var state = s ?? new MarketPlugIn.MarketState();
            state.PendingPurchases.Add(new MarketPendingPurchase { ReferenceId = "p-ref-4", ListingId = listing.Id, BuyerLogin = "buyer", SellerLogin = "seller", Currency = "Zen", Price = 500, NetPayout = 500, PaymentDispatched = false, CreatedAtUtc = world.Clock.UtcNow });
            return state;
        });

        // While reserved, listing is hidden from other buyers.
        var (other, otherInner) = await EnterPlayerAsync(world, "other", zen: 1000).ConfigureAwait(false);
        var capture = new MarketViewCapture(otherInner);
        await using var capturedOther = new Player(world, capture) { Account = other.Account };
        await market.SendStateAsync(capturedOther).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(capture.LastJson))
        {
            Assert.That(doc.RootElement.GetProperty("listings").GetArrayLength(), Is.Zero);
        }

        // Recovery proves no buyer payment receipt exists -> returns listing to Active.
        market.LookupReceiptAsync = _ => ValueTask.FromResult(MarketReceiptStatus.Absent);
        var settled = await market.RecoverPendingPurchasesAsync(world.Clock.UtcNow).ConfigureAwait(false);
        var after = ReadState(store, market);
        Assert.Multiple(() =>
        {
            Assert.That(settled, Is.EqualTo(1));
            Assert.That(after.PendingPurchases, Is.Empty);
            Assert.That(after.Listings, Has.Count.EqualTo(1));
            Assert.That(after.Listings[0].Status, Is.EqualTo(MarketListingStatus.Active));
        });
        await other.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Row05_BuyUnknownPaymentStaysFrozenUntilReceiptProofSettlesItAsync()
    {
        var (world, store, market, def) = CreateMarket();
        var listing = SeedListing(store, market, world.Clock.UtcNow, "seller", def, "Zen", 500);
        market.SavePlayerWithOutcome = (_, _) => ValueTask.FromResult(MarketSaveOutcome.Unknown);

        var (buyer, views) = await EnterPlayerAsync(world, "buyer", zen: 1000).ConfigureAwait(false);
        views.TakeLog();

        var (ok, err) = await market.BuyListingAsync(buyer, listing.Id).ConfigureAwait(false);
        var frozen = ReadState(store, market);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(err, Is.EqualTo("paymentPending"));
            Assert.That(frozen.PendingPurchases, Has.Count.EqualTo(1));
            Assert.That(frozen.Listings[0].Status, Is.EqualTo(MarketListingStatus.PendingPurchase));
            Assert.That(views.TakeLog().Any(x => x.Contains("Payment pending", StringComparison.OrdinalIgnoreCase)), Is.True);
        });

        // Still unknown -> stays frozen.
        market.LookupReceiptAsync = _ => ValueTask.FromResult(MarketReceiptStatus.Unknown);
        Assert.That(await market.RecoverPendingPurchasesAsync(world.Clock.UtcNow).ConfigureAwait(false), Is.Zero);
        Assert.That(ReadState(store, market).PendingPurchases, Has.Count.EqualTo(1));

        // Confirmed after 1-minute re-check -> finalizes sale, queues buyer delivery + seller payout.
        market.LookupReceiptAsync = _ => ValueTask.FromResult(MarketReceiptStatus.Confirmed);
        Assert.That(await market.RecoverPendingPurchasesAsync(world.Clock.UtcNow.AddMinutes(1)).ConfigureAwait(false), Is.EqualTo(1));
        var settled = ReadState(store, market);
        Assert.Multiple(() =>
        {
            Assert.That(settled.PendingPurchases, Is.Empty);
            Assert.That(settled.Listings, Is.Empty);
            Assert.That(settled.PendingDeliveries.Single().RecipientLogin, Is.EqualTo("buyer"));
            Assert.That(settled.PendingZenByAccount["seller"], Is.EqualTo(500));
        });
        await buyer.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Row06_ItemBoundWhileListedReturnsToSellerWithoutChargingBuyerAsync()
    {
        var (world, store, market, def) = CreateMarket();
        var listing = SeedListing(store, market, world.Clock.UtcNow, "seller", def, "Zen", 500);
        market.IsListingBoundCheck = _ => true;
        var (buyer, _) = await EnterPlayerAsync(world, "buyer", zen: 1000).ConfigureAwait(false);

        var (ok, err) = await market.BuyListingAsync(buyer, listing.Id).ConfigureAwait(false);
        var state = ReadState(store, market);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(err, Is.EqualTo("boundItem"));
            Assert.That(buyer.Money, Is.EqualTo(1000));
            Assert.That(state.Listings, Is.Empty);
            Assert.That(state.PendingPurchases, Is.Empty);
            Assert.That(state.PendingDeliveries.Single().RecipientLogin, Is.EqualTo("seller"));
            Assert.That(state.PendingDeliveries.Single().Source, Is.EqualTo("bound"));
        });
        await buyer.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Row07_BuyerPaidWithFullBagQueuesPendingDeliveryAsync()
    {
        var (world, store, market, def) = CreateMarket();
        var listing = SeedListing(store, market, world.Clock.UtcNow, "seller", def, "Zen", 500);
        var (buyer, _) = await EnterPlayerAsync(world, "buyer", zen: 1000).ConfigureAwait(false);
        await FillBagAsync(buyer, def).ConfigureAwait(false);

        var (ok, err) = await market.BuyListingAsync(buyer, listing.Id).ConfigureAwait(false);
        var state = ReadState(store, market);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True, err);
            Assert.That(buyer.Money, Is.EqualTo(500));
            Assert.That(state.Listings, Is.Empty);
            Assert.That(state.PendingDeliveries, Has.Count.EqualTo(1));
            Assert.That(state.PendingDeliveries[0].RecipientLogin, Is.EqualTo("buyer"));
            Assert.That(state.PendingDeliveries[0].Source, Is.EqualTo("purchase"));
            Assert.That(state.PendingZenByAccount["seller"], Is.EqualTo(500));
        });
        await buyer.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Row08_SellerCoinPayoutFailureStaysQueuedAndRetriesIdempotentlyAsync()
    {
        var (world, store, market, def) = CreateMarket();
        var listing = SeedListing(store, market, world.Clock.UtcNow, "seller", def, "WCoinC", 250);
        var grants = 0;
        var shouldSucceed = false;
        market.GrantCoinsAsync = (_, _, _, _) =>
        {
            if (!shouldSucceed)
            {
                return ValueTask.FromResult(MarketSaveOutcome.DefinitiveFailure);
            }

            grants++;
            return ValueTask.FromResult(MarketSaveOutcome.Saved);
        };

        var (buyer, _) = await EnterPlayerAsync(world, "buyer", wCoinC: 500).ConfigureAwait(false);
        var (ok, err) = await market.BuyListingAsync(buyer, listing.Id).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True, err);
            Assert.That(buyer.Account!.WCoinC, Is.EqualTo(250));
            Assert.That(buyer.Inventory!.Items, Has.Count.EqualTo(1));
            Assert.That(ReadState(store, market).PendingCoinPayouts.Single().Granted, Is.False);
            Assert.That(ReadState(store, market).PendingCoinsByAccount["seller"].WCoinC, Is.EqualTo(250));
        });

        shouldSucceed = true;
        Assert.That(await market.RetryPendingCoinPayoutsAsync(world.Clock.UtcNow.AddSeconds(30)).ConfigureAwait(false), Is.Zero);
        Assert.That(await market.RetryPendingCoinPayoutsAsync(world.Clock.UtcNow.AddMinutes(1)).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await market.RetryPendingCoinPayoutsAsync(world.Clock.UtcNow.AddMinutes(10)).ConfigureAwait(false), Is.Zero);
        Assert.Multiple(() =>
        {
            Assert.That(grants, Is.EqualTo(1));
            Assert.That(ReadState(store, market).PendingCoinPayouts.Single().Granted, Is.True);
            Assert.That(ReadState(store, market).PendingCoinsByAccount.ContainsKey("seller"), Is.False);
        });
        await buyer.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Row09_CancelWithFullBagAndExpireQueueHeldItemToSellerAsync()
    {
        var (world, store, market, def) = CreateMarket();
        var active = SeedListing(store, market, world.Clock.UtcNow, "seller", def, "Zen", 500);
        var expired = SeedListing(store, market, world.Clock.UtcNow.AddHours(-5), "seller", def, "Zen", 500, expiresInHours: -1);

        Assert.That(market.ExpireListings(world.Clock.UtcNow), Is.EqualTo(1));
        var (seller, _) = await EnterPlayerAsync(world, "seller").ConfigureAwait(false);
        await FillBagAsync(seller, def).ConfigureAwait(false);

        var (ok, err) = await market.CancelListingAsync(seller, active.Id).ConfigureAwait(false);
        var state = ReadState(store, market);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True, err);
            Assert.That(state.Listings, Is.Empty);
            Assert.That(state.PendingDeliveries.Select(d => (d.ListingId, d.Source)), Is.EquivalentTo(new[] { (expired.Id, "expire"), (active.Id, "cancel") }));
        });
        await seller.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Row10_ClaimDeliveryHandlesGiveAttemptAndMissingHoldingItemWithoutDuplicatingAsync()
    {
        var (world, store, market, def) = CreateMarket();
        store.Update<MarketPlugIn.MarketState>(market.Configuration!.FileName, MarketPlugIn.SectionKey, s =>
        {
            var state = s ?? new MarketPlugIn.MarketState();
            state.PendingDeliveries.Add(new MarketPendingDelivery { ReferenceId = "d-attempt", RecipientLogin = "buyer", Source = "purchase", Group = def.Group, Number = def.Number, GiveAttempted = true });
            state.PendingDeliveries.Add(new MarketPendingDelivery { ReferenceId = "d-noattempt", RecipientLogin = "buyer", Source = "purchase", Group = def.Group, Number = def.Number, GiveAttempted = false });
            return state;
        });

        market.HoldingItemExistsCheck = _ => false;
        var (buyer, _) = await EnterPlayerAsync(world, "buyer").ConfigureAwait(false);

        var (_, delivered, _, _) = await market.ClaimDeliveriesAsync(buyer).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(delivered, Is.Zero);
            Assert.That(buyer.Inventory!.Items, Is.Empty);
            Assert.That(ReadState(store, market).PendingDeliveries, Is.Empty);
            Assert.That(world.Logger.Errors, Has.Count.EqualTo(1));
        });
        world.Logger.Errors.Clear();
        await buyer.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Row11_BoundItemDuringDeliveryFreezesPurchasedRedirectsOtherAndContinuesAsync()
    {
        var (world, store, market, def) = CreateMarket();
        store.Update<MarketPlugIn.MarketState>(market.Configuration!.FileName, MarketPlugIn.SectionKey, s =>
        {
            var state = s ?? new MarketPlugIn.MarketState();
            state.PendingDeliveries.Add(new MarketPendingDelivery { ReferenceId = "d-purchased-bound", RecipientLogin = "buyer", OriginalHolderLogin = "seller", Source = "purchase", Group = def.Group, Number = def.Number });
            state.PendingDeliveries.Add(new MarketPendingDelivery { ReferenceId = "d-other-redirect", RecipientLogin = "buyer", OriginalHolderLogin = "origin", Source = "cancel", Group = def.Group, Number = def.Number });
            state.PendingDeliveries.Add(new MarketPendingDelivery { ReferenceId = "d-other-noholder", RecipientLogin = "buyer", OriginalHolderLogin = null, Source = "expire", Group = def.Group, Number = def.Number });
            state.PendingDeliveries.Add(new MarketPendingDelivery { ReferenceId = "d-ok", RecipientLogin = "buyer", OriginalHolderLogin = "seller", Source = "purchase", Group = def.Group, Number = def.Number });
            return state;
        });

        market.IsItemBoundCheck = d => d.ReferenceId != "d-ok";
        var (buyer, views) = await EnterPlayerAsync(world, "buyer").ConfigureAwait(false);
        views.TakeLog();

        var (ok, delivered, frozen, _) = await market.ClaimDeliveriesAsync(buyer).ConfigureAwait(false);
        var state = ReadState(store, market);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(delivered, Is.EqualTo(1));
            Assert.That(frozen, Is.EqualTo(3));
            Assert.That(buyer.Inventory!.Items, Has.Count.EqualTo(1));
            Assert.That(state.PendingDeliveries.Single(d => d.ReferenceId == "d-purchased-bound").BoundFrozen, Is.True);
            Assert.That(state.PendingDeliveries.Single(d => d.ReferenceId == "d-other-redirect").RecipientLogin, Is.EqualTo("origin"));
            Assert.That(state.BoundHolds.Single().ReferenceId, Is.EqualTo("d-other-noholder"));
            Assert.That(views.TakeLog().Any(x => x.Contains("frozen for host settlement", StringComparison.OrdinalIgnoreCase)), Is.True);
        });
        await buyer.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Row12_ZenClaimWithClaimingMarkResolvesStrictlyFromReceiptAsync()
    {
        var (world, store, market, _) = CreateMarket();
        store.Update<MarketPlugIn.MarketState>(market.Configuration!.FileName, MarketPlugIn.SectionKey, s =>
        {
            var state = s ?? new MarketPlugIn.MarketState();
            state.PendingZenClaims.Add(new MarketPendingZenClaim { ReferenceId = "z-confirmed", AccountLogin = "u1", Amount = 100, Claiming = true });
            state.PendingZenClaims.Add(new MarketPendingZenClaim { ReferenceId = "z-absent", AccountLogin = "u2", Amount = 200, Claiming = true });
            state.PendingZenClaims.Add(new MarketPendingZenClaim { ReferenceId = "z-unknown", AccountLogin = "u3", Amount = 300, Claiming = true });
            return state;
        });

        market.LookupReceiptAsync = r => ValueTask.FromResult(r switch
        {
            "z-confirmed" => MarketReceiptStatus.Confirmed,
            "z-absent" => MarketReceiptStatus.Absent,
            _ => MarketReceiptStatus.Unknown,
        });

        Assert.That(await market.RecoverPendingZenClaimsAsync().ConfigureAwait(false), Is.EqualTo(2));
        var state = ReadState(store, market);
        Assert.Multiple(() =>
        {
            Assert.That(state.PendingZenClaims.Single(c => c.ReferenceId == "z-confirmed").Paid, Is.True);
            Assert.That(state.PendingZenClaims.Single(c => c.ReferenceId == "z-confirmed").Claiming, Is.False);
            Assert.That(state.PendingZenClaims.Single(c => c.ReferenceId == "z-absent").Claiming, Is.False);
            Assert.That(state.PendingZenByAccount["u2"], Is.EqualTo(200));
            Assert.That(state.PendingZenClaims.Single(c => c.ReferenceId == "z-unknown").Claiming, Is.True);
        });
    }

    [Test]
    public async Task Row13_And_Row14_PayAccessFailureRefundsAndUnknownReconcilesAsync()
    {
        var (world, store, market, _) = CreateMarket(accessFee: 100);
        var (seller, _) = await EnterPlayerAsync(world, "seller", wCoinC: 300).ConfigureAwait(false);

        // Row 13: Definitive failure refunds exact fee and does not grant access.
        market.SavePlayerWithOutcome = (_, _) => ValueTask.FromResult(MarketSaveOutcome.DefinitiveFailure);
        var (failOk, failErr) = await market.PayAccessAsync(seller, isBuyer: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(failOk, Is.False);
            Assert.That(failErr, Is.EqualTo("saveFailed"));
            Assert.That(seller.Account!.WCoinC, Is.EqualTo(300));
            Assert.That(ReadState(store, market).SellerAccessPaid, Is.Empty);
        });

        // Row 14: Unknown outcome does not refund or double-grant; relog reconciles against saved receipt.
        market.SavePlayerWithOutcome = (_, _) => ValueTask.FromResult(MarketSaveOutcome.Unknown);
        var (unkOk, unkErr) = await market.PayAccessAsync(seller, isBuyer: false).ConfigureAwait(false);
        var pendingRef = ReadState(store, market).PendingAccessRefs.Single();
        Assert.Multiple(() =>
        {
            Assert.That(unkOk, Is.False);
            Assert.That(unkErr, Is.EqualTo("paymentPending"));
            Assert.That(seller.Account!.WCoinC, Is.EqualTo(200));
            Assert.That(ReadState(store, market).SellerAccessPaid, Is.Empty);
        });

        market.LookupReceiptAsync = _ => ValueTask.FromResult(MarketReceiptStatus.Confirmed);
        Assert.That(await market.ReconcileAccessPaymentAsync(seller, pendingRef, isBuyer: false).ConfigureAwait(false), Is.EqualTo(MarketReceiptStatus.Confirmed));
        Assert.Multiple(() =>
        {
            Assert.That(ReadState(store, market).SellerAccessPaid, Does.Contain("seller"));
            Assert.That(ReadState(store, market).PendingAccessRefs, Is.Empty);
        });
        await seller.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task ClosingModeAndCoinFreeSeasonGuardsWorkAsync()
    {
        var noCoinRealm = HNMO.GameLogic.Seasons.SeasonRegistry.All.First(s => !s.SupportsCashShop).RealmKind;
        var coinRealm = HNMO.GameLogic.Seasons.SeasonRegistry.All.First(s => s.SupportsCashShop).RealmKind;
        var (world, store, market, def) = CreateMarket(realm: noCoinRealm, accessFee: 100, buyerAccessFee: 50);
        market.Configuration!.IsClosing = true;
        var listing = SeedListing(store, market, world.Clock.UtcNow, "seller", def, "Zen", 500);
        SeedListing(store, market, world.Clock.UtcNow, "seller", def, "WCoinC", 250);
        var (seller, innerViews) = await EnterPlayerAsync(world, "seller", zen: 1000).ConfigureAwait(false);
        await AddBagItemAsync(seller, def, 12).ConfigureAwait(false);

        var listErr = (await market.CreateListingAtSlotAsync(seller, 12, "Zen", 500).ConfigureAwait(false)).Error;
        var buyErr = (await market.BuyListingAsync(seller, listing.Id).ConfigureAwait(false)).Error;
        var accessErr = (await market.PayAccessAsync(seller, isBuyer: false).ConfigureAwait(false)).Error;
        Assert.Multiple(() =>
        {
            Assert.That(listErr, Is.EqualTo("closing"));
            Assert.That(buyErr, Is.EqualTo("closing"));
            Assert.That(accessErr, Is.EqualTo("closing"));
        });

        // Cancel still allowed in closing mode.
        Assert.That((await market.CancelListingAsync(seller, listing.Id).ConfigureAwait(false)).Success, Is.True);

        // Realms without SupportsCashShop hide coin prices/listings and zero-out pending coins in SendStateAsync.
        var capture = new MarketViewCapture(innerViews);
        await using var captured = new Player(world, capture) { Account = seller.Account };
        await market.SendStateAsync(captured).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(capture.LastJson);
        Assert.Multiple(() =>
        {
            Assert.That(HNMO.GameLogic.Seasons.SeasonRegistry.Get(noCoinRealm).SupportsCashShop, Is.False);
            Assert.That(HNMO.GameLogic.Seasons.SeasonRegistry.Get(coinRealm).SupportsCashShop, Is.True);
            Assert.That(doc.RootElement.GetProperty("isClosing").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("listings").GetArrayLength(), Is.Zero);
            Assert.That(doc.RootElement.GetProperty("rules").GetProperty("allowWCoinC").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("rules").GetProperty("accessFee").GetInt32(), Is.Zero);
            Assert.That(doc.RootElement.GetProperty("pendingCoins").GetProperty("wCoinC").GetInt64(), Is.Zero);
        });
        await seller.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task FollowUp_PendingPurchaseRechecksEveryMinuteAndFlagsHostAfterTenMinutesAsync()
    {
        var (world, store, market, def) = CreateMarket();
        var start = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var listing = SeedListing(store, market, start, "seller", def, "Zen", 500, status: MarketListingStatus.PendingPurchase, pendingRef: "p-flag");
        store.Update<MarketPlugIn.MarketState>(market.Configuration!.FileName, MarketPlugIn.SectionKey, s =>
        {
            var state = s ?? new MarketPlugIn.MarketState();
            state.PendingPurchases.Add(new MarketPendingPurchase { ReferenceId = "p-flag", ListingId = listing.Id, BuyerLogin = "buyer", SellerLogin = "seller", Currency = "Zen", Price = 500, NetPayout = 500, PaymentDispatched = true, CreatedAtUtc = start });
            return state;
        });

        var lookups = 0;
        market.LookupReceiptAsync = _ =>
        {
            lookups++;
            return ValueTask.FromResult(MarketReceiptStatus.Unknown);
        };

        Assert.That(await market.RecoverPendingPurchasesAsync(start).ConfigureAwait(false), Is.Zero);
        Assert.That(await market.RecoverPendingPurchasesAsync(start.AddSeconds(59)).ConfigureAwait(false), Is.Zero);
        Assert.That(lookups, Is.EqualTo(1));

        // Time alone (>10 min) never resolves; it re-checks after 1 min and flags host attention.
        Assert.That(await market.RecoverPendingPurchasesAsync(start.AddMinutes(11)).ConfigureAwait(false), Is.Zero);
        Assert.That(lookups, Is.EqualTo(2));

        var hostViews = market.GetOpenPendingPurchasesForHost(start.AddMinutes(11));
        Assert.Multiple(() =>
        {
            Assert.That(hostViews, Has.Count.EqualTo(1));
            Assert.That(hostViews[0].NeedsHostAttention, Is.True);
            Assert.That(hostViews[0].NextCheckAtUtc, Is.EqualTo(start.AddMinutes(12)));
            Assert.That(ReadState(store, market).PendingPurchases, Has.Count.EqualTo(1));
            Assert.That(market.GetOpenPendingPurchasesForHost(start.AddMinutes(10))[0].NeedsHostAttention, Is.False);
        });
    }

    [Test]
    public async Task FollowUp_PendingCoinPayoutUsesGrowingBackoffCappedAtFiveMinutesAndNeverGivesUpAsync()
    {
        var (world, store, market, _) = CreateMarket();
        var start = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        store.Update<MarketPlugIn.MarketState>(market.Configuration!.FileName, MarketPlugIn.SectionKey, s =>
        {
            var state = s ?? new MarketPlugIn.MarketState();
            state.PendingCoinPayouts.Add(new MarketPendingCoinPayout { ReferenceId = "pay-1", SellerLogin = "seller", ListingId = "l1", CoinType = CashShopCoinType.WCoinC, Amount = 100, CreatedAtUtc = start });
            return state;
        });

        Assert.Multiple(() =>
        {
            Assert.That(MarketPlugIn.ComputeCoinPayoutBackoff(1), Is.EqualTo(TimeSpan.FromMinutes(1)));
            Assert.That(MarketPlugIn.ComputeCoinPayoutBackoff(2), Is.EqualTo(TimeSpan.FromMinutes(2)));
            Assert.That(MarketPlugIn.ComputeCoinPayoutBackoff(3), Is.EqualTo(TimeSpan.FromMinutes(4)));
            Assert.That(MarketPlugIn.ComputeCoinPayoutBackoff(4), Is.EqualTo(TimeSpan.FromMinutes(5)));
            Assert.That(MarketPlugIn.ComputeCoinPayoutBackoff(20), Is.EqualTo(TimeSpan.FromMinutes(5)));
        });

        var shouldGrant = false;
        market.GrantCoinsAsync = (_, _, _, _) => ValueTask.FromResult(shouldGrant ? MarketSaveOutcome.Saved : MarketSaveOutcome.DefinitiveFailure);

        var t = start;
        for (var attempt = 1; attempt <= 6; attempt++)
        {
            Assert.That(await market.RetryPendingCoinPayoutsAsync(t).ConfigureAwait(false), Is.Zero);
            var open = market.GetOpenPendingCoinPayouts().Single();
            Assert.That(open.AttemptCount, Is.EqualTo(attempt));
            Assert.That(open.NextRetryAtUtc, Is.EqualTo(t + MarketPlugIn.ComputeCoinPayoutBackoff(attempt)));
            t = open.NextRetryAtUtc!.Value;
        }

        // Still open and succeeds on attempt 7 (never gives up).
        shouldGrant = true;
        Assert.That(await market.RetryPendingCoinPayoutsAsync(t).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(market.GetOpenPendingCoinPayouts(), Is.Empty);
        _ = world;
    }

    [Test]
    public void FollowUp_TrimHistoryRemovesOnlyOldestFinishedEntriesKeepingOpenAndReceipts()
    {
        var state = new MarketPlugIn.MarketState();
        state.AppliedOperationRefs.Add("receipt-1");
        state.PendingPurchases.Add(new MarketPendingPurchase { ReferenceId = "open-purchase" });
        state.History.Add("[open] purchase pending ref=open-purchase");
        for (var i = 0; i < 6; i++)
        {
            state.History.Add($"finished #{i}");
        }

        state.History.Add("[open] payout pending ref=pay-9");

        MarketPlugIn.TrimHistory(state, maxAuditEntries: 4);

        Assert.Multiple(() =>
        {
            Assert.That(state.History, Is.EqualTo(new[]
            {
                "[open] purchase pending ref=open-purchase",
                "finished #4",
                "finished #5",
                "[open] payout pending ref=pay-9",
            }));
            Assert.That(state.AppliedOperationRefs, Does.Contain("receipt-1"));
            Assert.That(state.PendingPurchases, Has.Count.EqualTo(1));
        });
    }

    private static (PlayerWorld World, MemoryStateStore Store, MarketPlugIn Market, Model.ItemDefinition Def) CreateMarket(
        RealmKind realm = RealmKind.SeasonSix,
        long listingFee = 0,
        int accessFee = 0,
        int buyerAccessFee = 0)
    {
        var world = new PlayerWorld { Realm = realm };
        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };
        world.Configuration.Items.Add(def);
        var store = new MemoryStateStore();
        var market = new MarketPlugIn
        {
            Configuration = new MarketConfiguration
            {
                FileName = $"b57-{Guid.NewGuid():N}.json",
                SafeZoneOnly = false,
                ListingZenFee = listingFee,
                AccessFee = accessFee,
                BuyerAccessFee = buyerAccessFee,
                FeePercent = 0,
            },
            StateStore = store,
            SavePlayer = _ => true,
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);
        return (world, store, market, def);
    }

    private static MarketPlugIn.MarketState ReadState(MemoryStateStore store, MarketPlugIn market)
        => store.Read<MarketPlugIn.MarketState>(market.Configuration!.FileName, MarketPlugIn.SectionKey) ?? new MarketPlugIn.MarketState();

    private static MarketPlugIn.MarketListing SeedListing(
        MemoryStateStore store,
        MarketPlugIn market,
        DateTime now,
        string seller,
        Model.ItemDefinition def,
        string currency,
        long price,
        int expiresInHours = 1,
        MarketListingStatus status = MarketListingStatus.Active,
        string? pendingRef = null)
    {
        var listing = new MarketPlugIn.MarketListing
        {
            Id = Guid.NewGuid().ToString("N")[..10],
            SellerLogin = seller,
            SellerName = seller,
            Currency = currency,
            Price = price,
            ListedAtUtc = now,
            ExpiresAtUtc = now.AddHours(expiresInHours),
            Group = def.Group,
            Number = def.Number,
            Level = 0,
            Status = status,
            PendingPurchaseRef = pendingRef,
        };
        store.Update<MarketPlugIn.MarketState>(market.Configuration!.FileName, MarketPlugIn.SectionKey, s =>
        {
            var state = s ?? new MarketPlugIn.MarketState();
            state.Listings.Add(listing);
            return state;
        });
        return listing;
    }

    private static async Task<(Player Player, PlayerViews Views)> EnterPlayerAsync(PlayerWorld world, string login, int zen = 0, int wCoinC = 0)
    {
        var (player, views) = await world.EnterAsync().ConfigureAwait(false);
        player.Account!.LoginName = login;
        player.Account.WCoinC = wCoinC;
        if (zen > 0)
        {
            player.TryAddMoney(zen);
        }

        views.TakeLog();
        return (player, views);
    }

    private static async Task AddBagItemAsync(Player player, Model.ItemDefinition def, byte slot)
    {
        var item = ModelBuilder.Item(def);
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
    }

    private static async Task FillBagAsync(Player player, Model.ItemDefinition def)
    {
        for (byte slot = 12; slot < 76; slot++)
        {
            var item = ModelBuilder.Item(def);
            _ = await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false);
        }
    }

    private sealed class MarketViewCapture(PlayerViews inner) : ICustomPlugInContainer<IViewPlugIn>, IHnmoMarketViewPlugIn
    {
        public string LastJson { get; private set; } = string.Empty;

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowMarketAsync(string json, bool requested)
        {
            this.LastJson = json;
            return default;
        }
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue($"{fileName}::{sectionKey}", out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var next = mutator(this.Read<T>(fileName, sectionKey));
            this._data[$"{fileName}::{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
