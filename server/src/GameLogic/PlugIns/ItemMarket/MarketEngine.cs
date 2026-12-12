// <copyright file="MarketEngine.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>Outcome of creating a market listing.</summary>
public enum MarketListResult
{
    /// <summary>Listing created and item escrowed.</summary>
    Success,

    /// <summary>Market is disabled.</summary>
    Disabled,

    /// <summary>Selected currency is disabled by admin.</summary>
    CurrencyDisabled,

    /// <summary>Item is on the banned items list.</summary>
    ItemBanned,

    /// <summary>Asking price must be strictly positive.</summary>
    InvalidPrice,

    /// <summary>Seller reached active listing limit.</summary>
    ListingLimitReached,
}

/// <summary>Outcome of claiming a listing for atomic purchase.</summary>
public enum MarketClaimResult
{
    /// <summary>Listing claimed atomically by this buyer.</summary>
    Claimed,

    /// <summary>Market is disabled.</summary>
    Disabled,

    /// <summary>Listing no longer exists (already bought, canceled, or expired).</summary>
    AlreadySoldOrMissing,

    /// <summary>Buyer cannot buy their own listing.</summary>
    CannotBuyOwnListing,
}

/// <summary>
/// Pure, concurrency-safe escrow engine for the Item Market.
/// All transitions acquire <see cref="MarketStore"/>'s lock so concurrent buys never duplicate items or payouts.
/// </summary>
public sealed class MarketEngine
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MarketEngine"/> class.
    /// </summary>
    /// <param name="configuration">Configuration rules.</param>
    /// <param name="store">Atomic state store.</param>
    /// <param name="enabled">Whether the market is active.</param>
    public MarketEngine(MarketConfiguration configuration, MarketStore store, bool enabled)
    {
        this.Configuration = configuration;
        this.Store = store;
        this.Enabled = enabled;
    }

    /// <summary>Gets the market configuration.</summary>
    public MarketConfiguration Configuration { get; }

    /// <summary>Gets the escrow store.</summary>
    public MarketStore Store { get; }

    /// <summary>Gets a value indicating whether the market is enabled.</summary>
    public bool Enabled { get; }

    /// <summary>Returns whether a currency is currently enabled by admin settings.</summary>
    /// <param name="currency">The currency.</param>
    /// <returns><c>true</c> if enabled.</returns>
    public bool IsCurrencyAllowed(MarketCurrency currency) => currency switch
    {
        MarketCurrency.Zen => this.Configuration.AllowZen,
        MarketCurrency.WCoinC => this.Configuration.AllowWCoinC,
        MarketCurrency.WCoinP => this.Configuration.AllowWCoinP,
        MarketCurrency.GoblinPoints => this.Configuration.AllowGoblinPoints,
        _ => false,
    };

    /// <summary>Gets a value indicating whether an account may sell: it paid the seller access fee, or there's none.</summary>
    /// <param name="loginName">The account's login name.</param>
    /// <returns><c>true</c>, if it may.</returns>
    public bool HasAccess(string loginName) =>
        this.Configuration.AccessFee <= 0
        || this.Store.Read(d => Contains(d.AccessPaid, loginName));

    /// <summary>Gets a value indicating whether an account may buy: it paid either access fee, or buying is free.</summary>
    /// <param name="loginName">The account's login name.</param>
    /// <returns><c>true</c>, if it may.</returns>
    public bool HasBuyerAccess(string loginName) =>
        this.Configuration.BuyerAccessFee <= 0
        || this.HasAccess(loginName)
        || this.Store.Read(d => Contains(d.BuyerAccessPaid, loginName));

    /// <summary>Records that an account paid an access fee.</summary>
    /// <param name="loginName">The account's login name.</param>
    /// <param name="seller"><c>true</c> for the seller access (selling and buying), <c>false</c> for buying only.</param>
    public void GrantAccess(string loginName, bool seller = true) =>
        this.Store.Mutate(d =>
        {
            var list = seller ? d.AccessPaid : d.BuyerAccessPaid;
            if (Contains(list, loginName))
            {
                return (false, false);
            }

            list.Add(loginName);
            return (true, true);
        });

    /// <summary>Returns whether an item (<c>group:number</c>) is banned from the market.</summary>
    /// <param name="group">Item group.</param>
    /// <param name="number">Item number.</param>
    /// <returns><c>true</c> if banned.</returns>
    public bool IsItemBanned(byte group, short number)
    {
        var key = $"{group}:{number}";
        return this.Configuration.BannedItems.Any(b => string.Equals(b?.Trim(), key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Computes the market fee and net seller payout for a gross sale price.</summary>
    /// <param name="price">Gross price.</param>
    /// <returns>Fee deducted and net payout.</returns>
    public (int FeeAmount, int NetAmount) CalculateFee(int price)
    {
        if (price <= 0)
        {
            return (0, 0);
        }

        var pct = Math.Clamp(this.Configuration.FeePercent, 0.0, 50.0);
        var fee = (int)Math.Floor(price * (pct / 100.0));
        var net = Math.Max(0, price - fee);
        return (fee, net);
    }

    /// <summary>Validates and creates an escrowed listing atomically.</summary>
    /// <param name="sellerLogin">Seller account login.</param>
    /// <param name="sellerCharacter">Seller character name.</param>
    /// <param name="item">Item snapshot.</param>
    /// <param name="currency">Price currency.</param>
    /// <param name="price">Asking price.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <param name="listing">Created listing when successful.</param>
    /// <returns>Result code.</returns>
    public MarketListResult CreateListing(
        string sellerLogin,
        string sellerCharacter,
        MarketItemSnapshot item,
        MarketCurrency currency,
        int price,
        DateTime utcNow,
        out MarketListing? listing)
    {
        listing = null;
        if (!this.Enabled)
        {
            return MarketListResult.Disabled;
        }

        if (!this.IsCurrencyAllowed(currency))
        {
            return MarketListResult.CurrencyDisabled;
        }

        if (price <= 0)
        {
            return MarketListResult.InvalidPrice;
        }

        if (this.IsItemBanned(item.Group, item.Number))
        {
            return MarketListResult.ItemBanned;
        }

        var maxListings = Math.Max(1, this.Configuration.MaxListingsPerAccount);
        var expiryHours = Math.Max(1, this.Configuration.ExpiryHours);
        var now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);

        var (outcome, created) = this.Store.Mutate(data =>
        {
            var activeCount = data.Listings.Count(l => string.Equals(l.SellerLogin, sellerLogin, StringComparison.OrdinalIgnoreCase));
            if (activeCount >= maxListings)
            {
                return (false, (MarketListResult.ListingLimitReached, (MarketListing?)null));
            }

            var entry = new MarketListing
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                SellerLogin = sellerLogin,
                SellerCharacter = sellerCharacter,
                Item = item,
                Currency = currency,
                Price = price,
                ListedAtUtc = now,
                ExpiresAtUtc = now.AddHours(expiryHours),
            };
            data.Listings.Add(entry);
            AddAudit(data, this.Configuration.MaxAuditEntries, new MarketAuditEntry
            {
                AtUtc = now,
                Action = "List",
                ActorLogin = sellerLogin,
                ListingId = entry.Id,
                ItemName = item.NameEn,
                ItemSerial = item.Serial,
                ItemValuable = item.Valuable,
                Currency = currency.ToString(),
                GrossAmount = price,
                Source = "game",
            });
            return (true, (MarketListResult.Success, entry));
        });

        listing = created;
        return outcome;
    }

    /// <summary>
    /// Atomically removes a listing from the active market for a buyer so concurrent threads/requests cannot double-buy.
    /// Call <see cref="RestoreClaimedListing"/> if buyer payment fails afterwards, or <see cref="FinalizePurchase"/> on payment success.
    /// </summary>
    /// <param name="buyerLogin">Buyer account login.</param>
    /// <param name="listingId">Target listing ID.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <returns>Claim result with listing, fee, and net amount.</returns>
    public MarketBuyClaim TryClaimForBuy(string buyerLogin, string listingId, DateTime utcNow)
    {
        if (!this.Enabled)
        {
            return new MarketBuyClaim(MarketClaimResult.Disabled, null, 0, 0);
        }

        var now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return this.Store.Mutate(data =>
        {
            var listing = data.Listings.FirstOrDefault(l => string.Equals(l.Id, listingId?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (listing is null || now >= listing.ExpiresAtUtc)
            {
                return (false, new MarketBuyClaim(MarketClaimResult.AlreadySoldOrMissing, null, 0, 0));
            }

            if (string.Equals(listing.SellerLogin, buyerLogin, StringComparison.OrdinalIgnoreCase))
            {
                return (false, new MarketBuyClaim(MarketClaimResult.CannotBuyOwnListing, null, 0, 0));
            }

            data.Listings.Remove(listing);
            var (fee, net) = this.CalculateFee(listing.Price);
            return (true, new MarketBuyClaim(MarketClaimResult.Claimed, listing, fee, net));
        });
    }

    /// <summary>Restores a previously claimed listing when buyer payment validation fails (rollback).</summary>
    /// <param name="listing">Claimed listing to restore.</param>
    public void RestoreClaimedListing(MarketListing listing)
    {
        this.Store.Mutate(data =>
        {
            if (data.Listings.Any(l => l.Id == listing.Id))
            {
                return (false, false);
            }

            data.Listings.Add(listing);
            return (true, true);
        });
    }

    /// <summary>
    /// Takes back a listing whose item never left the seller's bag (the listing step failed after the listing was
    /// stored). Nothing is delivered: the item is still where it was.
    /// </summary>
    /// <param name="listingId">The listing created for the failed step.</param>
    /// <returns><c>true</c> if the listing was still there and is now gone.</returns>
    public bool WithdrawListing(string listingId) =>
        this.Store.Mutate(data =>
        {
            var listing = data.Listings.FirstOrDefault(l => l.Id == listingId);
            var removed = data.Listings.RemoveAll(l => l.Id == listingId) > 0;
            if (removed && listing?.Item is { Serial: { } serial } item)
            {
                // K4: the List move was written with the listing; this one says it never went through.
                TraceMarketMove(
                    serial,
                    item.Valuable,
                    HNMO.Interfaces.ItemMoveKinds.MarketWithdrawn,
                    listing.SellerLogin,
                    null,
                    $"Listing {listing.Id} withdrawn: the fee or the save failed; the item stays with the seller",
                    DateTime.UtcNow);
            }

            return (removed, removed);
        });

    /// <summary>
    /// Completes a claimed purchase: queues purchased item for the buyer (if <paramref name="enqueueItemDelivery"/>),
    /// queues net Zen payout (when currency is Zen), and writes the audit log.
    /// </summary>
    /// <param name="buyerLogin">Buyer login.</param>
    /// <param name="claim">Claim result.</param>
    /// <param name="source">Origin (<c>game</c> or <c>website</c>).</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="enqueueItemDelivery">Whether to queue the item into <see cref="MarketStoreData.PendingDeliveries"/>.</param>
    /// <param name="enqueueZenPayout">Whether to queue Zen payout for the seller.</param>
    public void FinalizePurchase(
        string buyerLogin,
        MarketBuyClaim claim,
        string source,
        DateTime utcNow,
        bool enqueueItemDelivery,
        bool enqueueZenPayout)
    {
        var listing = claim.Listing!;
        var now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        this.Store.Mutate(data =>
        {
            if (enqueueItemDelivery)
            {
                data.PendingDeliveries.Add(new MarketPendingDelivery
                {
                    Id = $"buy:{listing.Id}",
                    RecipientLogin = buyerLogin,
                    Item = listing.Item,
                    Reason = "Purchased",
                    CreatedAtUtc = now,
                    ListingId = listing.Id,
                    PaidCurrency = listing.Currency,
                    PaidAmount = listing.Price,
                    SellerLogin = listing.SellerLogin,
                });
            }

            if (enqueueZenPayout && listing.Currency == MarketCurrency.Zen && claim.NetAmount > 0)
            {
                data.PendingZen.Add(new MarketPendingZen
                {
                    Id = $"zen:{listing.Id}",
                    SellerLogin = listing.SellerLogin,
                    NetZen = claim.NetAmount,
                    ListingId = listing.Id,
                    CreatedAtUtc = now,
                });
            }

            AddAudit(data, this.Configuration.MaxAuditEntries, new MarketAuditEntry
            {
                AtUtc = now,
                Action = "Buy",
                ActorLogin = buyerLogin,
                CounterpartyLogin = listing.SellerLogin,
                ListingId = listing.Id,
                ItemName = listing.Item.NameEn,
                ItemSerial = listing.Item.Serial,
                ItemValuable = listing.Item.Valuable,
                Currency = listing.Currency.ToString(),
                GrossAmount = listing.Price,
                FeeAmount = claim.FeeAmount,
                NetAmount = claim.NetAmount,
                Source = source,
            });
            return (true, true);
        });
    }

    /// <summary>Cancels a listing and returns the item to escrow delivery for the seller.</summary>
    /// <param name="actorLogin">Caller login (or admin).</param>
    /// <param name="listingId">Listing ID.</param>
    /// <param name="isAdmin">Bypass seller ownership check when triggered by an admin.</param>
    /// <param name="source">Origin (<c>game</c>, <c>website</c>, <c>admin</c>).</param>
    /// <param name="utcNow">UTC timestamp.</param>
    /// <returns><c>true</c> if canceled and moved to escrow delivery.</returns>
    public bool CancelListing(string actorLogin, string listingId, bool isAdmin, string source, DateTime utcNow)
    {
        var now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return this.Store.Mutate(data =>
        {
            var listing = data.Listings.FirstOrDefault(l => string.Equals(l.Id, listingId?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (listing is null)
            {
                return (false, false);
            }

            if (!isAdmin && !string.Equals(listing.SellerLogin, actorLogin, StringComparison.OrdinalIgnoreCase))
            {
                return (false, false);
            }

            data.Listings.Remove(listing);
            data.PendingDeliveries.Add(new MarketPendingDelivery
            {
                Id = $"cancel:{listing.Id}",
                RecipientLogin = listing.SellerLogin,
                Item = listing.Item,
                Reason = isAdmin ? "ReturnedByAdmin" : "Canceled",
                CreatedAtUtc = now,
            });
            AddAudit(data, this.Configuration.MaxAuditEntries, new MarketAuditEntry
            {
                AtUtc = now,
                Action = "Cancel",
                ActorLogin = actorLogin,
                CounterpartyLogin = listing.SellerLogin,
                ListingId = listing.Id,
                ItemName = listing.Item.NameEn,
                ItemSerial = listing.Item.Serial,
                ItemValuable = listing.Item.Valuable,
                Currency = listing.Currency.ToString(),
                GrossAmount = listing.Price,
                Source = source,
            });
            return (true, true);
        });
    }

    /// <summary>Moves expired listings back into seller escrow delivery.</summary>
    /// <param name="utcNow">Current UTC time.</param>
    /// <returns>Number of expired listings.</returns>
    public int ExpireDueListings(DateTime utcNow)
    {
        var now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return this.Store.Mutate(data =>
        {
            var expired = data.Listings.Where(l => now >= l.ExpiresAtUtc).ToList();
            if (expired.Count == 0)
            {
                return (false, 0);
            }

            foreach (var listing in expired)
            {
                data.Listings.Remove(listing);
                data.PendingDeliveries.Add(new MarketPendingDelivery
                {
                    Id = $"exp:{listing.Id}",
                    RecipientLogin = listing.SellerLogin,
                    Item = listing.Item,
                    Reason = "Expired",
                    CreatedAtUtc = now,
                });
                AddAudit(data, this.Configuration.MaxAuditEntries, new MarketAuditEntry
                {
                    AtUtc = now,
                    Action = "Expire",
                    ActorLogin = "system",
                    CounterpartyLogin = listing.SellerLogin,
                    ListingId = listing.Id,
                    ItemName = listing.Item.NameEn,
                    ItemSerial = listing.Item.Serial,
                    ItemValuable = listing.Item.Valuable,
                    Currency = listing.Currency.ToString(),
                    GrossAmount = listing.Price,
                    Source = "system",
                });
            }

            return (true, expired.Count);
        });
    }

    /// <summary>Peeks all pending item deliveries for an account.</summary>
    /// <param name="loginName">Account login name.</param>
    /// <returns>Pending deliveries.</returns>
    public IReadOnlyList<MarketPendingDelivery> PeekDeliveries(string loginName) =>
        this.Store.Read(data => data.PendingDeliveries
            .Where(d => string.Equals(d.RecipientLogin, loginName, StringComparison.OrdinalIgnoreCase))
            .ToList());

    /// <summary>
    /// Sends a pending delivery to another account instead (K3: a held item bound meanwhile goes back to the account
    /// which held it).
    /// </summary>
    /// <param name="deliveryId">Delivery ID.</param>
    /// <param name="recipientLogin">The new recipient; nothing changes when empty.</param>
    /// <param name="reason">The new reason.</param>
    public void RedirectDelivery(string deliveryId, string recipientLogin, string reason)
    {
        if (string.IsNullOrWhiteSpace(recipientLogin))
        {
            return;
        }

        this.Store.Mutate(data =>
        {
            var delivery = data.PendingDeliveries.FirstOrDefault(d => d.Id == deliveryId);
            if (delivery is null)
            {
                return (false, false);
            }

            delivery.RecipientLogin = recipientLogin;
            delivery.Reason = reason;
            return (true, true);
        });
    }

    /// <summary>
    /// K3: what the buyer paid for the purchase of <paramref name="delivery"/>: from the delivery, or (made before) from
    /// the audit log. <c>null</c> when it isn't a purchase or the payment can't be found.
    /// </summary>
    /// <param name="delivery">The delivery.</param>
    /// <returns>The payment.</returns>
    public MarketPurchasePayment? FindPurchasePayment(MarketPendingDelivery delivery)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        if (!string.Equals(delivery.Reason, "Purchased", StringComparison.Ordinal))
        {
            return null;
        }

        var listingId = !string.IsNullOrEmpty(delivery.ListingId)
            ? delivery.ListingId
            : delivery.Id.StartsWith("buy:", StringComparison.Ordinal) ? delivery.Id[4..] : string.Empty;
        if (delivery.PaidCurrency is { } currency && delivery.PaidAmount > 0)
        {
            return new MarketPurchasePayment(listingId, delivery.RecipientLogin, delivery.SellerLogin, currency, delivery.PaidAmount);
        }

        return this.Store.Read(data => data.AuditLog
            .Where(a => a.Action == "Buy" && a.ListingId == listingId && a.GrossAmount > 0)
            .Select(a => Enum.TryParse<MarketCurrency>(a.Currency, out var paid)
                ? new MarketPurchasePayment(listingId, delivery.RecipientLogin, a.CounterpartyLogin, paid, a.GrossAmount)
                : null)
            .FirstOrDefault(p => p is not null));
    }

    /// <summary>
    /// K3: settles a paid sale whose held item turned out bound, in one store change. It is undone inside the market
    /// only when that is complete: a Zen price whose seller payout (<c>zen:&lt;listing&gt;</c>) is still unclaimed. Then
    /// the payout is taken back, the buyer gets the price back as a payout of its own (<c>refund:&lt;listing&gt;</c>)
    /// and the item goes back to the account which held it. In every other case (a coin price, paid to the seller at the
    /// buy; a Zen payout already claimed; no payment found) nothing is refunded: the delivery and any unclaimed seller
    /// payout are frozen in a <see cref="MarketBoundAlert"/> for an admin, and the item stays held. Nothing here creates
    /// Zen or coins. Done once: the delivery is gone after it.
    /// </summary>
    /// <param name="deliveryId">The buyer's delivery.</param>
    /// <param name="payment">The payment, from <see cref="FindPurchasePayment"/>; <c>null</c> when unknown.</param>
    /// <param name="utcNow">The time.</param>
    /// <returns>What was done; <c>null</c> when the delivery was gone already.</returns>
    public MarketBoundResolution? ResolveBoundPurchase(string deliveryId, MarketPurchasePayment? payment, DateTime utcNow)
    {
        var now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return this.Store.Mutate(data =>
        {
            var delivery = data.PendingDeliveries.FirstOrDefault(d => d.Id == deliveryId);
            if (delivery is null)
            {
                return (false, (MarketBoundResolution?)null);
            }

            var listingId = payment?.ListingId ?? delivery.ListingId;
            // A payout marked by a running (or stopped) claim counts as claimed (MF-C): it is never taken back here.
            var payout = data.PendingZen.FirstOrDefault(z => !string.IsNullOrEmpty(listingId) && z.Id == $"zen:{listingId}" && z.ClaimId.Length == 0);
            var seller = new[] { payment?.SellerLogin, delivery.SellerLogin, payout?.SellerLogin, delivery.Item.HeldByLogin }.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? string.Empty;
            var holder = !string.IsNullOrWhiteSpace(delivery.Item.HeldByLogin) ? delivery.Item.HeldByLogin : seller;
            var reason = payment switch
            {
                null => "NoPaymentFound",
                { Currency: not MarketCurrency.Zen } => "CoinPrice",
                _ when payout is null => "PayoutClaimed",
                _ when string.IsNullOrWhiteSpace(holder) => "NoHolder",
                _ => string.Empty,
            };

            data.PendingDeliveries.Remove(delivery);
            if (reason.Length == 0)
            {
                data.PendingZen.Remove(payout!);
                data.PendingZen.Add(new MarketPendingZen
                {
                    Id = $"refund:{listingId}",
                    SellerLogin = payment!.BuyerLogin,
                    NetZen = (int)Math.Min(int.MaxValue, payment.Amount),
                    ListingId = listingId,
                    CreatedAtUtc = now,
                });
                data.PendingDeliveries.Add(new MarketPendingDelivery
                {
                    Id = $"bound-return:{listingId}",
                    RecipientLogin = holder,
                    Item = delivery.Item,
                    Reason = "ReturnedBound",
                    CreatedAtUtc = now,
                    ListingId = listingId,
                });
            }
            else
            {
                // Can't be undone inside the market: refund nothing, freeze the sale (the item stays held, and so does an
                // unclaimed seller payout) for an admin.
                if (payout is not null)
                {
                    data.PendingZen.Remove(payout);
                }

                data.BoundAlerts.Add(new MarketBoundAlert
                {
                    Id = delivery.Id,
                    ReasonCode = reason,
                    ListingId = listingId,
                    BuyerLogin = payment?.BuyerLogin ?? delivery.RecipientLogin,
                    SellerLogin = seller,
                    Currency = payment?.Currency,
                    Amount = payment?.Amount ?? 0,
                    AtUtc = now,
                    Delivery = delivery,
                    FrozenPayout = payout,
                    PayoutClaimedBy = reason is "CoinPrice" or "PayoutClaimed" ? seller : string.Empty,
                });
            }

            AddAudit(data, this.Configuration.MaxAuditEntries, new MarketAuditEntry
            {
                AtUtc = now,
                Action = reason.Length == 0 ? "BoundRefund" : "BoundFrozen",
                ActorLogin = delivery.RecipientLogin,
                CounterpartyLogin = seller,
                ListingId = listingId,
                ItemName = delivery.Item.NameEn,
                ItemSerial = delivery.Item.Serial,
                ItemValuable = delivery.Item.Valuable,
                Currency = payment?.Currency.ToString() ?? string.Empty,
                GrossAmount = (int)Math.Min(int.MaxValue, payment?.Amount ?? 0),
                Source = "game",
            });
            return (true, (MarketBoundResolution?)new MarketBoundResolution(reason.Length == 0, reason, payment?.BuyerLogin ?? delivery.RecipientLogin, seller, payment?.Currency, payment?.Amount ?? 0));
        });
    }

    /// <summary>Records that a claim is about to give the held item of a delivery (kept from the first try).</summary>
    /// <param name="deliveryId">The delivery.</param>
    /// <param name="utcNow">The time.</param>
    public void MarkGiveAttempt(string deliveryId, DateTime utcNow) => this.Store.Mutate(data =>
    {
        if (data.PendingDeliveries.FirstOrDefault(d => d.Id == deliveryId) is not { GiveAttemptedAtUtc: null } delivery)
        {
            return (false, false);
        }

        delivery.GiveAttemptedAtUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return (true, true);
    });

    /// <summary>Gets the paid sales frozen for an admin because their item was bound (K3).</summary>
    /// <returns>The alerts, open first.</returns>
    public IReadOnlyList<MarketBoundAlert> PeekBoundAlerts() => this.Store.Read(data => data.BoundAlerts.OrderBy(a => a.SettledAtUtc is not null).ThenByDescending(a => a.AtUtc).ToList());

    /// <summary>
    /// K3 (admin): gives the frozen item of an alert back to <paramref name="recipientLogin"/> (the account which held it,
    /// found by its id). Refused when the frozen payout was released to that same account: nobody gets both.
    /// </summary>
    /// <param name="alertId">The alert.</param>
    /// <param name="recipientLogin">The account's login.</param>
    /// <returns>What was done.</returns>
    public BoundAdminResult ReturnBoundAlertItem(string alertId, string recipientLogin)
    {
        if (string.IsNullOrWhiteSpace(recipientLogin))
        {
            return BoundAdminResult.NoRecipient;
        }

        return this.Store.Mutate(data =>
        {
            var alert = data.BoundAlerts.FirstOrDefault(a => a.Id == alertId);
            if (alert is null)
            {
                return (false, BoundAdminResult.NotFound);
            }

            if (alert.Delivery is not { } delivery)
            {
                return (false, BoundAdminResult.AlreadyDone);
            }

            var releasedTo = alert.PayoutReleasedTo.Length > 0 ? alert.PayoutReleasedTo : alert.PayoutReleased ? alert.SellerLogin : string.Empty;
            if (string.Equals(releasedTo, recipientLogin, StringComparison.OrdinalIgnoreCase))
            {
                return (false, BoundAdminResult.WouldGetBoth);
            }

            // SF-B: the seller has the payout by its own claim (or the coins at the buy): the item doesn't go back to the
            // seller while the alert is open; the admin settles the money by hand and marks it settled first.
            if (alert.SettledAtUtc is null && string.Equals(alert.PayoutClaimedBy, recipientLogin, StringComparison.OrdinalIgnoreCase))
            {
                return (false, BoundAdminResult.ClaimedByThem);
            }

            alert.Delivery = null;
            alert.ItemReturnedTo = recipientLogin;
            delivery.RecipientLogin = recipientLogin;
            delivery.Reason = "ReturnedByAdmin";
            delivery.Id = $"admin-return:{delivery.Id}";
            data.PendingDeliveries.Add(delivery);
            return (true, BoundAdminResult.Done);
        });
    }

    /// <summary>
    /// K3 (admin): releases the frozen Zen payout of an alert to its recipient. Refused when the item was returned to that
    /// same account: nobody gets both. The payout keeps its id, so its receipt pays it once.
    /// </summary>
    /// <param name="alertId">The alert.</param>
    /// <returns>What was done.</returns>
    public BoundAdminResult ReleaseBoundAlertPayout(string alertId) => this.Store.Mutate(data =>
    {
        var alert = data.BoundAlerts.FirstOrDefault(a => a.Id == alertId);
        if (alert is null)
        {
            return (false, BoundAdminResult.NotFound);
        }

        if (alert.FrozenPayout is not { } payout)
        {
            return (false, alert.PayoutReleased || alert.PayoutClaimedBy.Length > 0 ? BoundAdminResult.AlreadyDone : BoundAdminResult.NotFound);
        }

        if (string.Equals(alert.ItemReturnedTo, payout.SellerLogin, StringComparison.OrdinalIgnoreCase))
        {
            return (false, BoundAdminResult.WouldGetBoth);
        }

        alert.FrozenPayout = null;
        alert.PayoutReleased = true;
        alert.PayoutReleasedTo = payout.SellerLogin;
        payout.ClaimId = string.Empty;
        data.PendingZen.Add(payout);
        return (true, BoundAdminResult.Done);
    });

    /// <summary>K3 (admin): marks an alert settled (the admin settled the money by hand). What is still frozen stays frozen.</summary>
    /// <param name="alertId">The alert.</param>
    /// <param name="adminName">The admin.</param>
    /// <param name="utcNow">The time.</param>
    /// <returns>What was done.</returns>
    public BoundAdminResult SettleBoundAlert(string alertId, string adminName, DateTime utcNow) => this.Store.Mutate(data =>
    {
        var alert = data.BoundAlerts.FirstOrDefault(a => a.Id == alertId);
        if (alert is null)
        {
            return (false, BoundAdminResult.NotFound);
        }

        if (alert.SettledAtUtc is not null)
        {
            return (false, BoundAdminResult.AlreadyDone);
        }

        alert.SettledAtUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        alert.SettledBy = adminName ?? string.Empty;
        return (true, BoundAdminResult.Done);
    });

    /// <summary>
    /// K3 (MF-C): marks a Zen payout as being paid by <paramref name="claimId"/>, before it is paid, so a buyer's claim
    /// meanwhile sees it as claimed and can't undo the sale with it. A mark of a claim not running any more (the server
    /// stopped) is taken over, except that the payout of a sale frozen meanwhile is frozen with its alert instead (an admin
    /// releases it; its receipt pays it once).
    /// </summary>
    /// <param name="payoutId">The payout.</param>
    /// <param name="claimId">The claim, from <see cref="PayoutClaims.Begin"/>.</param>
    /// <returns><c>true</c>, if this claim may pay it now.</returns>
    public bool BeginZenClaim(string payoutId, string claimId) => this.Store.Mutate(data =>
    {
        var payout = data.PendingZen.FirstOrDefault(z => z.Id == payoutId);
        if (payout is null || (payout.ClaimId.Length > 0 && payout.ClaimId != claimId && PayoutClaims.IsRunning(payout.ClaimId)))
        {
            return (false, false);
        }

        if (payout.ClaimId.Length > 0 && FreezeIfPayoutOfFrozenSaleLocked(data, payout))
        {
            return (true, false);
        }

        payout.ClaimId = claimId;
        return (true, true);
    });

    /// <summary>
    /// K3 (MF-C, MF-D): ends the claim of a Zen payout. A paid one leaves the store. One certainly not paid keeps waiting,
    /// unmarked, except that the payout of a sale frozen meanwhile is frozen with its alert. One whose outcome isn't known
    /// keeps its mark: it counts as claimed, and the next claim settles it by its receipt.
    /// </summary>
    /// <param name="payoutId">The payout.</param>
    /// <param name="claimId">The claim.</param>
    /// <param name="outcome">How the payment ended.</param>
    public void EndZenClaim(string payoutId, string claimId, GiveOutcome outcome) => this.Store.Mutate(data =>
    {
        var payout = data.PendingZen.FirstOrDefault(z => z.Id == payoutId);
        if (payout is null || (payout.ClaimId.Length > 0 && payout.ClaimId != claimId))
        {
            return (false, false);
        }

        if (outcome == GiveOutcome.Given)
        {
            data.PendingZen.Remove(payout);
            return (true, true);
        }

        if (outcome == GiveOutcome.Unknown)
        {
            return (false, false);
        }

        if (!FreezeIfPayoutOfFrozenSaleLocked(data, payout))
        {
            payout.ClaimId = string.Empty;
        }

        return (true, true);
    });

    private static bool FreezeIfPayoutOfFrozenSaleLocked(MarketStoreData data, MarketPendingZen payout)
    {
        var alert = string.IsNullOrEmpty(payout.ListingId) || !payout.Id.StartsWith("zen:", StringComparison.Ordinal)
            ? null
            : data.BoundAlerts.FirstOrDefault(a => a.ListingId == payout.ListingId && a.FrozenPayout is null && !a.PayoutReleased);
        if (alert is null)
        {
            return false;
        }

        data.PendingZen.Remove(payout);
        payout.ClaimId = string.Empty;
        alert.FrozenPayout = payout;

        // It wasn't paid: the seller hasn't claimed it after all.
        alert.PayoutClaimedBy = string.Empty;
        return true;
    }

    /// <summary>
    /// K3 (SF-A): closes a Zen payout left marked by a claim which stopped, whose receipt shows it was paid. The payout of
    /// a frozen sale is recorded as claimed by the seller, so the admin page says so and the item doesn't go back to the
    /// seller as well.
    /// </summary>
    /// <param name="payoutId">The payout.</param>
    /// <param name="staleClaimId">The mark it was left with.</param>
    public void RecordStaleZenPaid(string payoutId, string staleClaimId) => this.Store.Mutate(data =>
    {
        var payout = data.PendingZen.FirstOrDefault(z => z.Id == payoutId && z.ClaimId == staleClaimId);
        if (payout is null)
        {
            return (false, false);
        }

        data.PendingZen.Remove(payout);
        if (data.BoundAlerts.FirstOrDefault(a => a.ListingId == payout.ListingId && payout.Id.StartsWith("zen:", StringComparison.Ordinal)) is { } alert)
        {
            alert.PayoutClaimedBy = payout.SellerLogin;
        }

        return (true, true);
    });

    /// <summary>
    /// K3: sets a delivery of a bound held item aside when there is nobody to give it back to (no holder recorded); it
    /// no longer blocks the recipient's claim. An admin returns it (<see cref="ReturnStuckDelivery"/>).
    /// </summary>
    /// <param name="deliveryId">The delivery.</param>
    /// <param name="reason">Why.</param>
    public void SetAsideBoundDelivery(string deliveryId, string reason)
    {
        this.Store.Mutate(data =>
        {
            var delivery = data.PendingDeliveries.FirstOrDefault(d => d.Id == deliveryId);
            if (delivery is null)
            {
                return (false, false);
            }

            data.PendingDeliveries.Remove(delivery);
            delivery.Reason = reason;
            data.StuckBoundDeliveries.Add(delivery);
            return (true, true);
        });
    }

    /// <summary>Gets the deliveries of bound held items set aside for an admin (K3).</summary>
    /// <returns>The deliveries.</returns>
    public IReadOnlyList<MarketPendingDelivery> PeekStuckDeliveries() => this.Store.Read(data => data.StuckBoundDeliveries.ToList());

    /// <summary>
    /// K3 (admin): gives a set-aside delivery back to <paramref name="recipientLogin"/> (the account which held the item,
    /// found by its id), as a pending delivery it claims in game.
    /// </summary>
    /// <param name="deliveryId">The set-aside delivery.</param>
    /// <param name="recipientLogin">The account's login.</param>
    /// <returns><c>true</c>, if it was moved.</returns>
    public bool ReturnStuckDelivery(string deliveryId, string recipientLogin)
    {
        if (string.IsNullOrWhiteSpace(recipientLogin))
        {
            return false;
        }

        return this.Store.Mutate(data =>
        {
            var delivery = data.StuckBoundDeliveries.FirstOrDefault(d => d.Id == deliveryId);
            if (delivery is null)
            {
                return (false, false);
            }

            data.StuckBoundDeliveries.Remove(delivery);
            delivery.RecipientLogin = recipientLogin;
            delivery.Reason = "ReturnedByAdmin";
            delivery.Id = $"admin-return:{delivery.Id}";
            data.PendingDeliveries.Add(delivery);
            return (true, true);
        });
    }

    /// <summary>Removes a delivered escrow item after placing it in the bag.</summary>
    /// <param name="deliveryId">Delivery ID.</param>
    public void CompleteDelivery(string deliveryId)
    {
        this.Store.Mutate(data =>
        {
            var removed = data.PendingDeliveries.RemoveAll(d => d.Id == deliveryId) > 0;
            return (removed, removed);
        });
    }

    /// <summary>Peeks pending Zen payouts for a seller.</summary>
    /// <param name="loginName">Seller login.</param>
    /// <returns>Pending Zen payouts.</returns>
    public IReadOnlyList<MarketPendingZen> PeekZenPayouts(string loginName) =>
        this.Store.Read(data => data.PendingZen
            .Where(z => string.Equals(z.SellerLogin, loginName, StringComparison.OrdinalIgnoreCase))
            .ToList());

    /// <summary>Marks a pending Zen payout as paid.</summary>
    /// <param name="payoutId">Payout ID.</param>
    public void CompleteZenPayout(string payoutId)
    {
        this.Store.Mutate(data =>
        {
            var removed = data.PendingZen.RemoveAll(z => z.Id == payoutId) > 0;
            return (removed, removed);
        });
    }

    private static void TraceMarketMove(Guid serial, bool valuable, string kind, string? actor, string? counterparty, string details, DateTime atUtc)
    {
        try
        {
            if (serial == Guid.Empty)
            {
                return;
            }

            HNMO.Interfaces.ItemTraceRegistry.RecordMove(
                new HNMO.Interfaces.ItemTraceEvent(
                    Guid.NewGuid(),
                    serial,
                    kind,
                    actor,
                    null,
                    counterparty,
                    null,
                    details,
                    new DateTimeOffset(DateTime.SpecifyKind(atUtc, DateTimeKind.Utc))),
                valuable);
        }
        catch
        {
            // Tracing never stops a market step.
        }
    }

    private static void AddAudit(MarketStoreData data, int cap, MarketAuditEntry entry)
    {
        data.AuditLog.Insert(0, entry);
        if (entry.ItemSerial is { } serial)
        {
            // K4: every market step of a valuable item goes into its trace (queued; no database call here).
            TraceMarketMove(
                serial,
                entry.ItemValuable,
                HNMO.Interfaces.ItemMoveKinds.Market,
                entry.ActorLogin,
                entry.CounterpartyLogin.Length > 0 ? entry.CounterpartyLogin : null,
                $"{entry.Action} listing {entry.ListingId}; {entry.GrossAmount} {entry.Currency}; via {entry.Source}",
                entry.AtUtc);
        }

        var max = Math.Max(10, cap);
        if (data.AuditLog.Count > max)
        {
            data.AuditLog.RemoveRange(max, data.AuditLog.Count - max);
        }
    }

    private static bool Contains(List<string> logins, string loginName) =>
        logins.Any(l => string.Equals(l, loginName, StringComparison.OrdinalIgnoreCase));
}
