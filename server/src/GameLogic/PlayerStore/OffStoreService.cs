// <copyright file="OffStoreService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerStore;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

/// <summary>
/// Server-side <c>engagement:off-store</c> coordinator enforcing fail-closed Hub/host policy gates,
/// safezone-only placement, atomic anti-dupe purchases, Gift Box (Alt+G) returns/proceeds, and
/// privacy-safe public listing projections.
/// </summary>
public sealed class OffStoreService
{
    private static readonly Regex AccountHashRegex = new("^[0-9a-f]{16,64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex DisplayNameRegex = new("^[A-Za-z0-9_-]{2,16}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex ItemSerialRegex = new("^[0-9a-f]{8,32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex IdempotencyKeyRegex = new(OffStoreContractNames.IdempotencyKeyPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<string, string, bool>? _itemOwnershipChecker;
    private readonly Lock _stateLock = new();
    private readonly Dictionary<string, ListingState> _listings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Lock> _listingLocks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OffStorePurchaseResult> _idempotencyLedger = new(StringComparer.Ordinal);
    private readonly List<OffStoreGiftBoxDelivery> _giftBoxDeliveries = [];
    private OffStorePolicy _policy;
    private long _listingSequence;

    /// <summary>
    /// Initializes a new instance of the <see cref="OffStoreService"/> class.
    /// </summary>
    /// <param name="initialPolicy">Optional initial policy (defaults to strict OFF).</param>
    /// <param name="utcNow">Optional UTC clock provider for deterministic tests.</param>
    /// <param name="itemOwnershipChecker">Optional external item serial ownership verifier (<c>(sellerAccountHash, itemSerialHex) =&gt; bool</c>).</param>
    public OffStoreService(
        OffStorePolicy? initialPolicy = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<string, string, bool>? itemOwnershipChecker = null)
    {
        this._policy = initialPolicy ?? OffStorePolicy.CreateDefaultDisabled();
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        this._itemOwnershipChecker = itemOwnershipChecker;
    }

    /// <summary>Updates the active policy snapshot.</summary>
    /// <param name="policy">The new policy.</param>
    public void UpdatePolicy(OffStorePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        lock (this._stateLock)
        {
            this._policy = policy;
        }
    }

    /// <summary>Evaluates whether <c>engagement:off-store</c> is effectively enabled for <paramref name="realm"/>.</summary>
    /// <param name="realm">Target realm.</param>
    /// <returns>The policy evaluation result.</returns>
    public OffStorePolicyEvaluation EvaluatePolicy(OffStoreRealmId realm)
    {
        OffStorePolicy snapshot;
        lock (this._stateLock)
        {
            snapshot = this._policy;
        }

        return OffStorePolicyEvaluator.Evaluate(snapshot, realm, this._utcNow());
    }

    /// <summary>
    /// Validates policy, safezone tile/map, account store cap, and item ownership, then opens a new Off-Store listing.
    /// </summary>
    /// <param name="request">The open-store request.</param>
    /// <returns>The open result.</returns>
    public OffStoreOpenResult OpenStore(OffStoreOpenRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = this._utcNow();
        lock (this._stateLock)
        {
            var policy = this._policy;
            var eval = OffStorePolicyEvaluator.Evaluate(policy, request.Realm, now);
            if (!eval.EffectiveEnabled)
            {
                return new OffStoreOpenResult(false, eval.FailureReason ?? "feature_disabled", null);
            }

            if (!request.InSafeZone)
            {
                return new OffStoreOpenResult(false, "safezone_required", null);
            }

            if (request.MapId is < 0 or > 255 || policy.AllowedSafeZoneMapIds is null || !policy.AllowedSafeZoneMapIds.Contains(request.MapId))
            {
                return new OffStoreOpenResult(false, "map_not_allowed_for_off_store", null);
            }

            if (request.TileX is < 0 or > 255 || request.TileY is < 0 or > 255)
            {
                return new OffStoreOpenResult(false, "tile_coordinates_out_of_range", null);
            }

            if (string.IsNullOrEmpty(request.SellerAccountHash) || !AccountHashRegex.IsMatch(request.SellerAccountHash))
            {
                return new OffStoreOpenResult(false, "invalid_seller_account_hash", null);
            }

            if (string.IsNullOrEmpty(request.SellerDisplayName) || !DisplayNameRegex.IsMatch(request.SellerDisplayName))
            {
                return new OffStoreOpenResult(false, "invalid_seller_display_name", null);
            }

            if (string.IsNullOrEmpty(request.ItemSerialHex) || !ItemSerialRegex.IsMatch(request.ItemSerialHex))
            {
                return new OffStoreOpenResult(false, "invalid_item_serial_hex", null);
            }

            if (request.PriceAmount < OffStorePolicyEvaluator.MinPriceAmount || request.PriceAmount > OffStorePolicyEvaluator.MaxPriceAmount)
            {
                return new OffStoreOpenResult(false, "price_out_of_range", null);
            }

            if (policy.MaxDurationHours is < 1 or > 168)
            {
                return new OffStoreOpenResult(false, "policy_max_duration_out_of_range", null);
            }

            var durationHours = request.DurationHours ?? policy.MaxDurationHours;
            if (durationHours < 1 || durationHours > policy.MaxDurationHours)
            {
                return new OffStoreOpenResult(false, "duration_exceeds_policy_limit", null);
            }

            if (policy.MaxStoresPerAccount is < 1 or > 5)
            {
                return new OffStoreOpenResult(false, "policy_max_stores_out_of_range", null);
            }

            var activeForAccount = this._listings.Values.Count(
                l => l.Status == OffStoreListingStatus.Active
                    && string.Equals(l.SellerAccountHash, request.SellerAccountHash, StringComparison.Ordinal));
            if (activeForAccount >= policy.MaxStoresPerAccount)
            {
                return new OffStoreOpenResult(false, "max_stores_per_account_reached", null);
            }

            var serialAlreadyListed = this._listings.Values.Any(
                l => l.Status == OffStoreListingStatus.Active
                    && string.Equals(l.ItemSerialHex, request.ItemSerialHex, StringComparison.Ordinal));
            if (serialAlreadyListed)
            {
                return new OffStoreOpenResult(false, "item_serial_already_listed", null);
            }

            if (this._itemOwnershipChecker is not null && !this._itemOwnershipChecker(request.SellerAccountHash, request.ItemSerialHex))
            {
                return new OffStoreOpenResult(false, "item_serial_not_owned_by_seller", null);
            }

            var seq = ++this._listingSequence;
            var listingId = $"offstore-{request.Realm.ToContractString()}-{seq:x8}";
            var state = new ListingState
            {
                ListingId = listingId,
                ListingVersion = 1,
                Realm = request.Realm,
                SellerAccountHash = request.SellerAccountHash,
                SellerDisplayName = request.SellerDisplayName,
                MapId = request.MapId,
                TileX = request.TileX,
                TileY = request.TileY,
                InSafeZone = true,
                ItemSerialHex = request.ItemSerialHex,
                PriceAmount = request.PriceAmount,
                TaxPercentApplied = policy.MarketTaxPercent!.Value,
                Currency = request.Currency,
                CreatedAtUtc = now,
                ExpiresAtUtc = now.AddHours(durationHours),
                Status = OffStoreListingStatus.Active,
            };

            this._listings[listingId] = state;
            this._listingLocks[listingId] = new Lock();

            return new OffStoreOpenResult(true, null, state.ToPublicListing());
        }
    }

    /// <summary>
    /// Atomically purchases an active listing with idempotency, optimistic concurrency, per-listing lock,
    /// item ownership check, and buyer balance verification.
    /// </summary>
    /// <param name="request">The purchase request.</param>
    /// <returns>The purchase result.</returns>
    public OffStorePurchaseResult PurchaseItem(OffStorePurchaseRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrEmpty(request.IdempotencyKey) || !IdempotencyKeyRegex.IsMatch(request.IdempotencyKey))
        {
            return new OffStorePurchaseResult(false, "invalid_idempotency_key", false, null, null, null);
        }

        if (string.IsNullOrEmpty(request.BuyerAccountHash) || !AccountHashRegex.IsMatch(request.BuyerAccountHash))
        {
            return new OffStorePurchaseResult(false, "invalid_buyer_account_hash", false, null, null, null);
        }

        Lock listingLock;
        lock (this._stateLock)
        {
            if (this._idempotencyLedger.TryGetValue(request.IdempotencyKey, out var existingReplay))
            {
                return existingReplay with { IsIdempotentReplay = true };
            }

            if (!this._listingLocks.TryGetValue(request.ListingId, out listingLock!))
            {
                return new OffStorePurchaseResult(false, "listing_not_found", false, null, null, null);
            }
        }

        lock (listingLock)
        {
            var now = this._utcNow();
            lock (this._stateLock)
            {
                if (this._idempotencyLedger.TryGetValue(request.IdempotencyKey, out var existingReplay))
                {
                    return existingReplay with { IsIdempotentReplay = true };
                }

                if (!this._listings.TryGetValue(request.ListingId, out var listing))
                {
                    return new OffStorePurchaseResult(false, "listing_not_found", false, null, null, null);
                }

                var eval = OffStorePolicyEvaluator.Evaluate(this._policy, listing.Realm, now);
                if (!eval.EffectiveEnabled)
                {
                    if (listing.Status == OffStoreListingStatus.Active)
                    {
                        this.TransitionToGiftBoxReturn(listing, "closed_by_hub_off", now);
                    }

                    return new OffStorePurchaseResult(false, eval.FailureReason ?? "feature_disabled", false, listing.ToPublicListing(), null, null);
                }

                if (listing.Status != OffStoreListingStatus.Active)
                {
                    return new OffStorePurchaseResult(false, "listing_not_active", false, listing.ToPublicListing(), null, null);
                }

                if (now >= listing.ExpiresAtUtc)
                {
                    this.TransitionToGiftBoxReturn(listing, "expired", now);
                    return new OffStorePurchaseResult(false, "listing_expired", false, listing.ToPublicListing(), null, null);
                }

                if (listing.ListingVersion != request.ExpectedListingVersion)
                {
                    return new OffStorePurchaseResult(false, "optimistic_concurrency_conflict", false, listing.ToPublicListing(), null, null);
                }

                if (string.Equals(listing.SellerAccountHash, request.BuyerAccountHash, StringComparison.Ordinal))
                {
                    return new OffStorePurchaseResult(false, "self_purchase_not_allowed", false, listing.ToPublicListing(), null, null);
                }

                if (this._itemOwnershipChecker is not null && !this._itemOwnershipChecker(listing.SellerAccountHash, listing.ItemSerialHex))
                {
                    return new OffStorePurchaseResult(false, "item_serial_ownership_failed", false, listing.ToPublicListing(), null, null);
                }

                if (request.BuyerBalance < listing.PriceAmount)
                {
                    return new OffStorePurchaseResult(false, "insufficient_buyer_balance", false, listing.ToPublicListing(), null, null);
                }

                var breakdown = OffStorePolicyEvaluator.ComputeMarketTax(listing.PriceAmount, listing.TaxPercentApplied);
                listing.Status = OffStoreListingStatus.Sold;
                listing.ListingVersion++;
                listing.BuyerAccountHash = request.BuyerAccountHash;
                listing.SoldAtUtc = now;

                var delivery = new OffStoreGiftBoxDelivery(
                    DeliveryId: Guid.NewGuid(),
                    Channel: OffStoreContractNames.UnsoldReturnChannel,
                    RecipientAccountHash: listing.SellerAccountHash,
                    RealmId: listing.Realm,
                    ListingId: listing.ListingId,
                    Kind: OffStoreGiftBoxDeliveryKind.SaleProceeds,
                    ItemSerialHex: null,
                    Currency: listing.Currency,
                    NetAmount: breakdown.SellerProceeds,
                    TaxAmountWithheld: breakdown.TaxAmount,
                    Reason: "sold",
                    NeverExpireDueToBagFull: true,
                    CreatedAtUtc: now);

                this._giftBoxDeliveries.Add(delivery);

                var result = new OffStorePurchaseResult(
                    Success: true,
                    ErrorCode: null,
                    IsIdempotentReplay: false,
                    Listing: listing.ToPublicListing(),
                    TaxBreakdown: breakdown,
                    SellerProceedsDelivery: delivery);

                this._idempotencyLedger[request.IdempotencyKey] = result;
                return result;
            }
        }
    }

    /// <summary>
    /// Cancels an active listing by its owner and returns the unsold item via Gift Box (Alt+G).
    /// </summary>
    /// <param name="listingId">The listing identifier.</param>
    /// <param name="requesterAccountHash">The requesting seller's account hash.</param>
    /// <returns>The close result.</returns>
    public OffStoreCloseResult CancelStore(string listingId, string requesterAccountHash)
    {
        var now = this._utcNow();
        lock (this._stateLock)
        {
            if (!this._listings.TryGetValue(listingId, out var listing))
            {
                return new OffStoreCloseResult(false, "listing_not_found", null, null);
            }

            if (!string.Equals(listing.SellerAccountHash, requesterAccountHash, StringComparison.Ordinal))
            {
                return new OffStoreCloseResult(false, "not_listing_owner", null, null);
            }

            if (listing.Status != OffStoreListingStatus.Active)
            {
                return new OffStoreCloseResult(false, "listing_not_active", listing.ToPublicListing(), null);
            }

            var delivery = this.TransitionToGiftBoxReturn(listing, "cancelled_by_owner", now);
            return new OffStoreCloseResult(true, null, listing.ToPublicListing(), delivery);
        }
    }

    /// <summary>
    /// Reconciles active listings for expiry, Hub/host disable, or server restart/crash recovery.
    /// </summary>
    /// <param name="simulateRestart">Whether this pass is a server restart/crash reconciliation.</param>
    /// <returns>The reconciliation summary.</returns>
    public OffStoreReconcileResult Reconcile(bool simulateRestart = false)
    {
        var now = this._utcNow();
        lock (this._stateLock)
        {
            var resumedActive = 0;
            var expiredReturned = 0;
            var hubDisabledReturned = 0;
            var deliveries = new List<OffStoreGiftBoxDelivery>();

            foreach (var listing in this._listings.Values)
            {
                if (listing.Status != OffStoreListingStatus.Active)
                {
                    continue;
                }

                var eval = OffStorePolicyEvaluator.Evaluate(this._policy, listing.Realm, now);
                if (!eval.EffectiveEnabled)
                {
                    deliveries.Add(this.TransitionToGiftBoxReturn(listing, "closed_by_hub_off", now));
                    hubDisabledReturned++;
                    continue;
                }

                if (now >= listing.ExpiresAtUtc)
                {
                    deliveries.Add(this.TransitionToGiftBoxReturn(listing, "expired", now));
                    expiredReturned++;
                    continue;
                }

                if (simulateRestart)
                {
                    resumedActive++;
                }
                else
                {
                    resumedActive++;
                }
            }

            return new OffStoreReconcileResult(resumedActive, expiredReturned, hubDisabledReturned, deliveries);
        }
    }

    /// <summary>
    /// Projects active listings to privacy-safe <see cref="PublicOffStoreListing"/> records.
    /// </summary>
    /// <param name="realmFilter">Optional realm filter.</param>
    /// <returns>The active public listings.</returns>
    public IReadOnlyList<PublicOffStoreListing> GetPublicListings(OffStoreRealmId? realmFilter = null)
    {
        lock (this._stateLock)
        {
            return this._listings.Values
                .Where(l => l.Status == OffStoreListingStatus.Active && (realmFilter is null || l.Realm == realmFilter.Value))
                .Select(l => l.ToPublicListing())
                .ToList();
        }
    }

    /// <summary>
    /// Returns Gift Box (Alt+G) deliveries, optionally filtered by recipient account hash.
    /// </summary>
    /// <param name="recipientAccountHash">Optional recipient account hash.</param>
    /// <returns>The matching deliveries.</returns>
    public IReadOnlyList<OffStoreGiftBoxDelivery> GetGiftBoxDeliveries(string? recipientAccountHash = null)
    {
        lock (this._stateLock)
        {
            return this._giftBoxDeliveries
                .Where(d => recipientAccountHash is null || string.Equals(d.RecipientAccountHash, recipientAccountHash, StringComparison.Ordinal))
                .ToList();
        }
    }

    private OffStoreGiftBoxDelivery TransitionToGiftBoxReturn(ListingState listing, string reason, DateTimeOffset now)
    {
        listing.Status = OffStoreListingStatus.ReturnedToGiftBox;
        listing.ListingVersion++;

        var delivery = new OffStoreGiftBoxDelivery(
            DeliveryId: Guid.NewGuid(),
            Channel: OffStoreContractNames.UnsoldReturnChannel,
            RecipientAccountHash: listing.SellerAccountHash,
            RealmId: listing.Realm,
            ListingId: listing.ListingId,
            Kind: OffStoreGiftBoxDeliveryKind.UnsoldItemReturn,
            ItemSerialHex: listing.ItemSerialHex,
            Currency: null,
            NetAmount: 0,
            TaxAmountWithheld: 0,
            Reason: reason,
            NeverExpireDueToBagFull: true,
            CreatedAtUtc: now);

        this._giftBoxDeliveries.Add(delivery);
        return delivery;
    }

    private sealed class ListingState
    {
        public required string ListingId { get; init; }

        public int ListingVersion { get; set; }

        public required OffStoreRealmId Realm { get; init; }

        public required string SellerAccountHash { get; init; }

        public required string SellerDisplayName { get; init; }

        public required int MapId { get; init; }

        public required int TileX { get; init; }

        public required int TileY { get; init; }

        public required bool InSafeZone { get; init; }

        public required string ItemSerialHex { get; init; }

        public required long PriceAmount { get; init; }

        public required double TaxPercentApplied { get; init; }

        public required OffStoreCurrency Currency { get; init; }

        public required DateTimeOffset CreatedAtUtc { get; init; }

        public required DateTimeOffset ExpiresAtUtc { get; init; }

        public required OffStoreListingStatus Status { get; set; }

        public string? BuyerAccountHash { get; set; }

        public DateTimeOffset? SoldAtUtc { get; set; }

        public PublicOffStoreListing ToPublicListing() => new(
            this.ListingId,
            this.ListingVersion,
            this.Realm.ToContractString(),
            this.SellerAccountHash,
            this.SellerDisplayName,
            this.MapId,
            this.TileX,
            this.TileY,
            this.InSafeZone,
            this.ItemSerialHex,
            this.PriceAmount,
            this.TaxPercentApplied,
            this.Currency.ToContractString(),
            this.ExpiresAtUtc,
            this.Status.ToContractString());
    }
}
