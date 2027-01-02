// <copyright file="MarketPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Player-to-player Item Market with fee rules, expiry, durable recovery, and pending deliveries.</summary>
[Guid("A41D9B83-27F6-409C-B1E4-5C83D2F6E790")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MarketPlugIn_Name), Description = nameof(PlugInResources.MarketPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MarketPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<MarketConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <summary>Default section key inside the state store document.</summary>
    public const string SectionKey = "itemMarket";

    /// <summary>Default receipt re-check interval for unresolved pending purchases.</summary>
    public static readonly TimeSpan PendingPurchaseRecheckInterval = TimeSpan.FromMinutes(1);

    /// <summary>Duration after which an unresolved pending purchase is flagged for host attention.</summary>
    public static readonly TimeSpan PendingPurchaseHostAttentionThreshold = TimeSpan.FromMinutes(10);

    /// <summary>Maximum retry pause between pending coin payout attempts.</summary>
    public static readonly TimeSpan MaxCoinPayoutRetryBackoff = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <inheritdoc />
    public MarketConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <summary>Gets or sets a value indicating whether real player saves write atomic <see cref="AssetOperationRequest"/> receipts.</summary>
    public bool UseAssetOperationReceipts { get; set; }

    /// <summary>Gets or sets an optional hook used to persist player state before writing the market file.</summary>
    public Func<Player, bool>? SavePlayer { get; set; }

    /// <summary>Gets or sets an optional outcome-aware player save hook distinguishing definitive failure from unknown commit outcome.</summary>
    public Func<Player, string, ValueTask<MarketSaveOutcome>>? SavePlayerWithOutcome { get; set; }

    /// <summary>Gets or sets an optional durable receipt lookup hook used during recovery of unknown operations.</summary>
    public Func<string, ValueTask<MarketReceiptStatus>>? LookupReceiptAsync { get; set; }

    /// <summary>Gets or sets an optional seller coin payout callback keyed by (referenceId, sellerLogin, coinType, amount).</summary>
    public Func<string, string, CashShopCoinType, long, ValueTask<MarketSaveOutcome>>? GrantCoinsAsync { get; set; }

    /// <summary>Gets or sets an optional predicate detecting whether a listed item became bound before buyer payment.</summary>
    public Func<MarketListing, bool>? IsListingBoundCheck { get; set; }

    /// <summary>Gets or sets an optional predicate detecting whether a held delivery item became bound before claim delivery.</summary>
    public Func<MarketPendingDelivery, bool>? IsItemBoundCheck { get; set; }

    /// <summary>Gets or sets an optional predicate checking whether a held item still exists in holding storage (<c>true</c>=exists, <c>false</c>=gone, <c>null</c>=unknown).</summary>
    public Func<MarketPendingDelivery, bool?>? HoldingItemExistsCheck { get; set; }

    /// <summary>Gets or sets an optional opt-in price-band evaluator.</summary>
    public IPriceBandEvaluator? PriceBandEvaluator { get; set; }

    /// <summary>Gets or sets optional opt-in price-band options (default-OFF, Classic-off).</summary>
    public PriceBandOptions? PriceBandOptions { get; set; }

    /// <summary>Gets or sets an optional chronological recent-price provider used when <see cref="PriceBandOptions"/> is enabled.</summary>
    public Func<MarketListing, IReadOnlyList<long>>? RecentPricesProvider { get; set; }

    /// <summary>Gets the number of active or pending recovery checks triggered by this instance.</summary>
    public static MarketPlugIn? Find(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.FeaturePlugIns?.GetPlugIn<MarketPlugIn>();
    }

    /// <summary>Derives a deterministic <see cref="Guid"/> receipt operation identifier for a market operation reference.</summary>
    /// <param name="referenceId">The market operation reference string.</param>
    /// <returns>The deterministic operation identifier.</returns>
    public static Guid ToOperationId(string referenceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(referenceId);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("hnmo:market:" + referenceId.Trim()));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>Runs market recovery for the entering <paramref name="player"/> (pending access, listings, purchases, Zen claims, and coin payouts).</summary>
    /// <param name="player">The entering player.</param>
    /// <returns>The task.</returns>
    public static async ValueTask RecoverForPlayerAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var market = Find(player.GameContext);
        var login = player.Account?.LoginName;
        if (market is null || string.IsNullOrWhiteSpace(login))
        {
            return;
        }

        var logger = player.GameContext.LoggerFactory.CreateLogger<MarketPlugIn>();
        var cfg = market.Configuration ?? new MarketConfiguration();
        var now = player.GameContext.Clock.UtcNow;

        try
        {
            var state = market.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
            if (state is not null && market.LookupReceiptAsync is not null)
            {
                foreach (var pendingRef in state.PendingAccessRefs.ToList())
                {
                    if (state.PendingAccessRefOwners.TryGetValue(pendingRef, out var owner)
                        && string.Equals(owner, login, StringComparison.OrdinalIgnoreCase))
                    {
                        var isBuyerAccess = !pendingRef.EndsWith(":seller", StringComparison.Ordinal);
                        await market.ReconcileAccessPaymentAsync(player, pendingRef, isBuyerAccess).ConfigureAwait(false);
                    }
                }

                foreach (var listing in state.Listings.Where(l =>
                    l.Status == MarketListingStatus.PendingSave
                    && string.Equals(l.SellerLogin, login, StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    await market.ReconcilePendingListingAsync(listing.ReferenceId).ConfigureAwait(false);
                }

                if (state.PendingPurchases.Any(p =>
                    string.Equals(p.BuyerLogin, login, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(p.SellerLogin, login, StringComparison.OrdinalIgnoreCase)))
                {
                    await market.RecoverPendingPurchasesAsync(now).ConfigureAwait(false);
                }

                if (state.PendingZenClaims.Any(c =>
                    c.Claiming && !c.Paid && string.Equals(c.AccountLogin, login, StringComparison.OrdinalIgnoreCase)))
                {
                    await market.RecoverPendingZenClaimsAsync().ConfigureAwait(false);
                }
            }

            if (market.GrantCoinsAsync is not null
                && state?.PendingCoinPayouts.Any(p =>
                    !p.Granted && string.Equals(p.SellerLogin, login, StringComparison.OrdinalIgnoreCase)) is true)
            {
                await market.RetryPendingCoinPayoutsAsync(now).ConfigureAwait(false);
            }

            await player.RunPersistenceExclusiveAsync(() => player.ApplyCoinGrantsAsync()).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Login must proceed even if a transient market recovery error occurs.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Market login recovery failed for {Login}.", login);
        }
    }

    /// <summary>Computes the growing retry pause for a failed coin payout attempt, capped at 5 minutes.</summary>
    /// <param name="attemptCount">1-based attempt number that just failed.</param>
    /// <returns>The delay before the next retry.</returns>
    public static TimeSpan ComputeCoinPayoutBackoff(int attemptCount)
    {
        var minutes = Math.Min(5, Math.Pow(2, Math.Clamp(attemptCount - 1, 0, 3)));
        return TimeSpan.FromMinutes(minutes);
    }

    /// <summary>Trims only finished entries from <see cref="MarketState.History"/> to <paramref name="maxAuditEntries"/>, keeping open entries and all receipts intact.</summary>
    /// <param name="state">The market state.</param>
    /// <param name="maxAuditEntries">Configured maximum audit history length.</param>
    public static void TrimHistory(MarketState state, int maxAuditEntries)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.History.Count == 0)
        {
            return;
        }

        var limit = Math.Max(0, maxAuditEntries);
        var openCount = state.History.Count(IsOpenHistoryEntry);
        var allowedFinished = Math.Max(0, limit - openCount);
        var finishedIndices = new List<int>();
        for (var i = 0; i < state.History.Count; i++)
        {
            if (!IsOpenHistoryEntry(state.History[i]))
            {
                finishedIndices.Add(i);
            }
        }

        var overflow = finishedIndices.Count - allowedFinished;
        if (overflow <= 0)
        {
            return;
        }

        // Oldest finished entries are removed first; open entries and receipts are never removed.
        foreach (var index in finishedIndices.Take(overflow).OrderByDescending(i => i))
        {
            state.History.RemoveAt(index);
        }
    }

    /// <summary>Wires default durable receipt lookup and idempotent coin grant hooks for a running server when custom hooks are not already assigned.</summary>
    /// <param name="persistenceContextProvider">Persistence provider used to open fresh contexts for durable reads and grants.</param>
    /// <param name="configuration">Game configuration passed when creating fresh player contexts.</param>
    /// <param name="clock">Server clock for coin grant timestamps.</param>
    /// <param name="realm">The realm owning this market instance.</param>
    /// <param name="loggerFactory">Logger factory for diagnostics.</param>
    /// <param name="stateStore">Optional backing state store to attach.</param>
    public void WireDefaultHooks(
        IPersistenceContextProvider persistenceContextProvider,
        GameConfiguration configuration,
        IClock clock,
        RealmKind realm,
        ILoggerFactory loggerFactory,
        IHnmoStateStore? stateStore = null)
    {
        ArgumentNullException.ThrowIfNull(persistenceContextProvider);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        if (stateStore is not null && ReferenceEquals(this.StateStore, HnmoStateStore.Shared))
        {
            this.StateStore = stateStore;
        }

        var logger = loggerFactory.CreateLogger<MarketPlugIn>();
        this.UseAssetOperationReceipts = true;
        this.LookupReceiptAsync ??= referenceId => this.LookupDurableReceiptAsync(persistenceContextProvider, configuration, referenceId, logger);
        this.GrantCoinsAsync ??= (referenceId, sellerLogin, coinType, amount) => GrantDurableCoinsAsync(persistenceContextProvider, configuration, clock, realm, referenceId, sellerLogin, coinType, amount, logger);
    }

    /// <summary>Runs one maintenance pass: listing expiry, pending purchase recovery, pending coin payouts, and pending Zen claims.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="logger">Optional logger for diagnostics.</param>
    /// <returns>The task.</returns>
    public async ValueTask RunMaintenanceAsync(IGameContext context, DateTime nowUtc, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var log = logger ?? context.LoggerFactory.CreateLogger<MarketPlugIn>();

        try
        {
            _ = this.ExpireListings(nowUtc);
        }
#pragma warning disable CA1031 // One failing maintenance step must not stop the remaining recovery steps.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.LogError(ex, "Market ExpireListings failed.");
        }

        try
        {
            _ = await this.RecoverPendingPurchasesAsync(nowUtc).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // One failing maintenance step must not stop the remaining recovery steps.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.LogError(ex, "Market RecoverPendingPurchasesAsync failed.");
        }

        try
        {
            _ = await this.RetryPendingCoinPayoutsAsync(nowUtc).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // One failing maintenance step must not stop the remaining recovery steps.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.LogError(ex, "Market RetryPendingCoinPayoutsAsync failed.");
        }

        try
        {
            _ = await this.RecoverPendingZenClaimsAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // One failing maintenance step must not stop the remaining recovery steps.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.LogError(ex, "Market RecoverPendingZenClaimsAsync failed.");
        }
    }

    /// <summary>Computes the seller net payout, applying <see cref="PriceBandEvaluator"/> only when enabled for the realm and configured with price history.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="cfg">The market configuration.</param>
    /// <param name="listing">The listing being purchased.</param>
    /// <returns>The net payout owed to the seller.</returns>
    public long ComputeNetPayout(IGameContext gameContext, MarketConfiguration cfg, MarketListing listing)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(listing);

        if (this.PriceBandEvaluator is { } evaluator
            && this.PriceBandOptions is { } options
            && options.IsEnabledForSeason(SeasonRegistry.ToFeatureSeasonKey(gameContext.Realm))
            && this.RecentPricesProvider is { } provider)
        {
            var history = provider(listing) ?? [];
            return Math.Max(0, evaluator.Evaluate(listing.Price, history, options).NetAmount);
        }

        return Math.Max(0, listing.Price - (long)Math.Round(listing.Price * (Math.Clamp(cfg.FeePercent, 0, 100) / 100.0), MidpointRounding.AwayFromZero));
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MarketConfiguration();

    /// <summary>Lists the exact item located at <paramref name="slot"/> in <paramref name="player"/>'s inventory asynchronously.</summary>
    public async ValueTask<(bool Success, string Error)> CreateListingAtSlotAsync(Player player, byte slot, string currency, long price)
    {
        var result = new MarketOpResult();
        await player.RunPersistenceExclusiveAsync(() => this.CreateListingAtSlotCoreAsync(player, slot, currency, price, result, requireSync: false)).ConfigureAwait(false);
        if (result.Success)
        {
            ActivityLogEmitter.EmitMarketEvent(
                player,
                "CreateListingAtSlot",
                $"List slot {slot}",
                details: $"Price={result.Price};Currency={result.Currency};Slot={slot}",
                itemSerial: result.Serial);
        }

        return (result.Success, result.Error);
    }

    /// <summary>Refuses synchronous execution before mutating any state; callers must use <see cref="CreateListingAtSlotAsync"/>.</summary>
    public bool TryCreateListingAtSlot(Player player, byte slot, string currency, long price, out string error)
    {
        error = "asyncOperationRequired";
        return false;
    }

    /// <summary>Lists an item summary in the market asynchronously.</summary>
    public async ValueTask<(bool Success, string Error)> CreateListingAsync(Player player, byte group, short number, byte level, string currency, long price)
    {
        var result = new MarketOpResult();
        await player.RunPersistenceExclusiveAsync(() => this.CreateListingCoreAsync(player, group, number, level, currency, price, result, requireSync: false)).ConfigureAwait(false);
        if (result.Success)
        {
            ActivityLogEmitter.EmitMarketEvent(player, "CreateListing", $"List {group}:{number} +{level}", details: $"{price} {currency}");
        }

        return (result.Success, result.Error);
    }

    /// <summary>Refuses synchronous execution before mutating any state; callers must use <see cref="CreateListingAsync"/>.</summary>
    public bool TryCreateListing(Player player, byte group, short number, byte level, string currency, long price, out string error)
    {
        error = "asyncOperationRequired";
        return false;
    }

    /// <summary>Pays the one-time seller or buyer market access fee asynchronously.</summary>
    public async ValueTask<(bool Success, string Error)> PayAccessAsync(Player player, bool isBuyer)
    {
        var result = new MarketOpResult();
        await player.RunPersistenceExclusiveAsync(() => this.PayAccessCoreAsync(player, isBuyer, result, requireSync: false)).ConfigureAwait(false);
        return (result.Success, result.Error);
    }

    /// <summary>Refuses synchronous execution before mutating any state; callers must use <see cref="PayAccessAsync"/>.</summary>
    public bool TryPayAccess(Player player, bool isBuyer, out string error)
    {
        error = "asyncOperationRequired";
        return false;
    }

    /// <summary>Reconciles an unknown-outcome access fee payment against its durable receipt.</summary>
    public async ValueTask<MarketReceiptStatus> ReconcileAccessPaymentAsync(Player player, string referenceId, bool isBuyer)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is not { } account || string.IsNullOrWhiteSpace(referenceId) || this.LookupReceiptAsync is null)
        {
            return MarketReceiptStatus.Unknown;
        }

        var status = await this.LookupReceiptAsync(referenceId).ConfigureAwait(false);
        if (status == MarketReceiptStatus.Confirmed)
        {
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                if (state.AppliedOperationRefs.Add(referenceId))
                {
                    if (isBuyer)
                    {
                        state.BuyerAccessPaid.Add(account.LoginName);
                    }
                    else
                    {
                        state.SellerAccessPaid.Add(account.LoginName);
                        state.BuyerAccessPaid.Add(account.LoginName);
                    }
                }

                state.PendingAccessRefs.Remove(referenceId);
                state.PendingAccessRefOwners.Remove(referenceId);
                return state;
            });
        }
        else if (status == MarketReceiptStatus.Absent)
        {
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                state.PendingAccessRefs.Remove(referenceId);
                state.PendingAccessRefOwners.Remove(referenceId);
                return state;
            });
        }

        return status;
    }

    /// <summary>Reconciles a <see cref="MarketListingStatus.PendingSave"/> listing against its durable receipt.</summary>
    public async ValueTask<MarketReceiptStatus> ReconcilePendingListingAsync(string referenceId)
    {
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (string.IsNullOrWhiteSpace(referenceId) || this.LookupReceiptAsync is null)
        {
            return MarketReceiptStatus.Unknown;
        }

        var status = await this.LookupReceiptAsync(referenceId).ConfigureAwait(false);
        if (status == MarketReceiptStatus.Unknown)
        {
            return MarketReceiptStatus.Unknown;
        }

        this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new MarketState();
            var match = state.Listings.FirstOrDefault(l => string.Equals(l.ReferenceId, referenceId, StringComparison.Ordinal) && l.Status == MarketListingStatus.PendingSave);
            if (match is null)
            {
                return state;
            }

            if (status == MarketReceiptStatus.Confirmed)
            {
                match.Status = MarketListingStatus.Active;
                state.AppliedOperationRefs.Add(referenceId);
            }
            else
            {
                state.Listings.Remove(match);
            }

            return state;
        });

        return status;
    }

    /// <summary>Purchases an active market listing for <paramref name="buyer"/> asynchronously.</summary>
    public async ValueTask<(bool Success, string Error)> BuyListingAsync(Player buyer, string listingId)
    {
        var result = new MarketOpResult();
        await buyer.RunPersistenceExclusiveAsync(() => this.BuyListingCoreAsync(buyer, listingId, result, requireSync: false)).ConfigureAwait(false);
        if (result.Success)
        {
            ActivityLogEmitter.EmitMarketEvent(
                buyer,
                "BuyListing",
                $"Buy {listingId}",
                zenChange: string.Equals(result.Currency, "Zen", StringComparison.OrdinalIgnoreCase) ? -result.Price : 0,
                details: $"Listing={listingId};Price={result.Price};Currency={result.Currency}",
                itemSerial: result.Serial);
        }

        return (result.Success, result.Error);
    }

    /// <summary>Refuses synchronous execution before mutating any state; callers must use <see cref="BuyListingAsync"/>.</summary>
    public bool TryBuyListing(Player buyer, string listingId, out string error)
    {
        error = "asyncOperationRequired";
        return false;
    }

    /// <summary>Cancels a listing owned by <paramref name="seller"/> and returns the item to inventory (or pending deliveries if bag is full).</summary>
    public async ValueTask<(bool Success, string Error)> CancelListingAsync(Player seller, string listingId)
    {
        var result = new MarketOpResult();
        await seller.RunPersistenceExclusiveAsync(() => this.CancelListingCoreAsync(seller, listingId, result, requireSync: false)).ConfigureAwait(false);
        if (result.Success)
        {
            ActivityLogEmitter.EmitMarketEvent(
                seller,
                "CancelListing",
                $"Cancel {listingId}",
                details: $"Listing={listingId}",
                itemSerial: result.Serial);
        }

        return (result.Success, result.Error);
    }

    /// <summary>Refuses synchronous execution before mutating any state; callers must use <see cref="CancelListingAsync"/>.</summary>
    public bool TryCancelListing(Player seller, string listingId, out string error)
    {
        error = "asyncOperationRequired";
        return false;
    }

    /// <summary>Moves expired <see cref="MarketListingStatus.Active"/> listings into each seller's durable pending delivery list.</summary>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>The number of expired listings moved to pending deliveries.</returns>
    public int ExpireListings(DateTime nowUtc)
    {
        var cfg = this.Configuration ?? new MarketConfiguration();
        var moved = 0;
        this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new MarketState();
            var expired = state.Listings
                .Where(l => l.Status == MarketListingStatus.Active && l.ExpiresAtUtc <= nowUtc)
                .ToList();
            foreach (var listing in expired)
            {
                state.Listings.Remove(listing);
                state.PendingDeliveries.Add(CreateDelivery(listing, listing.SellerLogin, listing.SellerLogin, "expire", nowUtc));
                moved++;
            }

            return state;
        });

        return moved;
    }

    /// <summary>Claims pending item deliveries into <paramref name="player"/>'s inventory with bound and holding-storage guards.</summary>
    public async ValueTask<(bool Success, int DeliveredCount, int FrozenCount, string Error)> ClaimDeliveriesAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var outcome = await player.RunPersistenceExclusiveAsync(() => this.ClaimDeliveriesCoreAsync(player)).ConfigureAwait(false);
        if (outcome.DeliveredCount > 0)
        {
            ActivityLogEmitter.EmitMarketEvent(player, "ClaimDeliveries", $"Claimed {outcome.DeliveredCount} delivery item(s)", details: $"Delivered={outcome.DeliveredCount};Frozen={outcome.FrozenCount}");
        }

        return outcome;
    }

    /// <summary>Claims pending Zen and coin proceeds into <paramref name="player"/>'s balances.</summary>
    public bool TryClaimPending(Player player, out long claimedZen, out string error)
        => this.TryClaimPending(player, out claimedZen, out _, out error);

    /// <summary>Claims pending Zen and coin proceeds into <paramref name="player"/>'s balances asynchronously.</summary>
    public async ValueTask<(bool Success, long ClaimedZen, PendingCoinBalance ClaimedCoins, string Error)> ClaimPendingAsync(Player player)
    {
        var result = new MarketOpResult();
        await player.RunPersistenceExclusiveAsync(() => this.ClaimPendingCoreAsync(player, result, requireSync: false)).ConfigureAwait(false);
        if (result.Success && (result.ClaimedZen > 0 || result.ClaimedCoins.WCoinC > 0 || result.ClaimedCoins.WCoinP > 0 || result.ClaimedCoins.GoblinPoints > 0))
        {
            ActivityLogEmitter.EmitMarketEvent(
                player,
                "ClaimPending",
                "Claim market proceeds",
                zenChange: result.ClaimedZen,
                details: $"WCoinC={result.ClaimedCoins.WCoinC};WCoinP={result.ClaimedCoins.WCoinP};GoblinPoints={result.ClaimedCoins.GoblinPoints}");
        }

        return (result.Success, result.ClaimedZen, result.ClaimedCoins, result.Error);
    }

    /// <summary>Refuses synchronous execution before mutating any state; callers must use <see cref="ClaimPendingAsync"/>.</summary>
    public bool TryClaimPending(Player player, out long claimedZen, out PendingCoinBalance claimedCoins, out string error)
    {
        claimedZen = 0;
        claimedCoins = new PendingCoinBalance();
        error = "asyncOperationRequired";
        return false;
    }

    /// <summary>Returns all unresolved <see cref="MarketPendingPurchase"/> entries with host-attention flags (never auto-resolved by age).</summary>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>Diagnostic views of open pending purchases.</returns>
    public IReadOnlyList<MarketPendingPurchaseHostView> GetOpenPendingPurchasesForHost(DateTime nowUtc)
    {
        var cfg = this.Configuration ?? new MarketConfiguration();
        var state = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        if (state is null || state.PendingPurchases.Count == 0)
        {
            return [];
        }

        return
        [
            .. state.PendingPurchases.Select(p => new MarketPendingPurchaseHostView(
                p.ReferenceId,
                p.ListingId,
                p.BuyerLogin,
                p.SellerLogin,
                p.Currency,
                p.Price,
                p.CreatedAtUtc,
                p.NextCheckAtUtc,
                nowUtc - p.CreatedAtUtc > PendingPurchaseHostAttentionThreshold)),
        ];
    }

    /// <summary>Returns all ungranted durable seller coin payouts visible to the host.</summary>
    /// <returns>Ungranted pending coin payouts.</returns>
    public IReadOnlyList<MarketPendingCoinPayout> GetOpenPendingCoinPayouts()
    {
        var cfg = this.Configuration ?? new MarketConfiguration();
        var state = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        if (state is null || state.PendingCoinPayouts.Count == 0)
        {
            return [];
        }

        return [.. state.PendingCoinPayouts.Where(p => !p.Granted)];
    }

    /// <summary>Recovers in-flight <see cref="MarketPendingPurchase"/> reservations strictly from durable receipt proof.</summary>
    /// <param name="nowUtc">Optional current UTC timestamp.</param>
    /// <returns>The number of pending purchases settled (confirmed or restored).</returns>
    public async ValueTask<int> RecoverPendingPurchasesAsync(DateTime? nowUtc = null)
    {
        var cfg = this.Configuration ?? new MarketConfiguration();
        var now = nowUtc ?? DateTime.UtcNow;
        if (this.LookupReceiptAsync is null)
        {
            return 0;
        }

        var stateSnapshot = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        if (stateSnapshot is null || stateSnapshot.PendingPurchases.Count == 0)
        {
            return 0;
        }

        var settled = 0;
        foreach (var pending in stateSnapshot.PendingPurchases.ToList())
        {
            if (pending.NextCheckAtUtc is { } nextCheck && now < nextCheck)
            {
                continue;
            }

            var status = await this.LookupReceiptAsync(pending.ReferenceId).ConfigureAwait(false);
            if (status == MarketReceiptStatus.Unknown)
            {
                // Time alone never resolves a PendingPurchase; schedule the next proof check in 1 minute.
                this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
                {
                    var state = existing ?? new MarketState();
                    var current = state.PendingPurchases.FirstOrDefault(p => string.Equals(p.ReferenceId, pending.ReferenceId, StringComparison.Ordinal));
                    if (current is not null)
                    {
                        current.NextCheckAtUtc = now + PendingPurchaseRecheckInterval;
                    }

                    TrimHistory(state, cfg.MaxAuditEntries);
                    return state;
                });
                continue;
            }

            MarketPendingCoinPayout? payoutToAttempt = null;
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                var current = state.PendingPurchases.FirstOrDefault(p => string.Equals(p.ReferenceId, pending.ReferenceId, StringComparison.Ordinal));
                if (current is null)
                {
                    return state;
                }

                var listing = state.Listings.FirstOrDefault(l => string.Equals(l.Id, current.ListingId, StringComparison.OrdinalIgnoreCase));
                state.PendingPurchases.Remove(current);
                if (status == MarketReceiptStatus.Confirmed)
                {
                    if (state.AppliedOperationRefs.Add(current.ReferenceId) && listing is not null)
                    {
                        state.Listings.Remove(listing);
                        state.PendingDeliveries.Add(CreateDelivery(listing, current.BuyerLogin, listing.SellerLogin, "purchase", now, current.ReferenceId));
                        payoutToAttempt = QueueSellerPayout(state, listing, current.NetPayout, current.ReferenceId, now);
                    }
                    else if (listing is not null)
                    {
                        state.Listings.Remove(listing);
                    }
                }
                else
                {
                    // Proof confirms no buyer payment receipt exists -> restore listing to Active (or seller claim list if expired).
                    if (listing is not null)
                    {
                        listing.PendingBuyerLogin = null;
                        listing.PendingPurchaseRef = null;
                        if (listing.ExpiresAtUtc <= now)
                        {
                            state.Listings.Remove(listing);
                            state.PendingDeliveries.Add(CreateDelivery(listing, listing.SellerLogin, listing.SellerLogin, "expire", now));
                        }
                        else
                        {
                            listing.Status = MarketListingStatus.Active;
                        }
                    }
                }

                TrimHistory(state, cfg.MaxAuditEntries);
                settled++;
                return state;
            });

            if (payoutToAttempt is not null)
            {
                await this.TryGrantCoinPayoutAsync(cfg, payoutToAttempt, now).ConfigureAwait(false);
            }
        }

        return settled;
    }

    /// <summary>Retries all due ungranted durable seller coin payouts without end using growing backoff capped at 5 minutes.</summary>
    /// <param name="nowUtc">Optional current UTC timestamp.</param>
    /// <returns>The number of payouts successfully granted.</returns>
    public async ValueTask<int> RetryPendingCoinPayoutsAsync(DateTime? nowUtc = null)
    {
        if (this.GrantCoinsAsync is null)
        {
            return 0;
        }

        var cfg = this.Configuration ?? new MarketConfiguration();
        var now = nowUtc ?? DateTime.UtcNow;
        var state = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        if (state is null || state.PendingCoinPayouts.Count == 0)
        {
            return 0;
        }

        var granted = 0;
        foreach (var payout in state.PendingCoinPayouts.Where(p => !p.Granted).ToList())
        {
            if (payout.NextRetryAtUtc is { } nextRetry && now < nextRetry)
            {
                continue;
            }

            if (await this.TryGrantCoinPayoutAsync(cfg, payout, now).ConfigureAwait(false))
            {
                granted++;
            }
        }

        return granted;
    }

    /// <summary>Recovers Zen claims left with <see cref="MarketPendingZenClaim.Claiming"/> set after a stop.</summary>
    /// <returns>The number of Zen claims settled.</returns>
    public async ValueTask<int> RecoverPendingZenClaimsAsync()
    {
        if (this.LookupReceiptAsync is null)
        {
            return 0;
        }

        var cfg = this.Configuration ?? new MarketConfiguration();
        var stateSnapshot = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        if (stateSnapshot is null || stateSnapshot.PendingZenClaims.Count == 0)
        {
            return 0;
        }

        var settled = 0;
        foreach (var claim in stateSnapshot.PendingZenClaims.Where(c => c.Claiming && !c.Paid).ToList())
        {
            var status = await this.LookupReceiptAsync(claim.ReferenceId).ConfigureAwait(false);
            if (status == MarketReceiptStatus.Unknown)
            {
                continue;
            }

            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                var current = state.PendingZenClaims.FirstOrDefault(c => string.Equals(c.ReferenceId, claim.ReferenceId, StringComparison.Ordinal));
                if (current is null || !current.Claiming || current.Paid)
                {
                    return state;
                }

                if (status == MarketReceiptStatus.Confirmed)
                {
                    current.Paid = true;
                    current.Claiming = false;
                    state.AppliedOperationRefs.Add(current.ReferenceId);
                }
                else
                {
                    current.Claiming = false;
                    state.PendingZenByAccount[current.AccountLogin] = state.PendingZenByAccount.GetValueOrDefault(current.AccountLogin) + current.Amount;
                }

                settled++;
                return state;
            });
        }

        return settled;
    }

    /// <summary>Sends <c>HnmoMarketState</c> camelCase JSON via <see cref="IHnmoMarketViewPlugIn"/>.</summary>
    public async ValueTask SendStateAsync(Player player, object? eventNotice = null)
    {
        var cfg = this.Configuration ?? new MarketConfiguration();
        var now = player.GameContext.Clock.UtcNow;
        var login = player.Account?.LoginName ?? string.Empty;
        var supportsCoins = SeasonRegistry.Get(player.GameContext.Realm).SupportsCashShop;
        var state = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey) ?? new MarketState();
        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        var bagItems = player.Inventory is { } inv
            ? inv.Items
                .Where(i =>
                    i.ItemSlot >= StorageLayout.Inventory.SingleSlotCount
                    && i.Definition is { } def
                    && i.ExpiresAtUtc is null
                    && !player.GameContext.Restrictions.IsBound(i)
                    && !AntiDupe.DuplicateItemDetector.IsItemFrozen(player, i)
                    && (safety is null || !safety.IsItemLocked(player, i))
                    && !cfg.BannedItems.Contains($"{def.Group}:{def.Number}", StringComparer.OrdinalIgnoreCase))
                .OrderBy(i => i.ItemSlot)
                .Select(BuildBagItemDto)
                .ToList()
            : [];

        var visibleListings = state.Listings
            .Where(l => l.Status == MarketListingStatus.Active)
            .Where(l => supportsCoins || string.Equals(l.Currency, "Zen", StringComparison.OrdinalIgnoreCase));

        var deliveries = state.PendingDeliveries
            .Where(d => string.Equals(d.RecipientLogin, login, StringComparison.OrdinalIgnoreCase))
            .Select(d => new
            {
                referenceId = d.ReferenceId,
                source = d.Source,
                boundFrozen = d.BoundFrozen,
                giveAttempted = d.GiveAttempted,
                group = d.Group,
                number = d.Number,
                level = d.Level,
            })
            .ToList();

        var pendingCoins = supportsCoins
            ? (state.PendingCoinsByAccount.GetValueOrDefault(login) ?? new PendingCoinBalance())
            : new PendingCoinBalance();

        var payload = new
        {
            v = 1,
            enabled = true,
            isClosing = cfg.IsClosing,
            accessPaid = state.SellerAccessPaid.Contains(login),
            buyerAccessPaid = state.BuyerAccessPaid.Contains(login),
            allowWebsite = cfg.AllowWebsite,
            now = new DateTimeOffset(DateTime.SpecifyKind(now.ToUniversalTime(), DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            rules = new
            {
                allowZen = cfg.AllowZen,
                allowWCoinC = supportsCoins && cfg.AllowWCoinC,
                allowWCoinP = supportsCoins && cfg.AllowWCoinP,
                allowGoblinPoints = supportsCoins && cfg.AllowGoblinPoints,
                feePercent = cfg.FeePercent,
                accessFee = supportsCoins ? cfg.AccessFee : 0,
                buyerAccessFee = supportsCoins ? cfg.BuyerAccessFee : 0,
                accessCoin = cfg.AccessFeeCoinType.ToString(),
                listingZenFee = cfg.ListingZenFee,
                maxListings = cfg.MaxListingsPerAccount,
            },
            listings = visibleListings.Select(l => new
            {
                id = l.Id,
                sellerName = l.SellerName,
                isMine = string.Equals(l.SellerLogin, login, StringComparison.OrdinalIgnoreCase),
                currency = l.Currency,
                currencyCode = l.Currency,
                price = l.Price,
                listedAt = new DateTimeOffset(l.ListedAtUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                expiresAt = new DateTimeOffset(l.ExpiresAtUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                item = BuildListingItemDto(player.GameContext, l),
            }),
            deliveries,
            pendingZen = state.PendingZenByAccount.GetValueOrDefault(login),
            pendingCoins,
            history = state.History.Take(50),
            bagItems,
            @event = eventNotice,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoMarketViewPlugIn>(v => v.ShowMarketAsync(json, true)).ConfigureAwait(false);
    }

    private static async ValueTask<bool> HasDurableCoinGrantAsync(IPlayerContext context, Guid accountId, string referenceId)
        => !string.IsNullOrWhiteSpace(referenceId)
            && await context.HasCashShopCoinGrantAsync(accountId, referenceId).ConfigureAwait(false);

    private static async ValueTask<MarketSaveOutcome> GrantDurableCoinsAsync(
        IPersistenceContextProvider persistenceContextProvider,
        GameConfiguration configuration,
        IClock clock,
        RealmKind realm,
        string referenceId,
        string sellerLogin,
        CashShopCoinType coinType,
        long amount,
        ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(referenceId) || string.IsNullOrWhiteSpace(sellerLogin) || amount <= 0 || amount > int.MaxValue || !Enum.IsDefined(coinType))
        {
            return MarketSaveOutcome.DefinitiveFailure;
        }

        var normalizedRef = referenceId.Trim();
        try
        {
            using var context = persistenceContextProvider.CreateNewPlayerContext(configuration);
            var accountId = await context.GetAccountIdByLoginNameAsync(sellerLogin.Trim()).ConfigureAwait(false);
            if (accountId is not { } id || id == Guid.Empty)
            {
                return MarketSaveOutcome.DefinitiveFailure;
            }

            if (await HasDurableCoinGrantAsync(context, id, normalizedRef).ConfigureAwait(false))
            {
                return MarketSaveOutcome.Saved;
            }

            var grant = context.CreateNew<CashShopCoinGrant>();
            grant.AccountId = id;
            grant.CoinType = coinType;
            grant.Amount = (int)amount;
            grant.Reason = $"Market payout {normalizedRef}";
            grant.GrantedBy = "Market";
            grant.Reference = normalizedRef;
            grant.CreatedAt = clock.UtcNow;
            grant.AppliedAt = null;

            var request = new AssetOperationRequest
            {
                OperationId = ToOperationId(normalizedRef),
                AccountId = id,
                Kind = "MarketCoinPayout",
                PayloadHash = normalizedRef,
                Source = SeasonRegistry.ToFeatureSeasonKey(realm),
                Detail = $"{coinType}={amount}",
            };

            var status = await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
            return status is AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted
                ? MarketSaveOutcome.Saved
                : MarketSaveOutcome.DefinitiveFailure;
        }
        catch (PersistenceConflictException ex)
        {
            logger.LogWarning(ex, "Conflict while granting durable market coins for {ReferenceId} to {Seller}.", normalizedRef, sellerLogin);
            return MarketSaveOutcome.DefinitiveFailure;
        }
#pragma warning disable CA1031 // Unknown grant outcome must stay queued and re-checked by durable reference.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Could not confirm durable market coin grant {ReferenceId} to {Seller}.", normalizedRef, sellerLogin);
            return MarketSaveOutcome.Unknown;
        }
    }

    private static bool IsOpenHistoryEntry(string entry)
        => entry.Contains("[open]", StringComparison.OrdinalIgnoreCase)
            || entry.Contains("pending", StringComparison.OrdinalIgnoreCase);

    private static MarketPendingDelivery CreateDelivery(MarketListing listing, string recipientLogin, string? originalHolderLogin, string source, DateTime nowUtc, string? referenceId = null) => new()
    {
        ReferenceId = referenceId is { Length: > 0 } ? $"del:{referenceId}" : Guid.NewGuid().ToString("N"),
        RecipientLogin = recipientLogin,
        OriginalHolderLogin = originalHolderLogin,
        ListingId = listing.Id,
        Source = source,
        Group = listing.Group,
        Number = listing.Number,
        Level = listing.Level,
        ItemId = listing.ItemId,
        Serial = listing.Serial,
        ItemSnapshot = listing.ItemSnapshot,
        CreatedAtUtc = nowUtc.ToUniversalTime(),
    };

    private static MarketPendingCoinPayout? QueueSellerPayout(MarketState state, MarketListing listing, long netPayout, string purchaseRef, DateTime nowUtc)
    {
        if (netPayout <= 0)
        {
            return null;
        }

        if (string.Equals(listing.Currency, "Zen", StringComparison.OrdinalIgnoreCase))
        {
            state.PendingZenByAccount[listing.SellerLogin] = state.PendingZenByAccount.GetValueOrDefault(listing.SellerLogin) + netPayout;
            return null;
        }

        if (TryParseCoinType(listing.Currency) is not { } coinType)
        {
            return null;
        }

        var payoutRef = $"payout:{purchaseRef}";
        AddPendingCoin(state, listing.SellerLogin, coinType, netPayout);
        var payout = state.PendingCoinPayouts.FirstOrDefault(p => string.Equals(p.ReferenceId, payoutRef, StringComparison.Ordinal));
        if (payout is null)
        {
            payout = new MarketPendingCoinPayout
            {
                ReferenceId = payoutRef,
                SellerLogin = listing.SellerLogin,
                ListingId = listing.Id,
                CoinType = coinType,
                Amount = netPayout,
                Granted = false,
                CreatedAtUtc = nowUtc.ToUniversalTime(),
            };
            state.PendingCoinPayouts.Add(payout);
        }

        return payout;
    }

    private static bool TryRefusePlayerBusy(Player player, MarketConfiguration cfg, bool isClosingBlocked, bool requireAlive, out string error)
    {
        if (isClosingBlocked && cfg.IsClosing)
        {
            player.ShowMessage(() => player.GetText("The market is closing. New listings, purchases, and access fees are disabled.", "Chợ đang đóng. Không thể đăng bán, mua hoặc trả phí truy cập mới."));
            error = "closing";
            return true;
        }

        if (player.SavesDisabled)
        {
            player.ShowMessage(() => player.GetText("Your progress cannot be saved right now. Please relog before using the market.", "Hiện không thể lưu tiến trình. Vui lòng đăng nhập lại trước khi dùng Chợ."));
            error = "savesDisabled";
            return true;
        }

        if (requireAlive && !player.IsAlive)
        {
            player.ShowMessage(() => player.GetText("You cannot use the market while dead.", "Bạn không thể dùng Chợ khi đã tử vong."));
            error = "dead";
            return true;
        }

        if (player.IsInDuel)
        {
            player.ShowMessage(() => player.GetText("You cannot use the market during a duel.", "Bạn không thể dùng Chợ khi đang quyết đấu."));
            error = "inDuel";
            return true;
        }

        if (player.HasOfferedItems || player.BackupInventory is not null || player.TradingPartner is not null)
        {
            player.ShowMessage(() => player.GetText("Close trade or crafting before using the market.", "Hãy đóng giao dịch hoặc ghép đồ trước khi dùng Chợ."));
            error = "tradeOrChaosOpen";
            return true;
        }

        if (player.OpenedNpc is { } npc && npc.Definition.Number != cfg.MarketNpcNumber)
        {
            player.ShowMessage(() => player.GetText("Close the current NPC dialog before using the market.", "Hãy đóng hộp thoại NPC hiện tại trước khi dùng Chợ."));
            error = "npcDialogOpen";
            return true;
        }

        error = string.Empty;
        return false;
    }

    private static object BuildBagItemDto(Item item)
    {
        var def = item.Definition!;
        var options = item.ItemOptions
            .Select(l => new
            {
                optionTypeId = l.ItemOption?.OptionType?.Id,
                number = l.ItemOption?.Number ?? 0,
                level = l.Level,
                index = l.Index,
            })
            .ToList();
        var typeIds = item.ItemOptions.Select(l => l.ItemOption?.OptionType?.Id).Where(id => id is not null).ToHashSet();
        var hasAncient = typeIds.Contains(ItemOptionTypes.AncientOption.Id)
            || typeIds.Contains(ItemOptionTypes.AncientBonus.Id)
            || item.ItemSetGroups.Any(s => s.AncientSetDiscriminator != 0);

        return new
        {
            slot = item.ItemSlot,
            group = def.Group,
            number = def.Number,
            name = def.Name.ToString(),
            level = item.Level,
            durability = item.Durability,
            hasSkill = item.HasSkill,
            hasLuck = typeIds.Contains(ItemOptionTypes.Luck.Id),
            excellent = typeIds.Contains(ItemOptionTypes.Excellent.Id),
            harmony = typeIds.Contains(ItemOptionTypes.HarmonyOption.Id),
            guardian = typeIds.Contains(ItemOptionTypes.GuardianOption.Id),
            ancient = hasAncient,
            socketCount = item.SocketCount,
            options,
        };
    }

    private static object BuildListingItemDto(IGameContext context, MarketListing listing)
    {
        var snap = listing.ItemSnapshot;
        var def = snap?.FindDefinition(context)
            ?? context.Configuration.Items.FirstOrDefault(i => i.Group == listing.Group && i.Number == listing.Number);
        var options = snap?.Options
            .Select(o => new
            {
                optionTypeId = o.OptionTypeId,
                number = o.Number,
                level = o.Level,
                index = o.Index,
            })
            .ToList() ?? [];
        var typeIds = snap?.Options.Select(o => o.OptionTypeId).Where(id => id is not null).ToHashSet() ?? [];
        var hasAncient = typeIds.Contains(ItemOptionTypes.AncientOption.Id)
            || typeIds.Contains(ItemOptionTypes.AncientBonus.Id)
            || (snap?.ItemSets.Any(s => s.AncientSetDiscriminator != 0) ?? false);

        return new
        {
            group = listing.Group,
            number = listing.Number,
            name = def?.Name.ToString() ?? string.Empty,
            level = listing.Level,
            durability = snap?.Durability ?? (def?.Durability ?? 0),
            hasSkill = snap?.HasSkill ?? false,
            hasLuck = typeIds.Contains(ItemOptionTypes.Luck.Id),
            excellent = typeIds.Contains(ItemOptionTypes.Excellent.Id),
            harmony = typeIds.Contains(ItemOptionTypes.HarmonyOption.Id),
            guardian = typeIds.Contains(ItemOptionTypes.GuardianOption.Id),
            ancient = hasAncient,
            socketCount = snap?.SocketCount ?? 0,
            options,
        };
    }

    private static bool IsCurrencyAllowed(IGameContext context, MarketConfiguration cfg, string? currency, out string canonical)
    {
        canonical = string.Empty;
        if (string.Equals(currency, "Zen", StringComparison.OrdinalIgnoreCase))
        {
            canonical = "Zen";
            return cfg.AllowZen;
        }

        if (!SeasonRegistry.Get(context.Realm).SupportsCashShop)
        {
            return false;
        }

        if (TryParseCoinType(currency) is { } coinType)
        {
            canonical = coinType.ToString();
            return coinType switch
            {
                CashShopCoinType.WCoinC => cfg.AllowWCoinC,
                CashShopCoinType.WCoinP => cfg.AllowWCoinP,
                CashShopCoinType.GoblinPoints => cfg.AllowGoblinPoints,
                _ => false,
            };
        }

        return false;
    }

    private static CashShopCoinType? TryParseCoinType(string? currency) => currency switch
    {
        var c when string.Equals(c, nameof(CashShopCoinType.WCoinC), StringComparison.OrdinalIgnoreCase) => CashShopCoinType.WCoinC,
        var c when string.Equals(c, nameof(CashShopCoinType.WCoinP), StringComparison.OrdinalIgnoreCase) => CashShopCoinType.WCoinP,
        var c when string.Equals(c, nameof(CashShopCoinType.GoblinPoints), StringComparison.OrdinalIgnoreCase) => CashShopCoinType.GoblinPoints,
        _ => null,
    };

    private static void AddPendingCoin(MarketState state, string login, CashShopCoinType coinType, long amount)
    {
        if (amount <= 0)
        {
            return;
        }

        if (!state.PendingCoinsByAccount.TryGetValue(login, out var balance))
        {
            balance = new PendingCoinBalance();
            state.PendingCoinsByAccount[login] = balance;
        }

        switch (coinType)
        {
            case CashShopCoinType.WCoinC:
                balance.WCoinC += amount;
                break;
            case CashShopCoinType.WCoinP:
                balance.WCoinP += amount;
                break;
            case CashShopCoinType.GoblinPoints:
                balance.GoblinPoints += amount;
                break;
        }
    }

    private static void SubtractPendingCoin(MarketState state, string login, CashShopCoinType coinType, long amount)
    {
        if (amount <= 0 || !state.PendingCoinsByAccount.TryGetValue(login, out var balance))
        {
            return;
        }

        switch (coinType)
        {
            case CashShopCoinType.WCoinC:
                balance.WCoinC = Math.Max(0, balance.WCoinC - amount);
                break;
            case CashShopCoinType.WCoinP:
                balance.WCoinP = Math.Max(0, balance.WCoinP - amount);
                break;
            case CashShopCoinType.GoblinPoints:
                balance.GoblinPoints = Math.Max(0, balance.GoblinPoints - amount);
                break;
        }

        if (balance.WCoinC == 0 && balance.WCoinP == 0 && balance.GoblinPoints == 0)
        {
            state.PendingCoinsByAccount.Remove(login);
        }
    }

    private async ValueTask<bool> TryGrantCoinPayoutAsync(MarketConfiguration cfg, MarketPendingCoinPayout payout, DateTime nowUtc)
    {
        if (this.GrantCoinsAsync is null || payout.Granted)
        {
            return false;
        }

        MarketSaveOutcome outcome;
        try
        {
            outcome = await this.GrantCoinsAsync(payout.ReferenceId, payout.SellerLogin, payout.CoinType, payout.Amount).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Failed payout stays durably queued for retry with backoff.
        catch (Exception)
#pragma warning restore CA1031
        {
            outcome = MarketSaveOutcome.DefinitiveFailure;
        }

        if (outcome != MarketSaveOutcome.Saved)
        {
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                var match = state.PendingCoinPayouts.FirstOrDefault(p => string.Equals(p.ReferenceId, payout.ReferenceId, StringComparison.Ordinal));
                if (match is not null && !match.Granted)
                {
                    match.AttemptCount++;
                    match.NextRetryAtUtc = nowUtc + ComputeCoinPayoutBackoff(match.AttemptCount);
                }

                TrimHistory(state, cfg.MaxAuditEntries);
                return state;
            });
            return false;
        }

        this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new MarketState();
            var match = state.PendingCoinPayouts.FirstOrDefault(p => string.Equals(p.ReferenceId, payout.ReferenceId, StringComparison.Ordinal));
            if (match is null || match.Granted)
            {
                return state;
            }

            if (state.AppliedOperationRefs.Add(match.ReferenceId))
            {
                match.Granted = true;
                match.NextRetryAtUtc = null;
                SubtractPendingCoin(state, match.SellerLogin, match.CoinType, match.Amount);
            }

            TrimHistory(state, cfg.MaxAuditEntries);
            return state;
        });
        return true;
    }

    private async ValueTask CreateListingForItemCoreAsync(Player player, Storage inventory, Item item, byte group, short number, byte level, string currency, long price, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is not { } account || player.SelectedCharacter is not { } character || price <= 0)
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (TryRefusePlayerBusy(player, cfg, isClosingBlocked: true, requireAlive: true, out var busyError))
        {
            result.Error = busyError;
            result.Success = false;
            return;
        }

        if (!IsCurrencyAllowed(player.GameContext, cfg, currency, out var canonicalCurrency))
        {
            result.Error = "currencyDisabled";
            result.Success = false;
            return;
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return;
        }

        var currentState = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        if (cfg.AccessFee > 0 && (currentState is null || !currentState.SellerAccessPaid.Contains(account.LoginName)))
        {
            result.Error = "sellerAccessRequired";
            result.Success = false;
            return;
        }

        var itemCode = $"{group}:{number}";
        if (cfg.BannedItems.Contains(itemCode, StringComparer.OrdinalIgnoreCase))
        {
            result.Error = "bannedItem";
            result.Success = false;
            return;
        }

        if (item.ExpiresAtUtc is not null)
        {
            result.Error = "timedItem";
            result.Success = false;
            return;
        }

        if (player.GameContext.Restrictions.IsBound(item))
        {
            result.Error = "boundItem";
            result.Success = false;
            return;
        }

        if (AntiDupe.DuplicateItemDetector.IsItemFrozen(player, item))
        {
            player.ShowMessage(() => player.GetText(AntiDupe.DuplicateItemDetector.FrozenMessageEn, AntiDupe.DuplicateItemDetector.FrozenMessageVi));
            result.Error = "itemFrozen";
            result.Success = false;
            return;
        }

        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        if (safety is not null && safety.IsItemLocked(player, item))
        {
            result.Error = "itemLocked";
            result.Success = false;
            return;
        }

        _ = item.EnsureSerial();

        if (currentState is not null
            && currentState.Listings.Count(l => string.Equals(l.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase)) >= Math.Max(1, cfg.MaxListingsPerAccount))
        {
            result.Error = "listingCapReached";
            result.Success = false;
            return;
        }

        if (cfg.ListingZenFee > 0 && !player.TryRemoveMoney((int)Math.Min(int.MaxValue, cfg.ListingZenFee)))
        {
            result.Error = "notEnoughZen";
            result.Success = false;
            return;
        }

        var snapshot = MarketItemSnapshot.Capture(item);
        var originalSlot = item.ItemSlot;
        if (!inventory.TryRemoveItem(item))
        {
            if (cfg.ListingZenFee > 0)
            {
                player.TryAddMoney((int)Math.Min(int.MaxValue, cfg.ListingZenFee));
            }

            result.Error = "itemNotFound";
            result.Success = false;
            return;
        }

        var now = player.GameContext.Clock.UtcNow;
        var listingRef = Guid.NewGuid().ToString("N");

        // Save player state BEFORE writing the market file so a definitive refusal never touches the store.
        var outcome = await this.SavePlayerOutcomeAsync(player, listingRef, requireSync).ConfigureAwait(false);
        if (outcome == MarketSaveOutcome.DefinitiveFailure)
        {
            RollbackPlayer();
            player.ShowMessage(() => player.GetText("Could not save your listing. Your item and fee were returned.", "Không thể lưu tin đăng. Vật phẩm và phí đã được hoàn lại."));
            result.Error = "saveFailed";
            result.Success = false;
            return;
        }

        if (outcome == MarketSaveOutcome.Unknown)
        {
            // Keep item out of bag, fee deducted, and record PendingSave listing until relog/proof settles it.
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                state.Listings.Add(new MarketListing
                {
                    ReferenceId = listingRef,
                    Status = MarketListingStatus.PendingSave,
                    SellerLogin = account.LoginName,
                    SellerName = character.Name,
                    Currency = canonicalCurrency,
                    Price = price,
                    ListedAtUtc = now,
                    ExpiresAtUtc = now.AddHours(Math.Max(1, cfg.ExpiryHours)),
                    Group = group,
                    Number = number,
                    Level = level,
                    ItemId = item.GetId(),
                    Serial = item.Serial,
                    ItemSnapshot = snapshot,
                });
                return state;
            });
            player.ShowMessage(() => player.GetText("Listing pending confirmation. Please relog to check.", "Tin đăng đang chờ xác nhận. Vui lòng đăng nhập lại để kiểm tra."));
            result.Error = "listingPending";
            result.Success = false;
            return;
        }

        var added = false;
        try
        {
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                var mine = state.Listings.Count(l => string.Equals(l.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase));
                if (mine >= Math.Max(1, cfg.MaxListingsPerAccount))
                {
                    return state;
                }

                state.Listings.Add(new MarketListing
                {
                    ReferenceId = listingRef,
                    Status = MarketListingStatus.Active,
                    SellerLogin = account.LoginName,
                    SellerName = character.Name,
                    Currency = canonicalCurrency,
                    Price = price,
                    ListedAtUtc = now,
                    ExpiresAtUtc = now.AddHours(Math.Max(1, cfg.ExpiryHours)),
                    Group = group,
                    Number = number,
                    Level = level,
                    ItemId = item.GetId(),
                    Serial = item.Serial,
                    ItemSnapshot = snapshot,
                });
                state.AppliedOperationRefs.Add(listingRef);
                added = true;
                return state;
            });
        }
        catch
        {
            RollbackPlayer();
            _ = await this.SavePlayerOutcomeAsync(player, listingRef, requireSync).ConfigureAwait(false);
            throw;
        }

        if (!added)
        {
            RollbackPlayer();
            _ = await this.SavePlayerOutcomeAsync(player, listingRef, requireSync).ConfigureAwait(false);
            result.Error = "listingCapReached";
            result.Success = false;
            return;
        }

        player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(originalSlot));
        if (cfg.ListingZenFee > 0)
        {
            player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        result.Serial = item.Serial;
        result.Price = price;
        result.Currency = currency;
        result.Success = true;
        return;

        void RollbackPlayer()
        {
            inventory.TryAddItem(originalSlot, item);
            if (cfg.ListingZenFee > 0)
            {
                player.TryAddMoney((int)Math.Min(int.MaxValue, cfg.ListingZenFee));
            }
        }
    }

    private ValueTask CreateListingAtSlotCoreAsync(Player player, byte slot, string currency, long price, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        if (slot < StorageLayout.Inventory.SingleSlotCount)
        {
            result.Error = "equipmentSlot";
            result.Success = false;
            return default;
        }

        if (player.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return default;
        }

        if (inventory.GetItem(slot) is not { Definition: { } def } item)
        {
            result.Error = "itemNotFound";
            result.Success = false;
            return default;
        }

        return this.CreateListingForItemCoreAsync(player, inventory, item, def.Group, def.Number, item.Level, currency, price, result, requireSync);
    }

    private ValueTask CreateListingCoreAsync(Player player, byte group, short number, byte level, string currency, long price, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is null || player.SelectedCharacter is null || price <= 0)
        {
            result.Error = "invalid";
            result.Success = false;
            return default;
        }

        if (TryRefusePlayerBusy(player, cfg, isClosingBlocked: true, requireAlive: true, out var busyError))
        {
            result.Error = busyError;
            result.Success = false;
            return default;
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return default;
        }

        var itemCode = $"{group}:{number}";
        if (cfg.BannedItems.Contains(itemCode, StringComparer.OrdinalIgnoreCase))
        {
            result.Error = "bannedItem";
            result.Success = false;
            return default;
        }

        if (player.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return default;
        }

        var matching = inventory.Items
            .Where(i => i.ItemSlot >= StorageLayout.Inventory.SingleSlotCount && i.Definition?.Group == group && i.Definition?.Number == number && i.Level == level)
            .OrderBy(i => i.ItemSlot)
            .ToList();
        if (matching.Count == 0)
        {
            result.Error = "itemNotFound";
            result.Success = false;
            return default;
        }

        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        var item = matching.FirstOrDefault(i =>
            i.ExpiresAtUtc is null
            && !player.GameContext.Restrictions.IsBound(i)
            && !AntiDupe.DuplicateItemDetector.IsItemFrozen(player, i)
            && (safety is null || !safety.IsItemLocked(player, i)));
        if (item is null)
        {
            if (matching.Any(i => AntiDupe.DuplicateItemDetector.IsItemFrozen(player, i)))
            {
                player.ShowMessage(() => player.GetText(AntiDupe.DuplicateItemDetector.FrozenMessageEn, AntiDupe.DuplicateItemDetector.FrozenMessageVi));
            }

            result.Error = matching.Any(i => i.ExpiresAtUtc is not null) ? "timedItem"
                : matching.Any(player.GameContext.Restrictions.IsBound) ? "boundItem"
                : matching.Any(i => AntiDupe.DuplicateItemDetector.IsItemFrozen(player, i)) ? "itemFrozen"
                : "itemLocked";
            result.Success = false;
            return default;
        }

        return this.CreateListingForItemCoreAsync(player, inventory, item, group, number, level, currency, price, result, requireSync);
    }

    private async ValueTask PayAccessCoreAsync(Player player, bool isBuyer, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is not { } account)
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (TryRefusePlayerBusy(player, cfg, isClosingBlocked: true, requireAlive: true, out var busyError))
        {
            result.Error = busyError;
            result.Success = false;
            return;
        }

        var fee = SeasonRegistry.Get(player.GameContext.Realm).SupportsCashShop ? Math.Max(0, isBuyer ? cfg.BuyerAccessFee : cfg.AccessFee) : 0;
        var current = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        if (current is not null && (isBuyer
                ? (current.BuyerAccessPaid.Contains(account.LoginName) || current.SellerAccessPaid.Contains(account.LoginName))
                : current.SellerAccessPaid.Contains(account.LoginName)))
        {
            result.Success = true;
            return;
        }

        if (fee > 0 && !account.TryPay(cfg.AccessFeeCoinType, fee))
        {
            result.Error = "notEnoughCoins";
            result.Success = false;
            return;
        }

        var accessRef = isBuyer ? Guid.NewGuid().ToString("N") : $"{Guid.NewGuid():N}:seller";
        if (fee > 0)
        {
            var outcome = await this.SavePlayerOutcomeAsync(player, accessRef, requireSync).ConfigureAwait(false);
            if (outcome == MarketSaveOutcome.DefinitiveFailure)
            {
                account.TryChangeCoins(cfg.AccessFeeCoinType, fee, out var refunded);
                var unrefunded = fee - refunded;
                if (unrefunded > 0)
                {
                    this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
                    {
                        var state = existing ?? new MarketState();
                        AddPendingCoin(state, account.LoginName, cfg.AccessFeeCoinType, unrefunded);
                        state.PendingCoinPayouts.Add(new MarketPendingCoinPayout
                        {
                            ReferenceId = $"refund:{accessRef}",
                            SellerLogin = account.LoginName,
                            ListingId = string.Empty,
                            CoinType = cfg.AccessFeeCoinType,
                            Amount = unrefunded,
                            CreatedAtUtc = player.GameContext.Clock.UtcNow,
                        });
                        return state;
                    });
                }

                player.ShowMessage(() => player.GetText("Could not save access fee payment. Your fee was refunded.", "Không thể lưu phí truy cập. Phí đã được hoàn lại."));
                result.Error = "saveFailed";
                result.Success = false;
                return;
            }

            if (outcome == MarketSaveOutcome.Unknown)
            {
                this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
                {
                    var state = existing ?? new MarketState();
                    state.PendingAccessRefs.Add(accessRef);
                    state.PendingAccessRefOwners[accessRef] = account.LoginName;
                    return state;
                });
                player.ShowMessage(() => player.GetText("Access fee payment is pending confirmation. Please relog to check.", "Thanh toán phí truy cập đang chờ xác nhận. Vui lòng đăng nhập lại để kiểm tra."));
                result.Error = "paymentPending";
                result.Success = false;
                return;
            }
        }

        this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new MarketState();
            state.AppliedOperationRefs.Add(accessRef);
            if (isBuyer)
            {
                state.BuyerAccessPaid.Add(account.LoginName);
            }
            else
            {
                state.SellerAccessPaid.Add(account.LoginName);
                state.BuyerAccessPaid.Add(account.LoginName);
            }

            return state;
        });
        result.Success = true;
    }

    private async ValueTask BuyListingCoreAsync(Player buyer, string listingId, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (buyer.Account is not { } account || string.IsNullOrWhiteSpace(listingId))
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (TryRefusePlayerBusy(buyer, cfg, isClosingBlocked: true, requireAlive: true, out var busyError))
        {
            result.Error = busyError;
            result.Success = false;
            return;
        }

        if (cfg.SafeZoneOnly && !buyer.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return;
        }

        if (buyer.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return;
        }

        var now = buyer.GameContext.Clock.UtcNow;
        var snapshot = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        var target = snapshot?.Listings.FirstOrDefault(l => string.Equals(l.Id, listingId.Trim(), StringComparison.OrdinalIgnoreCase) && l.Status == MarketListingStatus.Active);
        if (target is null)
        {
            result.Error = "notFound";
            result.Success = false;
            return;
        }

        if (target.ExpiresAtUtc <= now)
        {
            result.Error = "expired";
            result.Success = false;
            return;
        }

        if (string.Equals(target.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            result.Error = "ownListing";
            result.Success = false;
            return;
        }

        if (SeasonRegistry.Get(buyer.GameContext.Realm).SupportsCashShop
            && cfg.BuyerAccessFee > 0
            && (snapshot is null || (!snapshot.BuyerAccessPaid.Contains(account.LoginName) && !snapshot.SellerAccessPaid.Contains(account.LoginName))))
        {
            result.Error = "buyerAccessRequired";
            result.Success = false;
            return;
        }

        if (!IsCurrencyAllowed(buyer.GameContext, cfg, target.Currency, out _))
        {
            result.Error = "currencyDisabled";
            result.Success = false;
            return;
        }

        var itemDef = target.ItemSnapshot?.FindDefinition(buyer.GameContext)
            ?? buyer.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == target.Group && i.Number == target.Number);
        if (itemDef is null)
        {
            result.Error = "itemNotFound";
            result.Success = false;
            return;
        }

        var isZen = string.Equals(target.Currency, "Zen", StringComparison.OrdinalIgnoreCase);
        var coinType = TryParseCoinType(target.Currency);
        if (!isZen && coinType is null)
        {
            result.Error = "unsupportedCurrency";
            result.Success = false;
            return;
        }

        if (target.Price > int.MaxValue)
        {
            result.Error = "priceOutOfRange";
            result.Success = false;
            return;
        }

        var price = (int)target.Price;
        if (isZen ? buyer.Money < price : account.GetCoins(coinType!.Value) < price)
        {
            result.Error = isZen ? "notEnoughZen" : "notEnoughCoins";
            result.Success = false;
            return;
        }

        // Reserve listing atomically as PendingPurchase (hidden from other buyers).
        var purchaseRef = Guid.NewGuid().ToString("N");
        var netPayout = this.ComputeNetPayout(buyer.GameContext, cfg, target);
        MarketListing? reserved = null;
        this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new MarketState();
            var match = state.Listings.FirstOrDefault(l => string.Equals(l.Id, target.Id, StringComparison.OrdinalIgnoreCase) && l.Status == MarketListingStatus.Active);
            if (match is null || match.ExpiresAtUtc <= now)
            {
                return state;
            }

            match.Status = MarketListingStatus.PendingPurchase;
            match.PendingBuyerLogin = account.LoginName;
            match.PendingPurchaseRef = purchaseRef;
            state.PendingPurchases.Add(new MarketPendingPurchase
            {
                ReferenceId = purchaseRef,
                ListingId = match.Id,
                BuyerLogin = account.LoginName,
                SellerLogin = match.SellerLogin,
                Currency = match.Currency,
                Price = price,
                NetPayout = netPayout,
                PaymentDispatched = false,
                CreatedAtUtc = now,
            });
            reserved = match;
            return state;
        });

        if (reserved is null)
        {
            result.Error = "notFound";
            result.Success = false;
            return;
        }

        // Row 6: Item became bound while listed (detected before buyer payment).
        if (this.IsListingBoundCheck?.Invoke(reserved) == true || reserved.ItemSnapshot?.ExpiresAtUtc is not null)
        {
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                state.PendingPurchases.RemoveAll(p => string.Equals(p.ReferenceId, purchaseRef, StringComparison.Ordinal));
                var match = state.Listings.FirstOrDefault(l => string.Equals(l.Id, reserved.Id, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    state.Listings.Remove(match);
                    state.PendingDeliveries.Add(CreateDelivery(match, match.SellerLogin, match.SellerLogin, "bound", now));
                }

                return state;
            });
            buyer.ShowMessage(() => buyer.GetText("This item is bound and was returned to the seller. No payment was taken.", "Vật phẩm đã bị khóa và được trả về người bán. Bạn không bị trừ tiền."));
            result.Error = "boundItem";
            result.Success = false;
            return;
        }

        // Attempt payment debit; mark PaymentDispatched before persisting.
        this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new MarketState();
            var pending = state.PendingPurchases.FirstOrDefault(p => string.Equals(p.ReferenceId, purchaseRef, StringComparison.Ordinal));
            if (pending is not null)
            {
                pending.PaymentDispatched = true;
            }

            return state;
        });

        var paid = isZen ? buyer.TryRemoveMoney(price) : account.TryPay(coinType!.Value, price);
        if (!paid)
        {
            ReleaseReservationToActive();
            result.Error = isZen ? "notEnoughZen" : "notEnoughCoins";
            result.Success = false;
            return;
        }

        // Try immediate delivery into bag if space exists; otherwise commit payment alone and queue pending delivery (Row 7).
        var probe = new TemporaryItem { Definition = itemDef, Level = reserved.Level };
        Item? deliveredItem = null;
        if (inventory.CheckInvSpace(probe) is { } freeSlot)
        {
            var item = buyer.PersistenceContext.CreateNew<Item>();
            if (reserved.ItemSnapshot is { } itemSnap)
            {
                itemSnap.Restore(item, itemDef, buyer.PersistenceContext);
            }
            else
            {
                item.Definition = itemDef;
                item.Level = reserved.Level;
                item.Durability = item.IsStackable() ? 1 : itemDef.Durability;
            }

            item.ItemSlot = freeSlot;
            if (inventory.TryAddItem(freeSlot, item))
            {
                deliveredItem = item;
            }
            else
            {
                await this.DeleteItemBestEffortAsync(buyer, item, requireSync).ConfigureAwait(false);
            }
        }

        var outcome = await this.SavePlayerOutcomeAsync(buyer, purchaseRef, requireSync).ConfigureAwait(false);
        if (outcome == MarketSaveOutcome.DefinitiveFailure)
        {
            if (deliveredItem is not null)
            {
                inventory.TryRemoveItem(deliveredItem);
                await this.DeleteItemBestEffortAsync(buyer, deliveredItem, requireSync).ConfigureAwait(false);
            }

            RefundBuyer();
            ReleaseReservationToActive();
            ShowPlayerMessage(buyer, "Could not save your purchase. Your payment was refunded.", "Không thể lưu giao dịch mua. Tiền đã được hoàn lại.");
            result.Error = "saveFailed";
            result.Success = false;
            return;
        }

        if (outcome == MarketSaveOutcome.Unknown)
        {
            // Row 5: Keep PendingPurchase and hidden listing frozen until receipt proof settles it.
            ShowPlayerMessage(buyer, "Payment pending confirmation. Please relog to check.", "Thanh toán đang chờ xác nhận. Vui lòng đăng nhập lại để kiểm tra.");
            result.Error = "paymentPending";
            result.Success = false;
            return;
        }

        // Payment committed! Finalize listing removal, queue delivery if not placed immediately, and queue seller payout (Rows 7 & 8).
        MarketPendingCoinPayout? payoutToAttempt = null;
        this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new MarketState();
            state.PendingPurchases.RemoveAll(p => string.Equals(p.ReferenceId, purchaseRef, StringComparison.Ordinal));
            var match = state.Listings.FirstOrDefault(l => string.Equals(l.Id, reserved.Id, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                state.Listings.Remove(match);
            }

            if (state.AppliedOperationRefs.Add(purchaseRef))
            {
                if (deliveredItem is null)
                {
                    state.PendingDeliveries.Add(CreateDelivery(reserved, account.LoginName, reserved.SellerLogin, "purchase", now, purchaseRef));
                }

                payoutToAttempt = QueueSellerPayout(state, reserved, netPayout, purchaseRef, now);
            }

            return state;
        });

        if (payoutToAttempt is not null)
        {
            await this.TryGrantCoinPayoutAsync(cfg, payoutToAttempt, now).ConfigureAwait(false);
        }

        if (deliveredItem is not null)
        {
            buyer.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(deliveredItem));
        }
        else
        {
            ShowPlayerMessage(buyer, "Purchase complete. Your item is waiting in pending deliveries.", "Mua thành công. Vật phẩm đã được lưu trong mục chờ nhận.");
        }

        if (isZen)
        {
            buyer.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        result.Serial = reserved.Serial ?? reserved.ItemSnapshot?.Serial;
        result.Price = reserved.Price;
        result.Currency = reserved.Currency;
        result.Success = true;
        return;

        static void ShowPlayerMessage(Player p, string en, string vi)
            => p.ShowMessage(() => p.GetText(en, vi));

        void RefundBuyer()
        {
            if (isZen)
            {
                buyer.TryAddMoney(price);
            }
            else
            {
                account.TryChangeCoins(coinType!.Value, price, out _);
            }
        }

        void ReleaseReservationToActive()
        {
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                state.PendingPurchases.RemoveAll(p => string.Equals(p.ReferenceId, purchaseRef, StringComparison.Ordinal));
                var match = state.Listings.FirstOrDefault(l => string.Equals(l.Id, reserved.Id, StringComparison.OrdinalIgnoreCase));
                if (match is not null && match.Status == MarketListingStatus.PendingPurchase)
                {
                    match.Status = MarketListingStatus.Active;
                    match.PendingBuyerLogin = null;
                    match.PendingPurchaseRef = null;
                }

                return state;
            });
        }
    }

    private async ValueTask CancelListingCoreAsync(Player seller, string listingId, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (seller.Account is not { } account || string.IsNullOrWhiteSpace(listingId))
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (TryRefusePlayerBusy(seller, cfg, isClosingBlocked: false, requireAlive: false, out var busyError))
        {
            result.Error = busyError;
            result.Success = false;
            return;
        }

        if (cfg.SafeZoneOnly && !seller.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return;
        }

        if (seller.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return;
        }

        var snapshot = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        var target = snapshot?.Listings.FirstOrDefault(l => string.Equals(l.Id, listingId.Trim(), StringComparison.OrdinalIgnoreCase) && l.Status == MarketListingStatus.Active);
        if (target is null)
        {
            result.Error = "notFound";
            result.Success = false;
            return;
        }

        if (!string.Equals(target.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            result.Error = "notOwner";
            result.Success = false;
            return;
        }

        var itemDef = target.ItemSnapshot?.FindDefinition(seller.GameContext)
            ?? seller.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == target.Group && i.Number == target.Number);
        if (itemDef is null)
        {
            result.Error = "itemNotFound";
            result.Success = false;
            return;
        }

        var now = seller.GameContext.Clock.UtcNow;
        MarketListing? removed = null;
        this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new MarketState();
            var match = state.Listings.FirstOrDefault(l =>
                string.Equals(l.Id, target.Id, StringComparison.OrdinalIgnoreCase)
                && string.Equals(l.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase)
                && l.Status == MarketListingStatus.Active);
            if (match is not null)
            {
                state.Listings.Remove(match);
                removed = match;
            }

            return state;
        });

        if (removed is null)
        {
            result.Error = "notFound";
            result.Success = false;
            return;
        }

        // Row 9: If bag is full (or immediate insertion fails), durably queue the held item into seller's pending deliveries.
        var probe = new TemporaryItem { Definition = itemDef, Level = removed.Level };
        if (inventory.CheckInvSpace(probe) is not { } freeSlot)
        {
            QueueToSellerDeliveries();
            result.Serial = removed.Serial ?? removed.ItemSnapshot?.Serial;
            result.Success = true;
            return;
        }

        var item = seller.PersistenceContext.CreateNew<Item>();
        if (removed.ItemSnapshot is { } itemSnap)
        {
            itemSnap.Restore(item, itemDef, seller.PersistenceContext);
        }
        else
        {
            item.Definition = itemDef;
            item.Level = removed.Level;
            item.Durability = item.IsStackable() ? 1 : itemDef.Durability;
        }

        item.ItemSlot = freeSlot;
        if (!inventory.TryAddItem(freeSlot, item))
        {
            await this.DeleteItemBestEffortAsync(seller, item, requireSync).ConfigureAwait(false);
            QueueToSellerDeliveries();
            result.Serial = removed.Serial ?? removed.ItemSnapshot?.Serial;
            result.Success = true;
            return;
        }

        var cancelRef = Guid.NewGuid().ToString("N");
        var outcome = await this.SavePlayerOutcomeAsync(seller, cancelRef, requireSync).ConfigureAwait(false);
        if (outcome == MarketSaveOutcome.DefinitiveFailure)
        {
            inventory.TryRemoveItem(item);
            await this.DeleteItemBestEffortAsync(seller, item, requireSync).ConfigureAwait(false);
            RestoreListing();
            result.Error = "saveFailed";
            result.Success = false;
            return;
        }

        if (outcome == MarketSaveOutcome.Unknown)
        {
            QueueToSellerDeliveries(giveAttempted: true);
            result.Error = "cancelPending";
            result.Success = false;
            return;
        }

        seller.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
        result.Serial = item.Serial ?? removed.Serial ?? removed.ItemSnapshot?.Serial;
        result.Success = true;
        return;

        void QueueToSellerDeliveries(bool giveAttempted = false)
        {
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                var delivery = CreateDelivery(removed, account.LoginName, account.LoginName, "cancel", now);
                delivery.GiveAttempted = giveAttempted;
                state.PendingDeliveries.Add(delivery);
                return state;
            });
        }

        void RestoreListing()
        {
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                if (!state.Listings.Any(l => string.Equals(l.Id, removed.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    state.Listings.Add(removed);
                }

                return state;
            });
        }
    }

    private async ValueTask<(bool Success, int DeliveredCount, int FrozenCount, string Error)> ClaimDeliveriesCoreAsync(Player player)
    {
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is not { } account || player.Inventory is not Storage inventory)
        {
            return (false, 0, 0, "invalid");
        }

        if (TryRefusePlayerBusy(player, cfg, isClosingBlocked: false, requireAlive: false, out var busyError))
        {
            return (false, 0, 0, busyError);
        }

        var snapshot = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        var mine = snapshot?.PendingDeliveries
            .Where(d => string.Equals(d.RecipientLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
            .ToList() ?? [];
        if (mine.Count == 0)
        {
            return (false, 0, 0, "nothingToClaim");
        }

        var deliveredCount = 0;
        var frozenCount = 0;
        var logger = player.GameContext.LoggerFactory.CreateLogger<MarketPlugIn>();

        foreach (var delivery in mine)
        {
            // Row 11: Bound item detected during delivery.
            if (delivery.BoundFrozen || this.IsItemBoundCheck?.Invoke(delivery) == true)
            {
                if (string.Equals(delivery.Source, "purchase", StringComparison.OrdinalIgnoreCase))
                {
                    this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
                    {
                        var state = existing ?? new MarketState();
                        var match = state.PendingDeliveries.FirstOrDefault(d => string.Equals(d.ReferenceId, delivery.ReferenceId, StringComparison.Ordinal));
                        if (match is not null)
                        {
                            match.BoundFrozen = true;
                        }

                        return state;
                    });
                    frozenCount++;
                    player.ShowMessage(() => player.GetText("A purchased item is bound and frozen for host settlement.", "Vật phẩm đã mua đang bị khóa và tạm giữ chờ quản trị viên xử lý."));
                }
                else
                {
                    this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
                    {
                        var state = existing ?? new MarketState();
                        var match = state.PendingDeliveries.FirstOrDefault(d => string.Equals(d.ReferenceId, delivery.ReferenceId, StringComparison.Ordinal));
                        if (match is null)
                        {
                            return state;
                        }

                        if (!string.IsNullOrWhiteSpace(match.OriginalHolderLogin)
                            && !string.Equals(match.OriginalHolderLogin, match.RecipientLogin, StringComparison.OrdinalIgnoreCase))
                        {
                            match.RecipientLogin = match.OriginalHolderLogin;
                            match.Source = "bound";
                        }
                        else
                        {
                            state.PendingDeliveries.Remove(match);
                            state.BoundHolds.Add(new MarketBoundHold
                            {
                                ReferenceId = match.ReferenceId,
                                OriginalListingId = match.ListingId,
                                ItemSnapshot = match.ItemSnapshot,
                                Reason = "boundWithoutHolder",
                                CreatedAtUtc = player.GameContext.Clock.UtcNow,
                            });
                        }

                        return state;
                    });
                    frozenCount++;
                }

                // Other deliveries continue normally.
                continue;
            }

            // Row 10: Check holding storage presence before giving (only when a holding-storage probe is configured).
            if (this.HoldingItemExistsCheck is not null)
            {
                var exists = this.HoldingItemExistsCheck(delivery);
                if (exists is false)
                {
                    if (!delivery.GiveAttempted)
                    {
                        logger.LogError("Market delivery {ReferenceId} missing from holding storage without prior give attempt; closing without duplicating.", delivery.ReferenceId);
                    }

                    this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
                    {
                        var state = existing ?? new MarketState();
                        state.PendingDeliveries.RemoveAll(d => string.Equals(d.ReferenceId, delivery.ReferenceId, StringComparison.Ordinal));
                        return state;
                    });
                    continue;
                }

                if (exists is null)
                {
                    continue;
                }
            }

            var itemDef = delivery.ItemSnapshot?.FindDefinition(player.GameContext)
                ?? player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == delivery.Group && i.Number == delivery.Number);
            if (itemDef is null)
            {
                continue;
            }

            var probe = new TemporaryItem { Definition = itemDef, Level = delivery.Level };
            if (inventory.CheckInvSpace(probe) is not { } freeSlot)
            {
                continue;
            }

            // Row 10: Mark GiveAttempted durably BEFORE giving the item.
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                var match = state.PendingDeliveries.FirstOrDefault(d => string.Equals(d.ReferenceId, delivery.ReferenceId, StringComparison.Ordinal));
                if (match is not null)
                {
                    match.GiveAttempted = true;
                }

                return state;
            });

            var item = player.PersistenceContext.CreateNew<Item>();
            if (delivery.ItemSnapshot is { } itemSnap)
            {
                itemSnap.Restore(item, itemDef, player.PersistenceContext);
            }
            else
            {
                item.Definition = itemDef;
                item.Level = delivery.Level;
                item.Durability = item.IsStackable() ? 1 : itemDef.Durability;
            }

            item.ItemSlot = freeSlot;
            if (!inventory.TryAddItem(freeSlot, item))
            {
                await this.DeleteItemBestEffortAsync(player, item).ConfigureAwait(false);
                continue;
            }

            var outcome = await this.SavePlayerOutcomeAsync(player, delivery.ReferenceId, requireSync: false).ConfigureAwait(false);
            if (outcome == MarketSaveOutcome.DefinitiveFailure)
            {
                inventory.TryRemoveItem(item);
                await this.DeleteItemBestEffortAsync(player, item).ConfigureAwait(false);
                continue;
            }

            if (outcome == MarketSaveOutcome.Unknown)
            {
                // Leave delivery with GiveAttempted = true in holding storage until recovery checks proof.
                return (deliveredCount > 0, deliveredCount, frozenCount, "deliveryPending");
            }

            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                state.PendingDeliveries.RemoveAll(d => string.Equals(d.ReferenceId, delivery.ReferenceId, StringComparison.Ordinal));
                state.AppliedOperationRefs.Add(delivery.ReferenceId);
                return state;
            });
            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
            deliveredCount++;
        }

        return (deliveredCount > 0, deliveredCount, frozenCount, deliveredCount > 0 ? string.Empty : (frozenCount > 0 ? "boundFrozen" : "noSpace"));
    }

    private async ValueTask ClaimPendingCoreAsync(Player player, MarketOpResult result, bool requireSync)
    {
        result.ClaimedZen = 0;
        result.ClaimedCoins = new PendingCoinBalance();
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is not { } account)
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (TryRefusePlayerBusy(player, cfg, isClosingBlocked: false, requireAlive: false, out var busyError))
        {
            result.Error = busyError;
            result.Success = false;
            return;
        }

        var supportsCoins = SeasonRegistry.Get(player.GameContext.Realm).SupportsCashShop;
        var claimRef = Guid.NewGuid().ToString("N");
        var now = player.GameContext.Clock.UtcNow;
        long takenZen = 0;
        var takenCoins = new PendingCoinBalance();
        this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new MarketState();
            var pendingZen = state.PendingZenByAccount.GetValueOrDefault(account.LoginName);
            if (pendingZen > 0)
            {
                var zenHeadroom = Math.Max(0L, (long)int.MaxValue - player.Money);
                takenZen = Math.Min(pendingZen, zenHeadroom);
                if (takenZen > 0)
                {
                    var remainingZen = pendingZen - takenZen;
                    if (remainingZen == 0)
                    {
                        state.PendingZenByAccount.Remove(account.LoginName);
                    }
                    else
                    {
                        state.PendingZenByAccount[account.LoginName] = remainingZen;
                    }

                    state.PendingZenClaims.Add(new MarketPendingZenClaim
                    {
                        ReferenceId = claimRef,
                        AccountLogin = account.LoginName,
                        Amount = takenZen,
                        Claiming = true,
                        Paid = false,
                        CreatedAtUtc = now,
                    });
                }
            }

            if (supportsCoins && state.PendingCoinsByAccount.TryGetValue(account.LoginName, out var coins))
            {
                takenCoins = new PendingCoinBalance
                {
                    WCoinC = TakeCoin(coins.WCoinC, account.WCoinC, v => coins.WCoinC = v),
                    WCoinP = TakeCoin(coins.WCoinP, account.WCoinP, v => coins.WCoinP = v),
                    GoblinPoints = TakeCoin(coins.GoblinPoints, account.GoblinPoints, v => coins.GoblinPoints = v),
                };
                if (coins.WCoinC == 0 && coins.WCoinP == 0 && coins.GoblinPoints == 0)
                {
                    state.PendingCoinsByAccount.Remove(account.LoginName);
                }

                if (takenCoins.WCoinC > 0 || takenCoins.WCoinP > 0 || takenCoins.GoblinPoints > 0)
                {
                    state.PendingCoinClaims.Add(new MarketPendingCoinClaim
                    {
                        ReferenceId = claimRef,
                        AccountLogin = account.LoginName,
                        WCoinC = takenCoins.WCoinC,
                        WCoinP = takenCoins.WCoinP,
                        GoblinPoints = takenCoins.GoblinPoints,
                        Claiming = true,
                        Paid = false,
                        CreatedAtUtc = now,
                    });
                }
            }

            return state;
        });

        if (takenZen <= 0 && takenCoins.WCoinC <= 0 && takenCoins.WCoinP <= 0 && takenCoins.GoblinPoints <= 0)
        {
            result.Error = "nothingToClaim";
            result.Success = false;
            return;
        }

        if (takenZen > 0 && !player.TryAddMoney((int)takenZen))
        {
            RefundPending(takenZen, takenCoins, removeClaim: true);
            result.Error = "zenCapReached";
            result.Success = false;
            return;
        }

        var addedWc = 0;
        var addedWp = 0;
        var addedGp = 0;
        if (takenCoins.WCoinC > 0)
        {
            account.TryChangeCoins(CashShopCoinType.WCoinC, (int)takenCoins.WCoinC, out addedWc);
        }

        if (takenCoins.WCoinP > 0)
        {
            account.TryChangeCoins(CashShopCoinType.WCoinP, (int)takenCoins.WCoinP, out addedWp);
        }

        if (takenCoins.GoblinPoints > 0)
        {
            account.TryChangeCoins(CashShopCoinType.GoblinPoints, (int)takenCoins.GoblinPoints, out addedGp);
        }

        var outcome = await this.SavePlayerOutcomeAsync(player, claimRef, requireSync).ConfigureAwait(false);
        if (outcome == MarketSaveOutcome.DefinitiveFailure)
        {
            RollbackBalances();
            RefundPending(takenZen, takenCoins, removeClaim: true);
            result.Error = "saveFailed";
            result.Success = false;
            return;
        }

        if (outcome == MarketSaveOutcome.Unknown)
        {
            // Row 12: Keep Claiming mark intact until receipt lookup settles it.
            player.ShowMessage(() => player.GetText("Claim pending confirmation. Please relog to check.", "Nhận tiền đang chờ xác nhận. Vui lòng đăng nhập lại để kiểm tra."));
            result.Error = "claimPending";
            result.Success = false;
            return;
        }

        if (takenZen > 0 || takenCoins.WCoinC > 0 || takenCoins.WCoinP > 0 || takenCoins.GoblinPoints > 0)
        {
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                var zenClaim = state.PendingZenClaims.FirstOrDefault(c => string.Equals(c.ReferenceId, claimRef, StringComparison.Ordinal));
                if (zenClaim is not null)
                {
                    zenClaim.Claiming = false;
                    zenClaim.Paid = true;
                }

                var coinClaim = state.PendingCoinClaims.FirstOrDefault(c => string.Equals(c.ReferenceId, claimRef, StringComparison.Ordinal));
                if (coinClaim is not null)
                {
                    coinClaim.Claiming = false;
                    coinClaim.Paid = true;
                }

                state.AppliedOperationRefs.Add(claimRef);
                return state;
            });
        }

        result.ClaimedZen = takenZen;
        result.ClaimedCoins = new PendingCoinBalance { WCoinC = addedWc, WCoinP = addedWp, GoblinPoints = addedGp };
        if (takenZen > 0)
        {
            player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        result.Success = true;
        return;

        static long TakeCoin(long pending, int current, Action<long> setRemaining)
        {
            if (pending <= 0)
            {
                return 0;
            }

            var headroom = Math.Max(0L, (long)int.MaxValue - current);
            var take = Math.Min(pending, headroom);
            setRemaining(pending - take);
            return take;
        }

        void RollbackBalances()
        {
            if (takenZen > 0)
            {
                player.TryRemoveMoney((int)takenZen);
            }

            if (addedWc > 0)
            {
                account.TryChangeCoins(CashShopCoinType.WCoinC, -addedWc, out _);
            }

            if (addedWp > 0)
            {
                account.TryChangeCoins(CashShopCoinType.WCoinP, -addedWp, out _);
            }

            if (addedGp > 0)
            {
                account.TryChangeCoins(CashShopCoinType.GoblinPoints, -addedGp, out _);
            }
        }

        void RefundPending(long zenAmount, PendingCoinBalance coinAmounts, bool removeClaim)
        {
            this.StateStore.Update<MarketState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new MarketState();
                if (removeClaim)
                {
                    state.PendingZenClaims.RemoveAll(c => string.Equals(c.ReferenceId, claimRef, StringComparison.Ordinal));
                    state.PendingCoinClaims.RemoveAll(c => string.Equals(c.ReferenceId, claimRef, StringComparison.Ordinal));
                }

                if (zenAmount > 0)
                {
                    state.PendingZenByAccount[account.LoginName] = state.PendingZenByAccount.GetValueOrDefault(account.LoginName) + zenAmount;
                }

                if (coinAmounts.WCoinC > 0)
                {
                    AddPendingCoin(state, account.LoginName, CashShopCoinType.WCoinC, coinAmounts.WCoinC);
                }

                if (coinAmounts.WCoinP > 0)
                {
                    AddPendingCoin(state, account.LoginName, CashShopCoinType.WCoinP, coinAmounts.WCoinP);
                }

                if (coinAmounts.GoblinPoints > 0)
                {
                    AddPendingCoin(state, account.LoginName, CashShopCoinType.GoblinPoints, coinAmounts.GoblinPoints);
                }

                return state;
            });
        }
    }

    private async ValueTask<MarketReceiptStatus> LookupDurableReceiptAsync(
        IPersistenceContextProvider persistenceContextProvider,
        GameConfiguration configuration,
        string referenceId,
        ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(referenceId))
        {
            return MarketReceiptStatus.Absent;
        }

        var normalizedRef = referenceId.Trim();
        try
        {
            using var context = persistenceContextProvider.CreateNewPlayerContext(configuration);
            var existingOp = await context.GetAssetOperationAsync(ToOperationId(normalizedRef)).ConfigureAwait(false);
            if (existingOp is not null)
            {
                return MarketReceiptStatus.Confirmed;
            }

            var cfg = this.Configuration ?? new MarketConfiguration();
            var state = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
            var coinAccountLogin = state?.PendingCoinPayouts
                .FirstOrDefault(p => string.Equals(p.ReferenceId, normalizedRef, StringComparison.Ordinal))?.SellerLogin;
            if (!string.IsNullOrWhiteSpace(coinAccountLogin))
            {
                var accountId = await context.GetAccountIdByLoginNameAsync(coinAccountLogin).ConfigureAwait(false);
                if (accountId is { } id && id != Guid.Empty && await HasDurableCoinGrantAsync(context, id, normalizedRef).ConfigureAwait(false))
                {
                    return MarketReceiptStatus.Confirmed;
                }
            }

            return MarketReceiptStatus.Absent;
        }
