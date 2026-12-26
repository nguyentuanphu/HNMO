// <copyright file="InMemoryAuctionStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

using System.Threading;
using HNMO.Interfaces;

/// <summary>Thread-safe in-memory <see cref="IAuctionStore"/> for unit tests and non-PostgreSQL runs.</summary>
public sealed class InMemoryAuctionStore : IAuctionStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, AuctionRecord> _auctions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AuctionDeliveryRecord> _deliveries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AuctionPayoutRecord> _payouts = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <inheritdoc />
    public Task<AuctionCreateStatus> CreateAuctionAsync(AuctionRecord auction, int maxPerAccount, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auction);
        if (auction.StartPrice <= 0 || auction.EndsAtUtc <= auction.CreatedAtUtc)
        {
            return Task.FromResult(AuctionCreateStatus.InvalidInput);
        }

        if (auction.Item.StorageId == Guid.Empty)
        {
            return Task.FromResult(AuctionCreateStatus.InvalidItem);
        }

        lock (this._gate)
        {
            if (auction.Item.Serial != Guid.Empty && this._auctions.Values.Any(a =>
                a.Status == AuctionStatus.Active && a.Item.Serial == auction.Item.Serial))
            {
                return Task.FromResult(AuctionCreateStatus.DuplicateSerial);
            }

            var activeCount = this._auctions.Values.Count(a =>
                a.Status == AuctionStatus.Active
                && string.Equals(a.SellerLogin, auction.SellerLogin, StringComparison.OrdinalIgnoreCase));
            if (activeCount >= Math.Max(1, maxPerAccount))
            {
                return Task.FromResult(AuctionCreateStatus.LimitReached);
            }

            this._auctions[auction.Id] = CloneAuction(auction);
            return Task.FromResult(AuctionCreateStatus.Success);
        }
    }

    /// <inheritdoc />
    public Task<bool> HasActiveAuctionWithSerialAsync(Guid serial, CancellationToken cancellationToken = default)
    {
        if (serial == Guid.Empty)
        {
            return Task.FromResult(false);
        }

        lock (this._gate)
        {
            return Task.FromResult(this._auctions.Values.Any(a => a.Status == AuctionStatus.Active && a.Item.Serial == serial));
        }
    }

    /// <inheritdoc />
    public Task<AuctionRecord?> GetAuctionAsync(string auctionId, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            return Task.FromResult(this._auctions.TryGetValue(auctionId, out var a) ? CloneAuction(a) : null);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AuctionRecord>> ListActiveAuctionsAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            IReadOnlyList<AuctionRecord> result = this._auctions.Values
                .Where(a => a.Status == AuctionStatus.Active)
                .OrderBy(a => a.EndsAtUtc)
                .Take(Math.Max(1, limit))
                .Select(CloneAuction)
                .ToList();
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AuctionRecord>> ListRecentAuctionsAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            IReadOnlyList<AuctionRecord> result = this._auctions.Values
                .OrderByDescending(a => a.CreatedAtUtc)
                .Take(Math.Max(1, limit))
                .Select(CloneAuction)
                .ToList();
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<AuctionBidResult> PlaceBidAsync(
        string auctionId,
        string bidderLogin,
        string bidderCharacter,
        int amount,
        int minStepAbsolute,
        int minStepPercent,
        int extensionSeconds,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            if (!this._auctions.TryGetValue(auctionId, out var auction))
            {
                return Task.FromResult(new AuctionBidResult(AuctionBidStatus.NotFound, 0, null, string.Empty, 0));
            }

            if (auction.Status != AuctionStatus.Active || utcNow >= auction.EndsAtUtc)
            {
                return Task.FromResult(new AuctionBidResult(AuctionBidStatus.Ended, 0, CloneAuction(auction), string.Empty, 0));
            }

            if (string.Equals(auction.SellerLogin, bidderLogin, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new AuctionBidResult(AuctionBidStatus.SelfBidForbidden, 0, CloneAuction(auction), string.Empty, 0));
            }

            if (auction.BidCount > 0 && string.Equals(auction.HighestBidderLogin, bidderLogin, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new AuctionBidResult(AuctionBidStatus.AlreadyHighestBidder, 0, CloneAuction(auction), string.Empty, 0));
            }

            var minRequired = AuctionMath.ComputeRequiredMinimumBid(auction, minStepAbsolute, minStepPercent);
            if (amount < minRequired)
            {
                return Task.FromResult(new AuctionBidResult(AuctionBidStatus.BidTooLow, minRequired, CloneAuction(auction), string.Empty, 0));
            }

            var prevBidder = auction.HighestBidderLogin;
            var prevAmount = auction.CurrentBid;
            if (auction.BidCount > 0 && !string.IsNullOrWhiteSpace(prevBidder) && prevAmount > 0)
            {
                var refundId = Guid.NewGuid().ToString("N");
                this._payouts[refundId] = new AuctionPayoutRecord
                {
                    Id = refundId,
                    AuctionId = auction.Id,
                    RecipientLogin = prevBidder,
                    Currency = auction.Currency,
                    Amount = prevAmount,
                    Reason = "OutbidRefund",
                    CreatedAtUtc = utcNow,
                };
            }

            auction.CurrentBid = amount;
            auction.BidCount++;
            auction.HighestBidderLogin = bidderLogin;
            auction.HighestBidderCharacter = bidderCharacter;
            auction.Version++;
            if (extensionSeconds > 0 && (auction.EndsAtUtc - utcNow).TotalSeconds <= extensionSeconds)
            {
                var extended = utcNow.AddSeconds(extensionSeconds);
                if (extended > auction.EndsAtUtc)
                {
                    auction.EndsAtUtc = extended;
                }
            }

            return Task.FromResult(new AuctionBidResult(AuctionBidStatus.Success, minRequired, CloneAuction(auction), prevBidder, prevAmount));
        }
    }

    /// <inheritdoc />
    public Task<AuctionCancelStatus> CancelAuctionAsync(string auctionId, string sellerLogin, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            if (!this._auctions.TryGetValue(auctionId, out var auction))
            {
                return Task.FromResult(AuctionCancelStatus.NotFound);
            }

            if (!string.Equals(auction.SellerLogin, sellerLogin, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(AuctionCancelStatus.NotSeller);
            }

            if (auction.Status != AuctionStatus.Active)
            {
                return Task.FromResult(AuctionCancelStatus.NotActive);
            }

            if (auction.BidCount > 0)
            {
                return Task.FromResult(AuctionCancelStatus.HasBids);
            }

            auction.Status = AuctionStatus.Cancelled;
            auction.Version++;
            var deliveryId = Guid.NewGuid().ToString("N");
            this._deliveries[deliveryId] = new AuctionDeliveryRecord
            {
                Id = deliveryId,
                AuctionId = auction.Id,
                RecipientLogin = auction.SellerLogin,
                Item = auction.Item,
                Reason = "Cancelled",
                CreatedAtUtc = utcNow,
            };
            return Task.FromResult(AuctionCancelStatus.Success);
        }
    }

    /// <inheritdoc />
    public Task<int> SettleDueAuctionsAsync(DateTime utcNow, double feePercent, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            var settled = 0;
            foreach (var auction in this._auctions.Values.Where(a => a.Status == AuctionStatus.Active && a.EndsAtUtc <= utcNow).ToList())
            {
                if (auction.BidCount == 0 || string.IsNullOrWhiteSpace(auction.HighestBidderLogin))
                {
                    auction.Status = AuctionStatus.ExpiredNoBids;
                    auction.Version++;
                    var returnId = Guid.NewGuid().ToString("N");
                    this._deliveries[returnId] = new AuctionDeliveryRecord
                    {
                        Id = returnId,
                        AuctionId = auction.Id,
                        RecipientLogin = auction.SellerLogin,
                        Item = auction.Item,
                        Reason = "Expired",
                        CreatedAtUtc = utcNow,
                    };
                }
                else
                {
                    auction.Status = AuctionStatus.Settled;
                    auction.Version++;
                    var winId = Guid.NewGuid().ToString("N");
                    this._deliveries[winId] = new AuctionDeliveryRecord
                    {
                        Id = winId,
                        AuctionId = auction.Id,
                        RecipientLogin = auction.HighestBidderLogin,
                        Item = auction.Item,
                        Reason = "Won",
                        CreatedAtUtc = utcNow,
                    };

                    var net = AuctionMath.ComputeNetProceeds(auction.CurrentBid, feePercent);
                    var payId = Guid.NewGuid().ToString("N");
                    this._payouts[payId] = new AuctionPayoutRecord
                    {
                        Id = payId,
                        AuctionId = auction.Id,
                        RecipientLogin = auction.SellerLogin,
                        Currency = auction.Currency,
                        Amount = net,
                        Reason = "SaleProceeds",
                        CreatedAtUtc = utcNow,
                    };
                }

                settled++;
            }

            return Task.FromResult(settled);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AuctionDeliveryRecord>> PeekDeliveriesAsync(string recipientLogin, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            IReadOnlyList<AuctionDeliveryRecord> list = this._deliveries.Values
                .Where(d => string.Equals(d.RecipientLogin, recipientLogin, StringComparison.OrdinalIgnoreCase))
                .OrderBy(d => d.CreatedAtUtc)
                .ToList();
            return Task.FromResult(list);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AuctionDeliveryRecord>> ListPendingDeliveriesAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            IReadOnlyList<AuctionDeliveryRecord> list = this._deliveries.Values
                .OrderByDescending(d => d.CreatedAtUtc)
                .Take(Math.Max(1, limit))
                .ToList();
            return Task.FromResult(list);
        }
    }

    /// <inheritdoc />
    public Task MarkDeliveryAttemptAsync(string deliveryId, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            if (this._deliveries.TryGetValue(deliveryId, out var d))
            {
                d.GiveAttemptedAtUtc ??= utcNow;
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task CompleteDeliveryAsync(string deliveryId, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            this._deliveries.Remove(deliveryId);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> CompleteDeliveryInTxAsync(
        System.Data.Common.DbConnection? connection,
        System.Data.Common.DbTransaction? transaction,
        string deliveryId,
        string recipientLogin,
        CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            if (this._deliveries.TryGetValue(deliveryId, out var d)
                && string.Equals(d.RecipientLogin, recipientLogin, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(this._deliveries.Remove(deliveryId));
            }

            return Task.FromResult(false);
        }
    }

    /// <inheritdoc />
    public Task<bool> CompletePayoutInTxAsync(
        System.Data.Common.DbConnection? connection,
        System.Data.Common.DbTransaction? transaction,
        string payoutId,
        string recipientLogin,
        CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            if (this._payouts.TryGetValue(payoutId, out var p)
                && string.Equals(p.RecipientLogin, recipientLogin, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(this._payouts.Remove(payoutId));
            }

            return Task.FromResult(false);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AuctionPayoutRecord>> PeekPayoutsAsync(string recipientLogin, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            IReadOnlyList<AuctionPayoutRecord> list = this._payouts.Values
                .Where(p => string.Equals(p.RecipientLogin, recipientLogin, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.CreatedAtUtc)
                .ToList();
            return Task.FromResult(list);
        }
    }

    /// <inheritdoc />
    public Task<bool> HasOpenExposureForAccountAsync(string loginName, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            var hasActive = this._auctions.Values.Any(a =>
                a.Status == AuctionStatus.Active
                && (string.Equals(a.SellerLogin, loginName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(a.HighestBidderLogin, loginName, StringComparison.OrdinalIgnoreCase)));
            if (hasActive)
            {
                return Task.FromResult(true);
            }

            var hasDelivery = this._deliveries.Values.Any(d => string.Equals(d.RecipientLogin, loginName, StringComparison.OrdinalIgnoreCase));
            var hasPayout = this._payouts.Values.Any(p => string.Equals(p.RecipientLogin, loginName, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(hasDelivery || hasPayout);
        }
    }

    /// <inheritdoc />
    public Task DeleteAccountRowsAsync(string loginName, CancellationToken cancellationToken = default)
    {
        lock (this._gate)
        {
            var auctionIds = this._auctions.Values
                .Where(a => string.Equals(a.SellerLogin, loginName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(a.HighestBidderLogin, loginName, StringComparison.OrdinalIgnoreCase))
                .Select(a => a.Id)
                .ToList();
            foreach (var id in auctionIds)
            {
                this._auctions.Remove(id);
            }

            var deliveryIds = this._deliveries.Values
                .Where(d => string.Equals(d.RecipientLogin, loginName, StringComparison.OrdinalIgnoreCase))
                .Select(d => d.Id)
                .ToList();
            foreach (var id in deliveryIds)
            {
                this._deliveries.Remove(id);
            }

            var payoutIds = this._payouts.Values
                .Where(p => string.Equals(p.RecipientLogin, loginName, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Id)
                .ToList();
            foreach (var id in payoutIds)
            {
                this._payouts.Remove(id);
            }

            return Task.CompletedTask;
        }
    }

    private static AuctionRecord CloneAuction(AuctionRecord a) => new()
    {
        Id = a.Id,
        SellerLogin = a.SellerLogin,
        SellerCharacter = a.SellerCharacter,
        Item = a.Item,
        Currency = a.Currency,
        StartPrice = a.StartPrice,
        CurrentBid = a.CurrentBid,
        BidCount = a.BidCount,
        HighestBidderLogin = a.HighestBidderLogin,
        HighestBidderCharacter = a.HighestBidderCharacter,
        CreatedAtUtc = a.CreatedAtUtc,
        EndsAtUtc = a.EndsAtUtc,
        Status = a.Status,
        Version = a.Version,
    };
}
