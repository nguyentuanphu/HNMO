// <copyright file="ItemAuctionContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;

/// <summary>Currency used for an item auction (matches MarketCurrency values).</summary>
public enum AuctionCurrency
{
    /// <summary>In-game Zen.</summary>
    Zen = 0,

    /// <summary>WCoinC.</summary>
    WCoinC = 1,

    /// <summary>WCoinP.</summary>
    WCoinP = 2,

    /// <summary>Goblin Points.</summary>
    GoblinPoints = 3,
}

/// <summary>Lifecycle state of an item auction.</summary>
public enum AuctionStatus
{
    /// <summary>Open for bids.</summary>
    Active = 0,

    /// <summary>Ended with a winning bid; item and proceeds queued for delivery.</summary>
    Settled = 1,

    /// <summary>Cancelled by the seller while having zero bids.</summary>
    Cancelled = 2,

    /// <summary>Ended with zero bids; item queued for return to seller.</summary>
    ExpiredNoBids = 3,
}

/// <summary>Outcome of creating an auction.</summary>
public enum AuctionCreateStatus
{
    /// <summary>Created.</summary>
    Success = 0,

    /// <summary>Account already has the maximum number of active auctions.</summary>
    LimitReached = 1,

    /// <summary>Invalid price or duration.</summary>
    InvalidInput = 2,

    /// <summary>An active auction already exists for this item serial.</summary>
    DuplicateSerial = 3,

    /// <summary>Item has no valid held storage.</summary>
    InvalidItem = 4,
}

/// <summary>Outcome of placing a bid.</summary>
public enum AuctionBidStatus
{
    /// <summary>Bid accepted.</summary>
    Success = 0,

    /// <summary>Auction was not found.</summary>
    NotFound = 1,

    /// <summary>Auction is no longer active or already ended.</summary>
    Ended = 2,

    /// <summary>Seller cannot bid on their own auction.</summary>
    SelfBidForbidden = 3,

    /// <summary>Bidder is already the highest bidder.</summary>
    AlreadyHighestBidder = 4,

    /// <summary>Bid amount is below the required minimum.</summary>
    BidTooLow = 5,
}

/// <summary>Outcome of cancelling an auction.</summary>
public enum AuctionCancelStatus
{
    /// <summary>Cancelled.</summary>
    Success = 0,

    /// <summary>Auction was not found.</summary>
    NotFound = 1,

    /// <summary>Only the seller may cancel.</summary>
    NotSeller = 2,

    /// <summary>Auction already ended or was cancelled.</summary>
    NotActive = 3,

    /// <summary>Auction already has at least one bid.</summary>
    HasBids = 4,
}

