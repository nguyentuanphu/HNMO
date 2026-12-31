// <copyright file="OffStoreServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.GameLogic.PlayerStore;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="OffStorePolicyEvaluator"/> and <see cref="OffStoreService"/> (<c>engagement:off-store</c>).
/// </summary>
[TestFixture]
public sealed class OffStoreServiceTests
{
    private const string SellerHash = "0123456789abcdef0123456789abcdef";
    private const string BuyerHashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string BuyerHashB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string ItemSerial = "deadbeef01020304";
    private const string ItemSerial2 = "cafebabe05060708";
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);

    private static OffStorePolicy CreateValidPolicy(
        double? marketTaxPercent = 5.0,
        bool hubEnabled = true,
        bool hostEnabled = true,
        IReadOnlyList<OffStoreRealmId>? enabledRealms = null,
        int maxStoresPerAccount = 1,
        int maxDurationHours = 24)
    {
        return new OffStorePolicy
        {
            HubFeatureSwitch = new OffStoreHubSwitch
            {
                Enabled = hubEnabled,
                B1PolicySnapshot = new OffStoreHubPolicySnapshot
                {
                    PolicyStatus = OffStorePolicyStatus.Valid,
                    SignatureVerified = true,
                    ExplicitlyEnabledByHub = true,
                    Revision = 42,
                    IssuedAtUtc = BaseNow.AddHours(-1),
                    ExpiresAtUtc = BaseNow.AddDays(7),
                },
            },
            HostToggle = new OffStoreHostToggle
            {
                HostEnabled = hostEnabled,
                EffectiveEnabled = hubEnabled && hostEnabled,
            },
            AllowedSafeZoneMapIds = [0, 2, 3],
            MaxDurationHours = maxDurationHours,
            MaxStoresPerAccount = maxStoresPerAccount,
            MarketTaxPercent = marketTaxPercent,
            EnabledRealms = enabledRealms ?? [OffStoreRealmId.S6, OffStoreRealmId.S9],
        };
    }

    private static OffStoreOpenRequest CreateOpenRequest(
        OffStoreRealmId realm = OffStoreRealmId.S6,
        int mapId = 0,
        int tileX = 125,
        int tileY = 125,
        bool inSafeZone = true,
        string itemSerialHex = ItemSerial,
        long priceAmount = 1_000_000,
        OffStoreCurrency currency = OffStoreCurrency.Zen,
        int? durationHours = null)
    {
        return new OffStoreOpenRequest
        {
            Realm = realm,
            SellerAccountHash = SellerHash,
            SellerDisplayName = "Merchant01",
            SellerDbAccountId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            SellerLoginName = "secret_login_name",
            SellerEmail = "seller.private@example.com",
            SellerIpAddress = "203.0.113.42",
            MapId = mapId,
            TileX = tileX,
            TileY = tileY,
            InSafeZone = inSafeZone,
            ItemSerialHex = itemSerialHex,
            PriceAmount = priceAmount,
            Currency = currency,
            DurationHours = durationHours,
        };
    }

    /// <summary>Verifies default policy is OFF and fail-closed on missing/invalid Hub, Host, Classic, or tax config.</summary>
    [Test]
    public void PolicyEvaluator_DefaultOffAndFailClosed()
    {
        var defaultPolicy = OffStorePolicy.CreateDefaultDisabled();
        Assert.That(defaultPolicy.HubFeatureSwitch.Enabled, Is.False);
        Assert.That(defaultPolicy.HostToggle.HostEnabled, Is.False);
        Assert.That(defaultPolicy.HostToggle.EffectiveEnabled, Is.False);
        Assert.That(defaultPolicy.ClassicDefaultEnabled, Is.False);
        Assert.That(defaultPolicy.MarketTaxPercent, Is.Null);
        Assert.That(OffStorePolicyEvaluator.Evaluate(defaultPolicy, OffStoreRealmId.S6, BaseNow).EffectiveEnabled, Is.False);
        Assert.That(OffStorePolicyEvaluator.Evaluate(defaultPolicy, OffStoreRealmId.Classic, BaseNow).EffectiveEnabled, Is.False);

        // Missing snapshot or unverified signature fails closed
        var noSnapshot = CreateValidPolicy() with
        {
            HubFeatureSwitch = new OffStoreHubSwitch { Enabled = true, B1PolicySnapshot = null },
        };
        Assert.That(OffStorePolicyEvaluator.Evaluate(noSnapshot, OffStoreRealmId.S6, BaseNow).EffectiveEnabled, Is.False);

        var badSig = CreateValidPolicy();
        badSig = badSig with
        {
            HubFeatureSwitch = badSig.HubFeatureSwitch with
            {
                B1PolicySnapshot = badSig.HubFeatureSwitch.B1PolicySnapshot! with { SignatureVerified = false },
            },
        };
        Assert.That(OffStorePolicyEvaluator.Evaluate(badSig, OffStoreRealmId.S6, BaseNow).EffectiveEnabled, Is.False);

        // Blocked by parent prefix / global disable / expired
        var blockedParent = CreateValidPolicy();
        blockedParent = blockedParent with
        {
            HubFeatureSwitch = blockedParent.HubFeatureSwitch with
            {
                B1PolicySnapshot = blockedParent.HubFeatureSwitch.B1PolicySnapshot! with { BlockedByParentPrefix = true },
            },
        };
        Assert.That(OffStorePolicyEvaluator.Evaluate(blockedParent, OffStoreRealmId.S6, BaseNow).EffectiveEnabled, Is.False);

        // Host disabled
        var hostOff = CreateValidPolicy(hostEnabled: false);
        Assert.That(OffStorePolicyEvaluator.Evaluate(hostOff, OffStoreRealmId.S6, BaseNow).EffectiveEnabled, Is.False);

        // Unconfigured marketTaxPercent = null
        var nullTax = CreateValidPolicy(marketTaxPercent: null);
        Assert.That(OffStorePolicyEvaluator.Evaluate(nullTax, OffStoreRealmId.S6, BaseNow).EffectiveEnabled, Is.False);

        // Classic is disabled unless explicitly in EnabledRealms
        var validS6Only = CreateValidPolicy(enabledRealms: [OffStoreRealmId.S6]);
        Assert.That(OffStorePolicyEvaluator.Evaluate(validS6Only, OffStoreRealmId.S6, BaseNow).EffectiveEnabled, Is.True);
        Assert.That(OffStorePolicyEvaluator.Evaluate(validS6Only, OffStoreRealmId.Classic, BaseNow).EffectiveEnabled, Is.False);
    }

    /// <summary>Verifies safezone tile, map allowlist, maxStoresPerAccount, and maxDurationHours enforcement.</summary>
    [Test]
    public void OpenStore_EnforcesSafeZoneMapLimitsAndDuration()
    {
        var service = new OffStoreService(
            CreateValidPolicy(maxStoresPerAccount: 1, maxDurationHours: 24),
            () => BaseNow);

        // Not in safezone
        var outsideSafeZone = service.OpenStore(CreateOpenRequest(inSafeZone: false));
        Assert.That(outsideSafeZone.Success, Is.False);
        Assert.That(outsideSafeZone.ErrorCode, Is.EqualTo("safezone_required"));

        // Disallowed map
        var badMap = service.OpenStore(CreateOpenRequest(mapId: 6));
        Assert.That(badMap.Success, Is.False);
        Assert.That(badMap.ErrorCode, Is.EqualTo("map_not_allowed_for_off_store"));

        // Out-of-range coordinates
        var badTile = service.OpenStore(CreateOpenRequest(tileX: 256));
        Assert.That(badTile.Success, Is.False);
        Assert.That(badTile.ErrorCode, Is.EqualTo("tile_coordinates_out_of_range"));

        // Duration exceeding policy limit
        var badDuration = service.OpenStore(CreateOpenRequest(durationHours: 48));
        Assert.That(badDuration.Success, Is.False);
        Assert.That(badDuration.ErrorCode, Is.EqualTo("duration_exceeds_policy_limit"));

        // Valid open
        var opened = service.OpenStore(CreateOpenRequest());
        Assert.That(opened.Success, Is.True);
        Assert.That(opened.Listing, Is.Not.Null);

        // Exceeds maxStoresPerAccount (1)
        var secondStore = service.OpenStore(CreateOpenRequest(itemSerialHex: ItemSerial2));
        Assert.That(secondStore.Success, Is.False);
        Assert.That(secondStore.ErrorCode, Is.EqualTo("max_stores_per_account_reached"));
    }

    /// <summary>Verifies market tax bounds (0..15%) and floor-to-integer-seller-receives-remainder math across currencies.</summary>
    [Test]
    public void MarketTax_EnforcesBoundsAndFloorRoundingAcrossCurrencies()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OffStorePolicyEvaluator.ComputeMarketTax(100, -0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => OffStorePolicyEvaluator.ComputeMarketTax(100, 15.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => OffStorePolicyEvaluator.ComputeMarketTax(0, 5.0));

        // 105 * 5% = 5.25 -> floor 5 tax, seller receives 100
        var tax5 = OffStorePolicyEvaluator.ComputeMarketTax(105, 5.0);
        Assert.That(tax5.TaxAmount, Is.EqualTo(5));
        Assert.That(tax5.SellerProceeds, Is.EqualTo(100));

        // 1 * 15% = 0.15 -> floor 0 tax, seller receives 1
        var taxSmall = OffStorePolicyEvaluator.ComputeMarketTax(1, 15.0);
        Assert.That(taxSmall.TaxAmount, Is.EqualTo(0));
        Assert.That(taxSmall.SellerProceeds, Is.EqualTo(1));

        // Verify all 4 currencies settle through OffStoreService with exact tax math
        var currencies = new[]
        {
            OffStoreCurrency.Zen,
            OffStoreCurrency.WCoinC,
            OffStoreCurrency.WCoinP,
            OffStoreCurrency.GoblinPoints,
        };

        for (var i = 0; i < currencies.Length; i++)
        {
            var service = new OffStoreService(CreateValidPolicy(marketTaxPercent: 7.5, maxStoresPerAccount: 5), () => BaseNow);
            var open = service.OpenStore(CreateOpenRequest(itemSerialHex: $"0000000{i}aabbccdd", priceAmount: 1001, currency: currencies[i]));
            Assert.That(open.Success, Is.True);

            var buy = service.PurchaseItem(new OffStorePurchaseRequest
            {
                ListingId = open.Listing!.ListingId,
                ExpectedListingVersion = 1,
                IdempotencyKey = $"offstore:s6:0000000{i}:abcdef0{i}",
                BuyerAccountHash = BuyerHashA,
                BuyerBalance = 5000,
            });

            Assert.That(buy.Success, Is.True);
            Assert.That(buy.TaxBreakdown!.Value.TaxAmount, Is.EqualTo(75)); // floor(1001 * 0.075) = floor(75.075) = 75
            Assert.That(buy.TaxBreakdown!.Value.SellerProceeds, Is.EqualTo(926));
            Assert.That(buy.SellerProceedsDelivery!.Currency, Is.EqualTo(currencies[i]));
            Assert.That(buy.SellerProceedsDelivery.NetAmount, Is.EqualTo(926));
            Assert.That(buy.SellerProceedsDelivery.TaxAmountWithheld, Is.EqualTo(75));
        }
    }

    /// <summary>Verifies atomic purchase, concurrent buy race (only 1 buyer wins, 0 item dupe), idempotency, self-buy, and balance checks.</summary>
    [Test]
    public async Task PurchaseItem_ConcurrentRaceAndGuardsPreventDupeAsync()
    {
        var ownerStillHasItem = true;
        var service = new OffStoreService(
            CreateValidPolicy(marketTaxPercent: 5.0),
            () => BaseNow,
            (_, _) => ownerStillHasItem);

        var opened = service.OpenStore(CreateOpenRequest(priceAmount: 10_000));
        Assert.That(opened.Success, Is.True);
        var listingId = opened.Listing!.ListingId;

        // Invalid idempotency key rejected
        var badKey = service.PurchaseItem(new OffStorePurchaseRequest
        {
            ListingId = listingId,
            ExpectedListingVersion = 1,
            IdempotencyKey = "bad-key",
            BuyerAccountHash = BuyerHashA,
            BuyerBalance = 10_000,
        });
        Assert.That(badKey.Success, Is.False);
        Assert.That(badKey.ErrorCode, Is.EqualTo("invalid_idempotency_key"));

        // Self-buy rejected
        var selfBuy = service.PurchaseItem(new OffStorePurchaseRequest
        {
            ListingId = listingId,
            ExpectedListingVersion = 1,
            IdempotencyKey = "offstore:s6:11111111:aaaaaaaa",
            BuyerAccountHash = SellerHash,
            BuyerBalance = 10_000,
        });
        Assert.That(selfBuy.Success, Is.False);
        Assert.That(selfBuy.ErrorCode, Is.EqualTo("self_purchase_not_allowed"));

        // Insufficient balance rejected
        var lowBalance = service.PurchaseItem(new OffStorePurchaseRequest
        {
            ListingId = listingId,
            ExpectedListingVersion = 1,
            IdempotencyKey = "offstore:s6:22222222:bbbbbbbb",
            BuyerAccountHash = BuyerHashA,
            BuyerBalance = 9_999,
        });
        Assert.That(lowBalance.Success, Is.False);
        Assert.That(lowBalance.ErrorCode, Is.EqualTo("insufficient_buyer_balance"));

        // Concurrent buy race: 16 simultaneous buyers -> exactly 1 wins
        var tasks = Enumerable.Range(0, 16)
            .Select(i => Task.Run(() => service.PurchaseItem(new OffStorePurchaseRequest
            {
                ListingId = listingId,
                ExpectedListingVersion = 1,
                IdempotencyKey = $"offstore:s6:{i + 1:x8}:cccccccc{i:x2}",
                BuyerAccountHash = i % 2 == 0 ? BuyerHashA : BuyerHashB,
                BuyerBalance = 50_000,
            })))
            .ToArray();

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        var winners = results.Where(r => r.Success).ToList();
        Assert.That(winners, Has.Count.EqualTo(1));
        Assert.That(service.GetGiftBoxDeliveries(SellerHash), Has.Count.EqualTo(1));

        // Idempotent replay of the winning key succeeds without duplicating proceeds
        var replay = service.PurchaseItem(new OffStorePurchaseRequest
        {
            ListingId = listingId,
            ExpectedListingVersion = 1,
            IdempotencyKey = $"offstore:s6:{Array.IndexOf(results, winners[0]) + 1:x8}:cccccccc{Array.IndexOf(results, winners[0]):x2}",
            BuyerAccountHash = BuyerHashA,
            BuyerBalance = 50_000,
        });
        Assert.That(replay.Success, Is.True);
        Assert.That(replay.IsIdempotentReplay, Is.True);
        Assert.That(service.GetGiftBoxDeliveries(SellerHash), Has.Count.EqualTo(1));
    }

    /// <summary>Verifies Gift Box (Alt+G) returns on owner cancel, expiry, Hub disable, and restart reconciliation.</summary>
    [Test]
    public void GiftBoxReturns_HandleCancelExpiryHubDisableAndRestartReconciliation()
    {
        var now = BaseNow;
        var service = new OffStoreService(
            CreateValidPolicy(maxStoresPerAccount: 5, maxDurationHours: 24),
            () => now);

        // 1. Owner cancel -> Gift Box return
        var cancelOpen = service.OpenStore(CreateOpenRequest(itemSerialHex: "1111111100000001", durationHours: 12));
        Assert.That(cancelOpen.Success, Is.True);
        var cancelRes = service.CancelStore(cancelOpen.Listing!.ListingId, SellerHash);
        Assert.That(cancelRes.Success, Is.True);
        Assert.That(cancelRes.ReturnDelivery!.Channel, Is.EqualTo("gift-box-alt-g"));
        Assert.That(cancelRes.ReturnDelivery.NeverExpireDueToBagFull, Is.True);
        Assert.That(cancelRes.ReturnDelivery.Reason, Is.EqualTo("cancelled_by_owner"));

        // 2. Expiry + active listing across restart reconciliation
        var expiringOpen = service.OpenStore(CreateOpenRequest(itemSerialHex: "2222222200000002", durationHours: 2));
        var survivingOpen = service.OpenStore(CreateOpenRequest(itemSerialHex: "3333333300000003", durationHours: 24));
        Assert.That(expiringOpen.Success && survivingOpen.Success, Is.True);

        now = BaseNow.AddHours(3);
        var restartReconcile = service.Reconcile(simulateRestart: true);
        Assert.That(restartReconcile.ExpiredReturnedCount, Is.EqualTo(1));
        Assert.That(restartReconcile.ResumedActiveCount, Is.EqualTo(1));
        Assert.That(service.GetPublicListings(), Has.Count.EqualTo(1));

        // 3. Hub disable closes remaining active store cleanly via Gift Box
        service.UpdatePolicy(CreateValidPolicy(hubEnabled: false));
        var hubOffReconcile = service.Reconcile();
        Assert.That(hubOffReconcile.HubDisabledReturnedCount, Is.EqualTo(1));
        Assert.That(hubOffReconcile.ResumedActiveCount, Is.EqualTo(0));
        Assert.That(service.GetPublicListings(), Is.Empty);

        var deliveries = service.GetGiftBoxDeliveries(SellerHash);
        Assert.That(deliveries, Has.Count.EqualTo(3));
        Assert.That(deliveries.All(d => d.Channel == "gift-box-alt-g" && d.NeverExpireDueToBagFull), Is.True);
    }

    /// <summary>Verifies public listing projection contains zero raw IPs, emails, login names, or DB IDs.</summary>
    [Test]
    public void PublicListing_ContainsZeroRawIpEmailLoginOrDbId()
    {
        var service = new OffStoreService(CreateValidPolicy(), () => BaseNow);
        var opened = service.OpenStore(CreateOpenRequest());
        Assert.That(opened.Success, Is.True);

        var publicListings = service.GetPublicListings(OffStoreRealmId.S6);
        Assert.That(publicListings, Has.Count.EqualTo(1));

        var json = JsonSerializer.Serialize(publicListings[0]);
        Assert.That(json, Does.Not.Contain("203.0.113.42"));
        Assert.That(json, Does.Not.Contain("seller.private@example.com"));
        Assert.That(json, Does.Not.Contain("secret_login_name"));
        Assert.That(json, Does.Not.Contain("11111111-2222-3333-4444-555555555555"));
        Assert.That(publicListings[0].InSafeZone, Is.True);
        Assert.That(publicListings[0].SellerAccountHash, Is.EqualTo(SellerHash));
        Assert.That(publicListings[0].Status, Is.EqualTo("active"));
    }
}