#pragma warning disable CA1031 // Unknown read outcome must never be guessed as confirmed or absent.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Could not look up durable market receipt {ReferenceId}.", normalizedRef);
            return MarketReceiptStatus.Unknown;
        }
    }

    private async ValueTask<MarketSaveOutcome> SavePlayerOutcomeAsync(Player player, string referenceId, bool requireSync = false)
    {
        if (player.SavesDisabled)
        {
            return MarketSaveOutcome.DefinitiveFailure;
        }

        if (this.SavePlayerWithOutcome is { } outcomeHook)
        {
            try
            {
                return await outcomeHook(player, referenceId).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Unknown exception from persistence must remain frozen.
            catch (Exception)
#pragma warning restore CA1031
            {
                return MarketSaveOutcome.Unknown;
            }
        }

        if (this.SavePlayer is { } customSave)
        {
            try
            {
                return customSave(player) ? MarketSaveOutcome.Saved : MarketSaveOutcome.DefinitiveFailure;
            }
#pragma warning disable CA1031 // Unknown exception from custom save hook must remain frozen.
            catch (Exception)
#pragma warning restore CA1031
            {
                return MarketSaveOutcome.Unknown;
            }
        }

        if (this.UseAssetOperationReceipts && !requireSync && player.Account is { } account && account.GetAccountId() is var accountId && accountId != Guid.Empty)
        {
            try
            {
                var request = new AssetOperationRequest
                {
                    OperationId = ToOperationId(referenceId),
                    AccountId = accountId,
                    Kind = "MarketOp",
                    PayloadHash = referenceId,
                    Source = SeasonRegistry.ToFeatureSeasonKey(player.GameContext.Realm),
                    Detail = referenceId,
                };
                if (SharedAccountStore.Current is ICoordinatedSharedCoinStore coordinatedStore)
                {
                    var coordinated = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(coordinatedStore, player, request.Source, request).ConfigureAwait(false);
                    return coordinated.Outcome switch
                    {
                        SharedCoinCommitOutcome.Committed or SharedCoinCommitOutcome.AlreadyCommitted => MarketSaveOutcome.Saved,
                        SharedCoinCommitOutcome.NoCoinChange => coordinated.IsSaved ? MarketSaveOutcome.Saved : MarketSaveOutcome.DefinitiveFailure,
                        SharedCoinCommitOutcome.Indeterminate => MarketSaveOutcome.Unknown,
                        _ => MarketSaveOutcome.DefinitiveFailure,
                    };
                }

                var status = await player.PersistenceContext.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
                return status is AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted
                    ? MarketSaveOutcome.Saved
                    : MarketSaveOutcome.DefinitiveFailure;
            }
            catch (PersistenceConflictException)
            {
                return MarketSaveOutcome.DefinitiveFailure;
            }
#pragma warning disable CA1031 // Indeterminate save exception must remain frozen until receipt lookup settles it.
            catch (Exception)
#pragma warning restore CA1031
            {
                return player.PersistenceContext.LastSaveFailedBeforeCommit
                    ? MarketSaveOutcome.DefinitiveFailure
                    : MarketSaveOutcome.Unknown;
            }
        }

        try
        {
            var saveTask = player.SaveProgressAsync();
            if (requireSync && !saveTask.IsCompletedSuccessfully)
            {
                throw new InvalidOperationException("Asynchronous persistence requires using the *Async method overload.");
            }

            var saved = await saveTask.ConfigureAwait(false);
            if (saved)
            {
                return MarketSaveOutcome.Saved;
            }

            return player.PersistenceContext.HasIndeterminateCoinCommit
                ? MarketSaveOutcome.Unknown
                : MarketSaveOutcome.DefinitiveFailure;
        }
#pragma warning disable CA1031 // Indeterminate save exception must remain frozen.
        catch (Exception)
#pragma warning restore CA1031
        {
            return MarketSaveOutcome.Unknown;
        }
    }

    private async ValueTask DeleteItemBestEffortAsync(Player player, Item item, bool requireSync = false)
    {
        try
        {
            var deleteTask = player.PersistenceContext.DeleteAsync(item);
            if (!deleteTask.IsCompletedSuccessfully && !requireSync)
            {
                await deleteTask.ConfigureAwait(false);
            }
        }
#pragma warning disable CA1031 // Rollback error must not mask the original market result.
        catch
#pragma warning restore CA1031
        {
        }
    }

    /// <summary>Persisted item market state document.</summary>
    public sealed class MarketState
    {
        /// <summary>Gets or sets accounts that paid seller access.</summary>
        public HashSet<string> SellerAccessPaid { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets or sets accounts that paid buyer access.</summary>
        public HashSet<string> BuyerAccessPaid { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets or sets active and in-flight listings.</summary>
        public List<MarketListing> Listings { get; set; } = [];

        /// <summary>Gets or sets pending Zen proceeds per account.</summary>
        public Dictionary<string, long> PendingZenByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets or sets pending coin proceeds per account.</summary>
        public Dictionary<string, PendingCoinBalance> PendingCoinsByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets or sets in-flight purchase reservations.</summary>
        public List<MarketPendingPurchase> PendingPurchases { get; set; } = [];

        /// <summary>Gets or sets pending item deliveries waiting in holding storage.</summary>
        public List<MarketPendingDelivery> PendingDeliveries { get; set; } = [];

        /// <summary>Gets or sets durable seller coin payouts queued for retry.</summary>
        public List<MarketPendingCoinPayout> PendingCoinPayouts { get; set; } = [];

        /// <summary>Gets or sets durable Zen claim records tracking Claiming/Paid state.</summary>
        public List<MarketPendingZenClaim> PendingZenClaims { get; set; } = [];

        public List<MarketPendingCoinClaim> PendingCoinClaims { get; set; } = [];

        /// <summary>Gets or sets non-purchased bound items set aside for host settlement when no holder is recorded.</summary>
        public List<MarketBoundHold> BoundHolds { get; set; } = [];

        /// <summary>Gets or sets in-flight access payment references awaiting receipt reconciliation.</summary>
        public HashSet<string> PendingAccessRefs { get; set; } = new(StringComparer.Ordinal);

        /// <summary>Gets or sets the owning account login for each pending access payment reference.</summary>
        public Dictionary<string, string> PendingAccessRefOwners { get; set; } = new(StringComparer.Ordinal);

        /// <summary>Gets or sets operation references already applied for idempotent replay protection.</summary>
        public HashSet<string> AppliedOperationRefs { get; set; } = new(StringComparer.Ordinal);

        /// <summary>Gets or sets recent market history lines.</summary>
        public List<string> History { get; set; } = [];
    }

    /// <summary>Pending coin balances owed to an account.</summary>
    public sealed class PendingCoinBalance
    {
        /// <summary>Gets or sets pending WCoinC amount.</summary>
        public long WCoinC { get; set; }

        /// <summary>Gets or sets pending WCoinP amount.</summary>
        public long WCoinP { get; set; }

        /// <summary>Gets or sets pending Goblin Points amount.</summary>
        public long GoblinPoints { get; set; }
    }

    /// <summary>A single market listing entry.</summary>
    public sealed class MarketListing
    {
        /// <summary>Gets or sets the listing identifier.</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

        /// <summary>Gets or sets the unique operation reference for listing creation.</summary>
        public string ReferenceId { get; set; } = string.Empty;

        /// <summary>Gets or sets the lifecycle status of the listing.</summary>
        public MarketListingStatus Status { get; set; } = MarketListingStatus.Active;

        /// <summary>Gets or sets the buyer login holding a <see cref="MarketListingStatus.PendingPurchase"/> reservation.</summary>
        public string? PendingBuyerLogin { get; set; }

        /// <summary>Gets or sets the active purchase reference identifier.</summary>
        public string? PendingPurchaseRef { get; set; }

        /// <summary>Gets or sets the seller account login.</summary>
        public string SellerLogin { get; set; } = string.Empty;

        /// <summary>Gets or sets the seller character name.</summary>
        public string SellerName { get; set; } = string.Empty;

        /// <summary>Gets or sets the canonical listing currency.</summary>
        public string Currency { get; set; } = "Zen";

        /// <summary>Gets or sets the listing price.</summary>
        public long Price { get; set; }

        /// <summary>Gets or sets the UTC timestamp when listed.</summary>
        public DateTime ListedAtUtc { get; set; }

        /// <summary>Gets or sets the UTC expiration timestamp.</summary>
        public DateTime ExpiresAtUtc { get; set; }

        /// <summary>Gets or sets the item group.</summary>
        public byte Group { get; set; }

        /// <summary>Gets or sets the item number.</summary>
        public short Number { get; set; }

        /// <summary>Gets or sets the item level.</summary>
        public byte Level { get; set; }

        /// <summary>Gets or sets the persisted item identifier.</summary>
        public Guid? ItemId { get; set; }

        /// <summary>Gets or sets the item serial.</summary>
        public Guid? Serial { get; set; }

        /// <summary>Gets or sets the captured item snapshot.</summary>
        public MarketItemSnapshot? ItemSnapshot { get; set; }
    }

    private sealed class MarketOpResult
    {
        public bool Success { get; set; }

        public string Error { get; set; } = string.Empty;

        public long ClaimedZen { get; set; }

        public PendingCoinBalance ClaimedCoins { get; set; } = new();

        public Guid? Serial { get; set; }

        public long Price { get; set; }

        public string Currency { get; set; } = string.Empty;
    }
}