/// <summary>Serializable snapshot of an escrowed auction item.</summary>
public sealed class AuctionItemDto
{
    /// <summary>Gets or sets the item group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the item level.</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets the durability.</summary>
    public byte Durability { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has skill.</summary>
    public bool Skill { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has luck.</summary>
    public bool Luck { get; set; }

    /// <summary>Gets or sets the additional option level.</summary>
    public byte OptionLevel { get; set; }

    /// <summary>Gets or sets the excellent options bitmask.</summary>
    public byte ExcellentOptions { get; set; }

    /// <summary>Gets or sets the English display name.</summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese display name.</summary>
    public string NameVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the held item storage id.</summary>
    public Guid StorageId { get; set; }

    /// <summary>Gets or sets the item serial.</summary>
    public Guid Serial { get; set; }

    /// <summary>Gets or sets the holding account id.</summary>
    public Guid HeldByAccountId { get; set; }

    /// <summary>Gets or sets the holding account login.</summary>
    public string HeldByLogin { get; set; } = string.Empty;
}

/// <summary>An item auction record.</summary>
public sealed class AuctionRecord
{
    /// <summary>Gets or sets the auction id.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the seller login name.</summary>
    public string SellerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the seller character name.</summary>
    public string SellerCharacter { get; set; } = string.Empty;

    /// <summary>Gets or sets the escrowed item snapshot.</summary>
    public AuctionItemDto Item { get; set; } = new();

    /// <summary>Gets or sets the bidding currency.</summary>
    public AuctionCurrency Currency { get; set; }

    /// <summary>Gets or sets the starting bid price.</summary>
    public int StartPrice { get; set; }

    /// <summary>Gets or sets the current highest bid (0 when no bids).</summary>
    public int CurrentBid { get; set; }

    /// <summary>Gets or sets the total number of bids placed.</summary>
    public int BidCount { get; set; }

    /// <summary>Gets or sets the current highest bidder login name.</summary>
    public string HighestBidderLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the current highest bidder character name.</summary>
    public string HighestBidderCharacter { get; set; } = string.Empty;

    /// <summary>Gets or sets the creation timestamp in UTC.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets the scheduled end timestamp in UTC.</summary>
    public DateTime EndsAtUtc { get; set; }

    /// <summary>Gets or sets the auction status.</summary>
    public AuctionStatus Status { get; set; }

    /// <summary>Gets or sets the optimistic concurrency version.</summary>
    public long Version { get; set; }
}

/// <summary>Result of placing a bid.</summary>
public sealed record AuctionBidResult(
    AuctionBidStatus Status,
    int RequiredMinimumBid,
    AuctionRecord? Auction,
    string PreviousBidderLogin,
    int PreviousBidAmount);

/// <summary>A pending item delivery from an ended or cancelled auction.</summary>
public sealed class AuctionDeliveryRecord
{
    /// <summary>Gets or sets the delivery id.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the auction id.</summary>
    public string AuctionId { get; set; } = string.Empty;

    /// <summary>Gets or sets the recipient login name.</summary>
    public string RecipientLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the item snapshot.</summary>
    public AuctionItemDto Item { get; set; } = new();

    /// <summary>Gets or sets the reason (<c>Won</c>, <c>Cancelled</c>, <c>Expired</c>).</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>Gets or sets the creation timestamp in UTC.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets when a claim attempt started.</summary>
    public DateTime? GiveAttemptedAtUtc { get; set; }
}

/// <summary>A pending currency payout (outbid refund or winning seller proceeds).</summary>
public sealed class AuctionPayoutRecord
{
    /// <summary>Gets or sets the payout id.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the auction id.</summary>
    public string AuctionId { get; set; } = string.Empty;

    /// <summary>Gets or sets the recipient login name.</summary>
    public string RecipientLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the currency.</summary>
    public AuctionCurrency Currency { get; set; }

    /// <summary>Gets or sets the net amount.</summary>
    public int Amount { get; set; }

    /// <summary>Gets or sets the reason (<c>SaleProceeds</c> or <c>OutbidRefund</c>).</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>Gets or sets the creation timestamp in UTC.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets the active claim token while a payout is in flight.</summary>
    public string ClaimId { get; set; } = string.Empty;
}

/// <summary>Durable store for per-season item auctions.</summary>
public interface IAuctionStore
{
    /// <summary>Ensures the backing schema exists.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task EnsureSchemaAsync(CancellationToken cancellationToken = default);

    /// <summary>Creates a new auction inside an existing database transaction when provided.</summary>
    /// <param name="connection">Active database connection, or <see langword="null"/> for store default.</param>
    /// <param name="transaction">Active database transaction, or <see langword="null"/>.</param>
    /// <param name="auction">The auction to create.</param>
    /// <param name="maxPerAccount">Maximum active auctions per seller.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The creation status.</returns>
    Task<AuctionCreateStatus> CreateAuctionInTxAsync(
        System.Data.Common.DbConnection? connection,
        System.Data.Common.DbTransaction? transaction,
        AuctionRecord auction,
        int maxPerAccount,
        CancellationToken cancellationToken = default) => this.CreateAuctionAsync(auction, maxPerAccount, cancellationToken);

    /// <summary>Checks whether an active auction already exists for <paramref name="serial"/>.</summary>
    /// <param name="serial">Item serial.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if an active auction holds this serial.</returns>
    Task<bool> HasActiveAuctionWithSerialAsync(Guid serial, CancellationToken cancellationToken = default) => Task.FromResult(false);

    /// <summary>Atomically places a bid inside an existing database transaction when provided.</summary>
    /// <param name="connection">Active database connection, or <see langword="null"/>.</param>
    /// <param name="transaction">Active database transaction, or <see langword="null"/>.</param>
    /// <param name="auctionId">Auction id.</param>
    /// <param name="bidderLogin">Bidder account login.</param>
    /// <param name="bidderCharacter">Bidder character name.</param>
    /// <param name="amount">Bid amount.</param>
    /// <param name="minStepAbsolute">Minimum absolute step.</param>
    /// <param name="minStepPercent">Minimum percentage step.</param>
    /// <param name="extensionSeconds">Last-minute extension seconds.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The bid result.</returns>
    Task<AuctionBidResult> PlaceBidInTxAsync(
        System.Data.Common.DbConnection? connection,
        System.Data.Common.DbTransaction? transaction,
        string auctionId,
        string bidderLogin,
        string bidderCharacter,
        int amount,
        int minStepAbsolute,
        int minStepPercent,
        int extensionSeconds,
        DateTime utcNow,
        CancellationToken cancellationToken = default) => this.PlaceBidAsync(auctionId, bidderLogin, bidderCharacter, amount, minStepAbsolute, minStepPercent, extensionSeconds, utcNow, cancellationToken);

    /// <summary>Completes and removes a pending item delivery inside an existing transaction, returning <see langword="true"/> if deleted.</summary>
    /// <param name="connection">Active database connection, or <see langword="null"/>.</param>
    /// <param name="transaction">Active database transaction, or <see langword="null"/>.</param>
    /// <param name="deliveryId">Delivery id.</param>
    /// <param name="recipientLogin">Expected recipient login.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if the delivery row was deleted.</returns>
    async Task<bool> CompleteDeliveryInTxAsync(
        System.Data.Common.DbConnection? connection,
        System.Data.Common.DbTransaction? transaction,
        string deliveryId,
        string recipientLogin,
        CancellationToken cancellationToken = default)
    {
        await this.CompleteDeliveryAsync(deliveryId, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Completes and removes a pending currency payout inside an existing transaction, returning <see langword="true"/> if deleted.</summary>
    /// <param name="connection">Active database connection, or <see langword="null"/>.</param>
    /// <param name="transaction">Active database transaction, or <see langword="null"/>.</param>
    /// <param name="payoutId">Payout id.</param>
    /// <param name="recipientLogin">Expected recipient login.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if the payout row was deleted.</returns>
    Task<bool> CompletePayoutInTxAsync(
        System.Data.Common.DbConnection? connection,
        System.Data.Common.DbTransaction? transaction,
        string payoutId,
        string recipientLogin,
        CancellationToken cancellationToken = default) => Task.FromResult(true);

    /// <summary>Creates a new auction if the seller is below <paramref name="maxPerAccount"/>.</summary>
    /// <param name="auction">The auction to create.</param>
    /// <param name="maxPerAccount">Maximum active auctions per seller.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The creation status.</returns>
    Task<AuctionCreateStatus> CreateAuctionAsync(AuctionRecord auction, int maxPerAccount, CancellationToken cancellationToken = default);

    /// <summary>Gets an auction by id.</summary>
    /// <param name="auctionId">Auction id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The auction, or <see langword="null"/>.</returns>
    Task<AuctionRecord?> GetAuctionAsync(string auctionId, CancellationToken cancellationToken = default);

    /// <summary>Lists active auctions ordered by soonest ending.</summary>
    /// <param name="limit">Maximum rows.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Active auctions.</returns>
    Task<IReadOnlyList<AuctionRecord>> ListActiveAuctionsAsync(int limit = 50, CancellationToken cancellationToken = default);

    /// <summary>Lists recent auctions (all statuses) for admin inspection.</summary>
    /// <param name="limit">Maximum rows.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Recent auctions.</returns>
    Task<IReadOnlyList<AuctionRecord>> ListRecentAuctionsAsync(int limit = 100, CancellationToken cancellationToken = default);

    /// <summary>Atomically places a bid, extends deadline if near end, and queues outbid refund.</summary>
    /// <param name="auctionId">Auction id.</param>
    /// <param name="bidderLogin">Bidder account login.</param>
    /// <param name="bidderCharacter">Bidder character name.</param>
    /// <param name="amount">Bid amount.</param>
    /// <param name="minStepAbsolute">Minimum absolute step.</param>
    /// <param name="minStepPercent">Minimum percentage step.</param>
    /// <param name="extensionSeconds">Last-minute extension seconds.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The bid result.</returns>
    Task<AuctionBidResult> PlaceBidAsync(
        string auctionId,
        string bidderLogin,
        string bidderCharacter,
        int amount,
        int minStepAbsolute,
        int minStepPercent,
        int extensionSeconds,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    /// <summary>Cancels an auction if and only if it is active, owned by <paramref name="sellerLogin"/>, and has 0 bids.</summary>
    /// <param name="auctionId">Auction id.</param>
    /// <param name="sellerLogin">Seller account login.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The cancellation status.</returns>
    Task<AuctionCancelStatus> CancelAuctionAsync(string auctionId, string sellerLogin, DateTime utcNow, CancellationToken cancellationToken = default);

    /// <summary>Settles all active auctions whose deadline has passed.</summary>
    /// <param name="utcNow">Current UTC time.</param>
    /// <param name="feePercent">Sale fee percentage.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of auctions settled or expired.</returns>
    Task<int> SettleDueAuctionsAsync(DateTime utcNow, double feePercent, CancellationToken cancellationToken = default);

    /// <summary>Lists pending item deliveries for <paramref name="recipientLogin"/>.</summary>
    /// <param name="recipientLogin">Recipient login.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Pending deliveries.</returns>
    Task<IReadOnlyList<AuctionDeliveryRecord>> PeekDeliveriesAsync(string recipientLogin, CancellationToken cancellationToken = default);

    /// <summary>Lists pending item deliveries across all accounts for admin inspection.</summary>
    /// <param name="limit">Maximum rows.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Pending deliveries.</returns>
    Task<IReadOnlyList<AuctionDeliveryRecord>> ListPendingDeliveriesAsync(int limit = 100, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<AuctionDeliveryRecord>>([]);

    /// <summary>Records that an item give attempt has started for crash-safe idempotency.</summary>
    /// <param name="deliveryId">Delivery id.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task MarkDeliveryAttemptAsync(string deliveryId, DateTime utcNow, CancellationToken cancellationToken = default);

    /// <summary>Completes and removes a pending item delivery.</summary>
    /// <param name="deliveryId">Delivery id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task CompleteDeliveryAsync(string deliveryId, CancellationToken cancellationToken = default);

    /// <summary>Lists pending currency payouts for <paramref name="recipientLogin"/>.</summary>
    /// <param name="recipientLogin">Recipient login.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Pending payouts.</returns>
    Task<IReadOnlyList<AuctionPayoutRecord>> PeekPayoutsAsync(string recipientLogin, CancellationToken cancellationToken = default);

    /// <summary>Marks a payout as being claimed by <paramref name="claimId"/>.</summary>
    /// <param name="payoutId">Payout id.</param>
    /// <param name="claimId">Claim token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if claimed exclusively.</returns>
    Task<bool> BeginPayoutClaimAsync(string payoutId, string claimId, CancellationToken cancellationToken = default);

    /// <summary>Finishes a payout claim: removes it on <paramref name="succeeded"/>, or releases the lock.</summary>
    /// <param name="payoutId">Payout id.</param>
    /// <param name="claimId">Claim token.</param>
    /// <param name="succeeded">Whether payout succeeded.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task EndPayoutClaimAsync(string payoutId, string claimId, bool succeeded, CancellationToken cancellationToken = default);

    /// <summary>Checks whether <paramref name="loginName"/> has active auctions, winning bids, or unclaimed deliveries/payouts (#935).</summary>
    /// <param name="loginName">Account login.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if the account has open auction exposure.</returns>
    Task<bool> HasOpenExposureForAccountAsync(string loginName, CancellationToken cancellationToken = default);
}

/// <summary>Shared computation helpers for auction bidding and fees.</summary>
public static class AuctionMath
{
    /// <summary>Computes the minimum valid next bid for <paramref name="auction"/>.</summary>
    /// <param name="auction">The auction.</param>
    /// <param name="minStepAbsolute">Minimum absolute step.</param>
    /// <param name="minStepPercent">Minimum percentage step.</param>
    /// <returns>Minimum valid bid.</returns>
    public static int ComputeRequiredMinimumBid(AuctionRecord auction, int minStepAbsolute, int minStepPercent)
    {
        ArgumentNullException.ThrowIfNull(auction);
        if (auction.BidCount == 0)
        {
            return Math.Max(1, auction.StartPrice);
        }

        var pctStep = (long)Math.Ceiling(auction.CurrentBid * (Math.Max(1, minStepPercent) / 100.0));
        var step = Math.Max(Math.Max(1, minStepAbsolute), pctStep);
        var next = (long)auction.CurrentBid + step;
        return next > int.MaxValue ? int.MaxValue : (int)next;
    }

    /// <summary>Computes the net seller proceeds after deducting <paramref name="feePercent"/>.</summary>
    /// <param name="grossAmount">Winning bid amount.</param>
    /// <param name="feePercent">Fee percentage.</param>
    /// <returns>Net amount.</returns>
    public static int ComputeNetProceeds(int grossAmount, double feePercent)
    {
        var clamped = Math.Clamp(feePercent, 0d, 50d);
        var fee = (long)Math.Floor(grossAmount * (clamped / 100d));
        return Math.Max(1, (int)Math.Max(0, grossAmount - fee));
    }
}

/// <summary>Registry for #935 account deletion guard callbacks from active auction stores.</summary>
public static class AuctionAccountGuardRegistry
{
    private static readonly object Gate = new();
    private static readonly List<Func<string, CancellationToken, Task<bool>>> Guards = [];

    /// <summary>Registers a guard callback.</summary>
    /// <param name="guard">Guard callback.</param>
    public static void Register(Func<string, CancellationToken, Task<bool>> guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        lock (Gate)
        {
            Guards.Add(guard);
        }
    }

    /// <summary>Checks whether any registered auction store has open exposure for <paramref name="loginName"/>.</summary>
    /// <param name="loginName">Account login.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if deletion must be blocked.</returns>
    public static async Task<bool> HasOpenExposureAsync(string loginName, CancellationToken cancellationToken = default)
    {
        List<Func<string, CancellationToken, Task<bool>>> snapshot;
        lock (Gate)
        {
            snapshot = [.. Guards];
        }

        foreach (var g in snapshot)
        {
            if (await g(loginName, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Process-wide registry for the active per-season <see cref="IAuctionStore"/>.</summary>
public static class AuctionStoreRegistry
{
    private static IAuctionStore? _current;

    /// <summary>Gets the configured <see cref="IAuctionStore"/>, if any.</summary>
    public static IAuctionStore? Current => Volatile.Read(ref _current);

    /// <summary>Configures the active <see cref="IAuctionStore"/> and registers its #935 deletion guard.</summary>
    /// <param name="store">The store.</param>
    public static void Configure(IAuctionStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        Volatile.Write(ref _current, store);
        AuctionAccountGuardRegistry.Register(store.HasOpenExposureForAccountAsync);
    }
}
