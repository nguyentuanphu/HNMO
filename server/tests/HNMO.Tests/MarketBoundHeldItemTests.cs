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

    /// <summary>
    /// K3 round 8: a paid purchase whose item is found bound at the claim, with the Zen payout still waiting, is frozen
    /// with that payout for an admin (code <c>BoundAfterSale</c>): nothing is refunded or undone automatically. The admin
    /// returns the item to the seller; the payout then can't be released to them too.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APaidPurchaseFoundBoundIsAlwaysFrozenAsync()
    {
        var (market, seller, buyer) = await this.CreateAsync().ConfigureAwait(false);
        var item = NewItem();
        Assert.That(await seller.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false), Is.True);
        var held = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, item).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var sellerId = HNMO.Persistence.ObjectExtensions.GetId(seller.Account!);
        market.GetEngine().Store.Mutate(d =>
        {
            d.PendingDeliveries.Add(new MarketPendingDelivery { Id = "buy:L1", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { StorageId = held!.Id, HeldByAccountId = sellerId, HeldByLogin = "k3-seller", Serial = item.Serial }, Reason = "Purchased", CreatedAtUtc = DateTime.UtcNow, ListingId = "L1", PaidCurrency = MarketCurrency.Zen, PaidAmount = 1_000, SellerLogin = "k3-seller" });
            d.PendingZen.Add(new MarketPendingZen { Id = "zen:L1", SellerLogin = "k3-seller", NetZen = 900, ListingId = "L1", CreatedAtUtc = DateTime.UtcNow });
            return (true, true);
        });
        Bind(item);

        await market.ClaimAsync(buyer).ConfigureAwait(false);
        await market.ClaimAsync(buyer).ConfigureAwait(false);

        Assert.That(buyer.Money, Is.Zero, "nothing is refunded automatically");
        Assert.That(market.GetEngine().PeekZenPayouts("k3-buyer"), Is.Empty);
        Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, item)), Is.False);
        Assert.That(market.GetEngine().PeekDeliveries("k3-buyer"), Is.Empty);
        Assert.That(market.GetEngine().PeekZenPayouts("k3-seller"), Is.Empty, "the seller's payout is frozen");
        var alert = market.GetEngine().PeekBoundAlerts().Single();
        Assert.That((alert.ReasonCode, alert.PayoutClaimedBy, alert.FrozenPayout?.NetZen), Is.EqualTo(("BoundAfterSale", string.Empty, (int?)900)));

        await market.ClaimAsync(seller).ConfigureAwait(false);
        Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.False, "the frozen item isn't claimable");
        Assert.That(seller.Money, Is.Zero, "the frozen payout isn't claimable");

        Assert.That(market.GetEngine().ReturnBoundAlertItem(alert.Id, "k3-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
        Assert.That(market.GetEngine().ReleaseBoundAlertPayout(alert.Id), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.WouldGetBoth), "never both");
        await market.ClaimAsync(seller).ConfigureAwait(false);
        Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.True, "the item went back by the admin");
        Assert.That(seller.Money, Is.Zero);
    }

    /// <summary>
    /// K3 (SF3): a delivery of a bound held item with no holder recorded is set aside: the recipient's other deliveries
    /// are given, and an admin gives it back to the account which held it. Held items found gone count as given (N2).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AStuckBoundDeliveryBlocksNothingAndAnAdminReturnsItAsync()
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
            d.PendingDeliveries.Add(new MarketPendingDelivery { Id = "d-gone", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { StorageId = Guid.NewGuid(), HeldByAccountId = sellerId }, Reason = "Canceled", CreatedAtUtc = DateTime.UtcNow });
            d.PendingDeliveries.Add(new MarketPendingDelivery { Id = "d-bound", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { StorageId = boundHeld!.Id, HeldByAccountId = sellerId }, Reason = "Canceled", CreatedAtUtc = DateTime.UtcNow });
            d.PendingDeliveries.Add(new MarketPendingDelivery { Id = "d-free", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { StorageId = freeHeld!.Id, HeldByAccountId = sellerId }, Reason = "Canceled", CreatedAtUtc = DateTime.UtcNow });
            return (true, true);
        });

        await market.ClaimAsync(buyer).ConfigureAwait(false);

        Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, freeItem)), Is.True, "the other deliveries are given");
        Assert.That(market.GetEngine().PeekDeliveries("k3-buyer"), Is.Empty, "nothing is left blocking");
        var stuck = market.GetEngine().PeekStuckDeliveries();
        Assert.That(stuck.Select(s => s.Id), Is.EqualTo(new[] { "d-bound" }));

        Assert.That(market.GetEngine().ReturnStuckDelivery("d-bound", "k3-seller"), Is.True);
        await market.ClaimAsync(seller).ConfigureAwait(false);
        Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, boundItem)), Is.True);
    }

    /// <summary>
    /// K3 round 5 (MF-B): a paid purchase found bound which the market can't undo whole is frozen with nothing refunded:
    /// a coin price (paid to the seller at the buy) or a Zen payout the seller claimed already. The item stays held, the
    /// buyer gets neither Zen nor coins; the seller has the payout, so the item goes back only after the admin settled the alert.
    /// </summary>
    /// <param name="currency">The price's currency.</param>
    /// <param name="code">The alert code expected.</param>
    /// <returns>A task.</returns>
    [TestCase(MarketCurrency.WCoinC, "CoinPrice")]
    [TestCase(MarketCurrency.Zen, "PayoutClaimed")]
    public async Task APaidPurchaseWhichCantBeUndoneIsFrozenWithNoRefundAsync(MarketCurrency currency, string code)
    {
        var (market, seller, buyer) = await this.CreateAsync().ConfigureAwait(false);
        var item = NewItem();
        Assert.That(await seller.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false), Is.True);
        var held = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, item).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var sellerId = HNMO.Persistence.ObjectExtensions.GetId(seller.Account!);
        market.GetEngine().Store.Mutate(d =>
        {
            // No zen:L1 payout: a coin price was paid to the seller at the buy, and a Zen one was claimed.
            d.PendingDeliveries.Add(new MarketPendingDelivery { Id = "buy:L1", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { StorageId = held!.Id, HeldByAccountId = sellerId, HeldByLogin = "k3-seller", Serial = item.Serial }, Reason = "Purchased", CreatedAtUtc = DateTime.UtcNow, ListingId = "L1", PaidCurrency = currency, PaidAmount = 1_000, SellerLogin = "k3-seller" });
            return (true, true);
        });
        Bind(item);

        await market.ClaimAsync(buyer).ConfigureAwait(false);
        await market.ClaimAsync(buyer).ConfigureAwait(false);

        Assert.That(buyer.Money, Is.Zero, "no Zen is refunded");
        Assert.That(HNMO.GameLogic.CashShop.CashShopCoinExtensions.GetCashShopCoins(buyer.Account!, HNMO.DataModel.Configuration.CashShopCoinType.WCoinC), Is.Zero, "no coins are refunded");
        Assert.That(market.GetEngine().PeekZenPayouts("k3-buyer"), Is.Empty);
        Assert.That(market.GetEngine().PeekDeliveries("k3-buyer"), Is.Empty, "nothing is left blocking the buyer");
        Assert.That(market.GetEngine().PeekDeliveries("k3-seller"), Is.Empty, "the item doesn't go back on its own");
        var alert = market.GetEngine().PeekBoundAlerts().Single();
        Assert.That((alert.ReasonCode, alert.BuyerLogin, alert.SellerLogin, alert.Currency, alert.Amount), Is.EqualTo((code, "k3-buyer", "k3-seller", (MarketCurrency?)currency, 1_000L)));
        var stillHeld = await HNMO.GameLogic.PlugIns.HeldItems.ReadHeldAsync(buyer.PersistenceContext, held!.Id).ConfigureAwait(false);
        Assert.That(stillHeld.Held, Is.True, "the item stays held");

        Assert.That(market.GetEngine().ReturnBoundAlertItem(alert.Id, "k3-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.ClaimedByThem), "the seller has the payout: not both while the alert is open");
        Assert.That(market.GetEngine().SettleBoundAlert(alert.Id, "admin1", DateTime.UtcNow), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
        Assert.That(market.GetEngine().ReturnBoundAlertItem(alert.Id, "k3-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
        await market.ClaimAsync(seller).ConfigureAwait(false);
        Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.True, "an admin gave it back");
        Assert.That(seller.Money, Is.Zero);
    }

    /// <summary>
    /// K3 round 5 (N-b/N-c): a purchase whose payment isn't found is frozen with the seller's unclaimed payout: the
    /// alert names the buyer, an admin releases the payout and then can't also give the item back to the seller, and
    /// marks the alert settled once.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFrozenSaleGivesTheSellerTheItemOrThePayoutNeverBothAsync()
    {
        var (market, seller, buyer) = await this.CreateAsync().ConfigureAwait(false);
        var item = NewItem();
        Assert.That(await seller.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false), Is.True);
        var held = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, item).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var sellerId = HNMO.Persistence.ObjectExtensions.GetId(seller.Account!);
        market.GetEngine().Store.Mutate(d =>
        {
            d.PendingDeliveries.Add(new MarketPendingDelivery { Id = "buy:L2", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { StorageId = held!.Id, HeldByAccountId = sellerId, HeldByLogin = "k3-seller", Serial = item.Serial }, Reason = "Purchased", CreatedAtUtc = DateTime.UtcNow, ListingId = "L2" });
            d.PendingZen.Add(new MarketPendingZen { Id = "zen:L2", SellerLogin = "k3-seller", NetZen = 900, ListingId = "L2", CreatedAtUtc = DateTime.UtcNow });
            return (true, true);
        });
        Bind(item);

        await market.ClaimAsync(buyer).ConfigureAwait(false);

        Assert.That(buyer.Money, Is.Zero);
        Assert.That(market.GetEngine().PeekZenPayouts("k3-seller"), Is.Empty, "the payout is frozen");
        var alert = market.GetEngine().PeekBoundAlerts().Single();
        Assert.That((alert.ReasonCode, alert.BuyerLogin), Is.EqualTo(("NoPaymentFound", "k3-buyer")));
        Assert.That(alert.FrozenPayout?.NetZen, Is.EqualTo(900));

        Assert.That(market.GetEngine().ReleaseBoundAlertPayout(alert.Id), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
        Assert.That(market.GetEngine().ReleaseBoundAlertPayout(alert.Id), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.AlreadyDone), "released once");
        Assert.That(market.GetEngine().ReturnBoundAlertItem(alert.Id, "k3-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.WouldGetBoth), "the seller never gets both");
        Assert.That(market.GetEngine().SettleBoundAlert(alert.Id, "admin1", DateTime.UtcNow), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
        Assert.That(market.GetEngine().SettleBoundAlert(alert.Id, "admin1", DateTime.UtcNow), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.AlreadyDone), "settled once");
        Assert.That(market.GetEngine().PeekBoundAlerts().Single().SettledBy, Is.EqualTo("admin1"));

        await market.ClaimAsync(seller).ConfigureAwait(false);
        Assert.That(seller.Money, Is.EqualTo(900), "the released payout is claimed");
        Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.False);
    }

    /// <summary>
    /// K3 round 5 (N-d): a held item found gone with no earlier give recorded is logged as an error; one whose give was
    /// tried before (a claim ran twice) only as a warning. Both close the delivery.
    /// </summary>
    /// <param name="triedBefore">Whether an earlier give was recorded.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AGoneHeldItemIsAnErrorOnlyWithNoEarlierGiveAsync(bool triedBefore)
    {
        var (market, _, buyer) = await this.CreateAsync().ConfigureAwait(false);
        var logger = new CapturingLogger();
        typeof(Player).GetProperty(nameof(Player.Logger))!.SetValue(buyer, logger);
        market.GetEngine().Store.Mutate(d =>
        {
            d.PendingDeliveries.Add(new MarketPendingDelivery { Id = "d-gone", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { StorageId = Guid.NewGuid() }, Reason = "Canceled", CreatedAtUtc = DateTime.UtcNow, GiveAttemptedAtUtc = triedBefore ? DateTime.UtcNow.AddMinutes(-1) : null });
            return (true, true);
        });

        await market.ClaimAsync(buyer).ConfigureAwait(false);

        Assert.That(market.GetEngine().PeekDeliveries("k3-buyer"), Is.Empty, "the delivery is closed");
        var gone = logger.Entries.Where(e => e.Message.Contains("d-gone", StringComparison.Ordinal)).ToList();
        Assert.That(gone.Select(e => e.Level), Is.EqualTo(new[] { triedBefore ? Microsoft.Extensions.Logging.LogLevel.Warning : Microsoft.Extensions.Logging.LogLevel.Error }));
    }

    /// <summary>
    /// K3 round 6 (MF-C): the seller's claim pays the Zen payout, the buyer's claim runs before the payout leaves the
    /// store, then the seller's claim ends. The buyer's claim sees the payout as claimed: the sale is frozen, nothing is
    /// refunded, and the 1,000 Zen paid stays 1,000 (900 to the seller, the fee kept). Before, the buyer got 1,000 back.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APayoutClaimRacingTheBuyersClaimCreatesNoZenAsync()
    {
        var (market, seller, buyer, item) = await this.PaidBoundPurchaseAsync(payoutClaimId: string.Empty).ConfigureAwait(false);
        market.AfterZenPaidForTests = async _ =>
        {
            market.AfterZenPaidForTests = null;
            await market.ClaimAsync(buyer).ConfigureAwait(false);
        };

        await market.ClaimAsync(seller).ConfigureAwait(false);
        await market.ClaimAsync(buyer).ConfigureAwait(false);
        await market.ClaimAsync(seller).ConfigureAwait(false);

        Assert.That(seller.Money, Is.EqualTo(900), "the seller is paid once");
        Assert.That(buyer.Money, Is.Zero, "nothing is refunded");
        Assert.That(market.GetEngine().PeekZenPayouts("k3-buyer"), Is.Empty);
        Assert.That(market.GetEngine().PeekZenPayouts("k3-seller"), Is.Empty);
        var alert = market.GetEngine().PeekBoundAlerts().Single();
        Assert.That(alert.ReasonCode, Is.EqualTo("PayoutClaimed"));
        Assert.That(alert.FrozenPayout, Is.Null, "the payout was paid, so nothing is frozen to release");
        Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, item)), Is.False);
    }

    /// <summary>
    /// K3 round 6 (MF-C): a payout marked by a claim that isn't running any more (the server stopped between the mark and
    /// the payment) is taken over by the next claim and paid once.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APayoutLeftMarkedByAStoppedClaimIsPaidOnceAsync()
    {
        var (market, seller, _, _) = await this.PaidBoundPurchaseAsync(payoutClaimId: "stopped-claim").ConfigureAwait(false);

        await market.ClaimAsync(seller).ConfigureAwait(false);
        await market.ClaimAsync(seller).ConfigureAwait(false);

        Assert.That(seller.Money, Is.EqualTo(900));
        Assert.That(market.GetEngine().PeekZenPayouts("k3-seller"), Is.Empty);
    }

    /// <summary>
    /// K3 round 6/7 (SF-A): the server stopped after a claim paid the payout (its receipt is written) and before the
    /// payout left the store, so it is still marked. The buyer's claim freezes the sale with nothing refunded; the next
    /// seller claim finds the receipt and records the payout as paid to the seller, not frozen: an admin release has
    /// nothing to pay, and the item doesn't go back to the seller while the alert is open.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APayoutPaidByAStoppedClaimIsRecordedAsPaidAsync()
    {
        var (market, seller, buyer, _) = await this.PaidBoundPurchaseAsync(payoutClaimId: "stopped-claim").ConfigureAwait(false);
        var paidBefore = await HNMO.GameLogic.PlugIns.Escrow.EscrowContractsPlugIn.GiveGoodsOnceAsync(seller, "market:zen-payout:zen:L1", "market-zen-payout", "zen:L1", new HNMO.GameLogic.PlugIns.GiftCodes.GiftCodeOwedReward { Reference = "zen:L1", Zen = 900 }).ConfigureAwait(false);
        Assert.That((paidBefore, seller.Money), Is.EqualTo((HNMO.GameLogic.PlugIns.GiveOutcome.Given, 900)), "precondition: paid by the stopped claim");

        await market.ClaimAsync(buyer).ConfigureAwait(false);
        await market.ClaimAsync(seller).ConfigureAwait(false);
        await market.ClaimAsync(seller).ConfigureAwait(false);

        var alert = market.GetEngine().PeekBoundAlerts().Single();
        Assert.That(alert.ReasonCode, Is.EqualTo("PayoutClaimed"));
        Assert.That(alert.FrozenPayout, Is.Null, "paid: not frozen");
        Assert.That(alert.PayoutClaimedBy, Is.EqualTo("k3-seller"));
        Assert.That(seller.Money, Is.EqualTo(900), "paid once");
        Assert.That(buyer.Money, Is.Zero, "nothing is refunded");
        Assert.That(market.GetEngine().PeekZenPayouts("k3-seller"), Is.Empty);
        Assert.That(market.GetEngine().ReleaseBoundAlertPayout(alert.Id), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.AlreadyDone));
        Assert.That(market.GetEngine().ReturnBoundAlertItem(alert.Id, "k3-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.ClaimedByThem));
    }

    /// <summary>
    /// K3 round 6/7: a payout left marked by a stopped claim with no receipt wasn't paid. The buyer's claim freezes the
    /// sale; the next seller claim freezes the payout with the alert instead of paying it; an admin releases it, paid once.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnUnpaidPayoutOfAStoppedClaimIsFrozenAndReleasedOnceAsync()
    {
        var (market, seller, buyer, _) = await this.PaidBoundPurchaseAsync(payoutClaimId: "stopped-claim").ConfigureAwait(false);

        await market.ClaimAsync(buyer).ConfigureAwait(false);
        await market.ClaimAsync(seller).ConfigureAwait(false);

        var alert = market.GetEngine().PeekBoundAlerts().Single();
        Assert.That(alert.FrozenPayout?.Id, Is.EqualTo("zen:L1"));
        Assert.That(alert.PayoutClaimedBy, Is.Empty);
        Assert.That(seller.Money, Is.Zero);

        Assert.That(market.GetEngine().ReleaseBoundAlertPayout(alert.Id), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
        await market.ClaimAsync(seller).ConfigureAwait(false);
        await market.ClaimAsync(seller).ConfigureAwait(false);
        Assert.That(seller.Money, Is.EqualTo(900), "paid once");
        Assert.That(buyer.Money, Is.Zero, "nothing is refunded");
    }

    /// <summary>
    /// K3 round 7 (MF-D): the payment of the seller's payout goes through but its outcome isn't known (the commit's answer
    /// is lost), or an error comes right after it. The mark stays, so the buyer's bound claim refunds nothing and freezes
    /// the sale; the next seller claim closes the payout by its receipt. The 1,000 Zen paid stays 1,000.
    /// </summary>
    /// <param name="throwAfterCommit">An error after the commit (else the outcome is unknown).</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task APayoutWithAnUnknownOutcomeKeepsItsMarkAsync(bool throwAfterCommit)
    {
        var (market, seller, buyer, _) = await this.PaidBoundPurchaseAsync(payoutClaimId: string.Empty).ConfigureAwait(false);
        var sellerCharacter = seller.SelectedCharacter!;
        market.CommitForTests = async (player, request) =>
        {
            var status = await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
            return request.Kind != "market-zen-payout" ? status : throwAfterCommit ? throw new InvalidOperationException("after the commit") : null;
        };
        if (throwAfterCommit)
        {
            Assert.ThrowsAsync<InvalidOperationException>(async () => await market.ClaimAsync(seller).ConfigureAwait(false));
        }
        else
        {
            await market.ClaimAsync(seller).ConfigureAwait(false);
        }

        market.CommitForTests = null;

        Assert.That(sellerCharacter.Inventory!.Money, Is.EqualTo(900), "precondition: the commit went through");
        Assert.That(market.GetEngine().PeekZenPayouts("k3-seller").Single().ClaimId, Is.Not.Empty, "the mark stays");

        // Round 9: a lost answer disconnects the seller without a save; the seller logs in again (an in-memory relog starts
        // with no Zen; the commit put the 900 in the database). An error after the commit keeps the session.
        Assert.That(seller.SavesDisabled, Is.EqualTo(!throwAfterCommit));
        var claimer = seller;
        if (!throwAfterCommit)
        {
            await seller.DisconnectWithoutSaveTask!.ConfigureAwait(false);
            claimer = await PlayerTestHelper.CreatePlayerAsync(seller.GameContext).ConfigureAwait(false);
            claimer.SelectedCharacter!.Name = "K3Seller";
            await claimer.SetAccountAsync(seller.Account!).ConfigureAwait(false);
        }

        await market.ClaimAsync(buyer).ConfigureAwait(false);
        await market.ClaimAsync(claimer).ConfigureAwait(false);
        await market.ClaimAsync(claimer).ConfigureAwait(false);

        Assert.That(buyer.Money, Is.Zero, "nothing is refunded");
        Assert.That(market.GetEngine().PeekZenPayouts("k3-buyer"), Is.Empty);
        Assert.That(claimer.Money + (throwAfterCommit ? 0 : 900), Is.EqualTo(900), "paid once");
        Assert.That(market.GetEngine().PeekZenPayouts("k3-seller"), Is.Empty);
        var alert = market.GetEngine().PeekBoundAlerts().Single();
        Assert.That((alert.ReasonCode, alert.PayoutClaimedBy), Is.EqualTo(("PayoutClaimed", "k3-seller")));
        Assert.That(alert.FrozenPayout, Is.Null);
    }

    /// <summary>
    /// K3 round 8 (SF-B): a purchase whose payment isn't found and whose seller payout isn't among the unclaimed payouts
    /// (claimed already) is frozen with the seller recorded as having the payout, whatever the code: the item doesn't go
    /// back to the seller while the alert is open.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFrozenSaleWhosePayoutWasClaimedKeepsTheItemFromTheSellerAsync()
    {
        var (market, seller, buyer) = await this.CreateAsync().ConfigureAwait(false);
        var item = NewItem();
        Assert.That(await seller.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false), Is.True);
        var held = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, item).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var sellerId = HNMO.Persistence.ObjectExtensions.GetId(seller.Account!);
        market.GetEngine().Store.Mutate(d =>
        {
            d.PendingDeliveries.Add(new MarketPendingDelivery { Id = "buy:L3", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { StorageId = held!.Id, HeldByAccountId = sellerId, HeldByLogin = "k3-seller", Serial = item.Serial }, Reason = "Purchased", CreatedAtUtc = DateTime.UtcNow, ListingId = "L3" });
            return (true, true);
        });
        Bind(item);

        await market.ClaimAsync(buyer).ConfigureAwait(false);

        var alert = market.GetEngine().PeekBoundAlerts().Single();
        Assert.That((alert.ReasonCode, alert.PayoutClaimedBy), Is.EqualTo(("NoPaymentFound", "k3-seller")));
        Assert.That(market.GetEngine().ReturnBoundAlertItem(alert.Id, "k3-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.ClaimedByThem));
    }

    private async Task<(MarketPlugIn Market, Player Seller, Player Buyer, Item Item)> PaidBoundPurchaseAsync(string payoutClaimId)
    {
        var (market, seller, buyer) = await this.CreateAsync().ConfigureAwait(false);
        var item = NewItem();
        Assert.That(await seller.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false), Is.True);
        var held = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, item).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var sellerId = HNMO.Persistence.ObjectExtensions.GetId(seller.Account!);
        market.GetEngine().Store.Mutate(d =>
        {
            d.PendingDeliveries.Add(new MarketPendingDelivery { Id = "buy:L1", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { StorageId = held!.Id, HeldByAccountId = sellerId, HeldByLogin = "k3-seller", Serial = item.Serial }, Reason = "Purchased", CreatedAtUtc = DateTime.UtcNow, ListingId = "L1", PaidCurrency = MarketCurrency.Zen, PaidAmount = 1_000, SellerLogin = "k3-seller" });
            d.PendingZen.Add(new MarketPendingZen { Id = "zen:L1", SellerLogin = "k3-seller", NetZen = 900, ListingId = "L1", CreatedAtUtc = DateTime.UtcNow, ClaimId = payoutClaimId });
            return (true, true);
        });
        Bind(item);
        return (market, seller, buyer, item);
    }

    /// <summary>Talking to the market's NPC opens the window: the state says so, else the game takes it for a refresh.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheMarketsNpcOpensTheWindowAsync()
    {
        var (market, player, _) = await this.CreateAsync().ConfigureAwait(false);
        string? json = null;
        Moq.Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IHnmoMarketViewPlugIn>()!)
            .Setup(p => p.ShowMarketAsync(Moq.It.IsAny<string>(), Moq.It.IsAny<bool>()))
            .Callback<string, bool>((state, _) => json = state)
            .Returns(ValueTask.CompletedTask);
        var npc = new HNMO.GameLogic.NPC.NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), new BasicModel.MonsterDefinition { Number = 547 }, player.CurrentMap!);
        var talk = new HNMO.GameLogic.PlugIns.NpcTalkEventArgs();

        await market.PlayerTalksToNpcAsync(player, npc, talk).ConfigureAwait(false);

        Assert.That(talk.HasBeenHandled, Is.True);
        using var state = System.Text.Json.JsonDocument.Parse(json!);
        Assert.That(state.RootElement.GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("Open"));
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

    private sealed class CapturingLogger : Microsoft.Extensions.Logging.ILogger<Player>
    {
        public List<(Microsoft.Extensions.Logging.LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add((logLevel, formatter(state, exception)));
    }
}
