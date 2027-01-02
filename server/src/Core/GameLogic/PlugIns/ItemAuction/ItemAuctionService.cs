// <copyright file="ItemAuctionService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Player-to-player Item Auction service with write-ahead pending create/bid intents, atomic operation-ID receipts
/// for deliveries and payouts, outbid refunds, anti-snipe extensions, periodic 15-second settlement, login recovery/claim,
/// and strict public listing privacy.
/// </summary>
public sealed class ItemAuctionService
{
    /// <summary>Section key inside <see cref="IHnmoStateStore"/>.</summary>
    public const string SectionKey = "itemAuction";

    /// <summary>Fallback maximum inventory Zen when <see cref="Player.MaximumMoney"/> is unavailable.</summary>
    public const int FallbackMaximumMoney = 2_000_000_000;

    /// <summary>English notice shown when a coin payout cannot be credited right now.</summary>
    public const string CoinPayoutFailedMessageEn = "Your auction coin payout could not be delivered right now and stays saved for retry.";

    /// <summary>Vietnamese notice shown when a coin payout cannot be credited right now.</summary>
    public const string CoinPayoutFailedMessageVi = "Tiền coin đấu giá hiện chưa thể cộng vào tài khoản và vẫn được giữ an toàn để thử lại.";

    /// <summary>Maximum number of active listings returned by the public web response.</summary>
    public const int MaxPublicListings = 100;

    /// <summary>Default periodic settlement interval (15 seconds).</summary>
    public static readonly TimeSpan SettlementInterval = TimeSpan.FromSeconds(15);

    private static readonly ConditionalWeakTable<IGameContext, ItemAuctionService> ContextServices = new();

    /// <summary>Initializes a new instance of the <see cref="ItemAuctionService"/> class.</summary>
    /// <param name="stateStore">The persistent state store.</param>
    /// <param name="configuration">Optional host configuration (disabled by default).</param>
    /// <param name="logger">Optional logger.</param>
    public ItemAuctionService(IHnmoStateStore stateStore, ItemAuctionConfiguration? configuration = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        this.StateStore = stateStore;
        this.Configuration = configuration ?? new ItemAuctionConfiguration();
        this.Logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; }

    /// <summary>Gets or sets the auction configuration.</summary>
    public ItemAuctionConfiguration Configuration { get; set; }

    /// <summary>Gets or sets the logger.</summary>
    public ILogger Logger { get; set; }

    /// <summary>Gets or sets an optional outcome-aware save hook used by tests to simulate definitive failures or uncertain commits.</summary>
    public Func<Player, string, ValueTask<MarketSaveOutcome>>? SavePlayerWithOutcome { get; set; }

    /// <summary>Gets or sets an optional hook cleaning up an empty held storage row after a committed claim.</summary>
    public Action<Guid>? HeldStorageCleaner { get; set; }

    /// <summary>Gets or sets an optional hook checking whether an item is under post-escrow cooldown protection.</summary>
    public Func<Player, Item, bool>? IsItemCooldownProtected { get; set; }

    /// <summary>Binds <paramref name="service"/> to <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="service">The auction service.</param>
    public static void ConfigureForContext(IGameContext context, ItemAuctionService service)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(service);
        ContextServices.AddOrUpdate(context, service);
    }

    /// <summary>Gets the <see cref="ItemAuctionService"/> bound to <paramref name="context"/>, if any.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The service, or <c>null</c> when unconfigured.</returns>
    public static ItemAuctionService? ForContext(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ContextServices.TryGetValue(context, out var service) ? service : null;
    }

    /// <summary>Derives a deterministic <see cref="Guid"/> operation ID from a string reference.</summary>
    /// <param name="referenceId">The reference identifier.</param>
    /// <returns>The deterministic operation identifier.</returns>
    public static Guid ToOperationId(string referenceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(referenceId);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("hnmo:auction:" + referenceId.Trim()));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>Recovers pending intents and delivers pending auction items and payouts on player login when a service is bound.</summary>
    /// <param name="player">The entering player.</param>
    /// <returns>The task.</returns>
    public static async ValueTask ClaimOnLoginAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (ForContext(player.GameContext) is { } service)
        {
            _ = await service.ClaimPendingAsync(player).ConfigureAwait(false);
        }
    }

    /// <summary>Resolves English and Vietnamese display names for an auctioned item.</summary>
    /// <param name="snapshot">Optional item snapshot.</param>
    /// <param name="group">Fallback item group.</param>
    /// <param name="number">Fallback item number.</param>
    /// <param name="itemDefinitions">Optional item definition catalog.</param>
    /// <returns>English and Vietnamese item names.</returns>
    public static (string NameEn, string NameVi) ResolveItemNames(
        MarketItemSnapshot? snapshot,
        byte group,
        short number,
        IReadOnlyCollection<ItemDefinition>? itemDefinitions)
    {
        var def = FindDefinition(snapshot, group, number, itemDefinitions);
        if (def is null)
        {
            var fallback = $"Item {group}:{number}";
            return (fallback, fallback);
        }

        var nameEn = def.Name.GetTranslation(CultureInfo.InvariantCulture) ?? def.Name.ValueInNeutralLanguage ?? $"Item {group}:{number}";
        var nameVi = def.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) ?? nameEn;
        return (nameEn, nameVi);
    }

    /// <summary>
    /// Returns public auction listings without any account data (no seller or bidder login/ID/email).
    /// Character names for both seller and bidder are included ONLY when <see cref="ItemAuctionConfiguration.ShowSellerName"/> is <c>true</c>.
    /// </summary>
    /// <param name="includeClosed">Whether to include non-active auctions.</param>
    /// <returns>Public listing snapshots.</returns>
    public IReadOnlyList<ItemAuctionRecord> GetPublicListings(bool includeClosed = false)
    {
        var cfg = this.Configuration;
        var state = this.StateStore.Read<ItemAuctionState>(cfg.FileName, SectionKey);
        if (state is null)
        {
            return [];
        }

        return state.Auctions
            .Where(a => includeClosed || a.Status == ItemAuctionStatus.Active)
            .OrderBy(a => a.EndsAtUtc)
            .Select(a => new ItemAuctionRecord
            {
                Id = a.Id,
                SellerLogin = string.Empty,
                SellerCharacterName = cfg.ShowSellerName ? a.SellerCharacterName : string.Empty,
                Group = a.Group,
                Number = a.Number,
                Level = a.Level,
                OriginId = a.OriginId,
                ItemSnapshot = a.ItemSnapshot,
                Currency = a.Currency,
                StartingPrice = a.StartingPrice,
                CurrentBid = a.CurrentBid,
                HighestBidderLogin = string.Empty,
                HighestBidderCharacterName = cfg.ShowSellerName ? a.HighestBidderCharacterName : string.Empty,
                BidCount = a.BidCount,
                CreatedAtUtc = a.CreatedAtUtc,
                EndsAtUtc = a.EndsAtUtc,
                Status = a.Status,
                Version = a.Version,
            })
            .ToList();
    }

    /// <summary>Returns active, unexpired auctions where <paramref name="accountLogin"/> is the seller or current highest bidder, ordered soonest-ending first.</summary>
    /// <param name="accountLogin">The caller's account login.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <returns>Matching active auctions.</returns>
    public IReadOnlyList<ItemAuctionRecord> GetParticipantActiveAuctions(string accountLogin, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(accountLogin))
        {
            return [];
        }

        var cfg = this.Configuration;
        var state = this.StateStore.Read<ItemAuctionState>(cfg.FileName, SectionKey);
        if (state is null)
        {
            return [];
        }

        var utc = nowUtc.ToUniversalTime();
        return state.Auctions
            .Where(a => a.Status == ItemAuctionStatus.Active
                && a.EndsAtUtc > utc
                && (string.Equals(a.SellerLogin, accountLogin, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(a.HighestBidderLogin, accountLogin, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(a => a.EndsAtUtc)
            .ToList();
    }

    /// <summary>Builds the redacted, versioned, non-cached public auction listing response.</summary>
    /// <param name="itemDefinitions">Optional catalog used to resolve English and Vietnamese item names.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The public listing response.</returns>
    public ItemAuctionPublicResponse GetPublicListingResponse(IReadOnlyCollection<ItemDefinition>? itemDefinitions, DateTime utcNow)
    {
        var cfg = this.Configuration;
        var utc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var serverMs = new DateTimeOffset(utc).ToUnixTimeMilliseconds();

        if (!cfg.CommunityPagesEnabled)
        {
            return new ItemAuctionPublicResponse(1, false, false, serverMs, false, []);
        }

        if (!cfg.PublicPageEnabled || !cfg.Enabled)
        {
            return new ItemAuctionPublicResponse(1, false, true, serverMs, cfg.ShowSellerName, []);
        }

        var state = this.StateStore.Read<ItemAuctionState>(cfg.FileName, SectionKey);
        if (state is null)
        {
            return new ItemAuctionPublicResponse(1, true, true, serverMs, cfg.ShowSellerName, []);
        }

        var entries = state.Auctions
            .Where(a => a.Status == ItemAuctionStatus.Active && a.EndsAtUtc > utc)
            .OrderBy(a => a.EndsAtUtc)
            .Take(MaxPublicListings)
            .Select(a => BuildPublicEntry(a, cfg.ShowSellerName, itemDefinitions))
            .ToList();

        return new ItemAuctionPublicResponse(1, true, true, serverMs, cfg.ShowSellerName, entries);
    }

    /// <summary>Creates an auction by recording a durable pending create intent first, then escrowing the item and charging the Zen fee atomically with its operation ID.</summary>
    /// <param name="player">The seller.</param>
    /// <param name="slot">The bag slot of the item.</param>
    /// <param name="currency">The auction currency.</param>
    /// <param name="startingPrice">The starting price.</param>
    /// <param name="durationHours">Optional duration in hours (clamped to configured bounds).</param>
    /// <returns>The operation result.</returns>
    public ValueTask<ItemAuctionResult> CreateAuctionAsync(Player player, byte slot, string currency, long startingPrice, int? durationHours = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.RunPersistenceExclusiveAsync(() => this.CreateAuctionCoreAsync(player, slot, currency, startingPrice, durationHours));
    }

    /// <summary>Places a bid by recording a durable pending bid intent first, then deducting funds atomically with its operation ID.</summary>
    /// <param name="player">The bidder.</param>
    /// <param name="auctionId">The auction identifier.</param>
    /// <param name="bidAmount">The bid amount.</param>
    /// <returns>The operation result.</returns>
    public ValueTask<ItemAuctionResult> PlaceBidAsync(Player player, string auctionId, long bidAmount)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.RunPersistenceExclusiveAsync(() => this.PlaceBidCoreAsync(player, auctionId, bidAmount));
    }

    /// <summary>Cancels an active auction owned by <paramref name="player"/> when zero bids have been placed, and attempts immediate item return.</summary>
    /// <param name="player">The seller.</param>
    /// <param name="auctionId">The auction identifier.</param>
    /// <returns>The operation result.</returns>
    public ValueTask<ItemAuctionResult> CancelAuctionAsync(Player player, string auctionId)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.RunPersistenceExclusiveAsync(() => this.CancelAuctionCoreAsync(player, auctionId));
    }

    /// <summary>Settles any ended active auctions, returning zero-bid items and delivering won items plus net seller proceeds.</summary>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="logger">Optional logger override.</param>
    /// <returns>The number of auctions settled.</returns>
    public int SettleEndedAuctions(DateTime nowUtc, ILogger? logger = null)
    {
        var activeLogger = logger ?? this.Logger;
        var cfg = this.Configuration;
        var utc = nowUtc.ToUniversalTime();
        var settledCount = 0;
        try
        {
            _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new ItemAuctionState();
                foreach (var auction in state.Auctions)
                {
                    if (auction.Status != ItemAuctionStatus.Active || auction.EndsAtUtc > utc)
                    {
                        continue;
                    }

                    auction.Version++;
                    if (auction.BidCount == 0 || string.IsNullOrWhiteSpace(auction.HighestBidderLogin))
                    {
                        auction.Status = ItemAuctionStatus.ExpiredNoBids;
                        state.PendingDeliveries.Add(new ItemAuctionPendingDelivery
                        {
                            OperationId = Guid.CreateVersion7(),
                            AuctionId = auction.Id,
                            RecipientLogin = auction.SellerLogin,
                            OriginalHolderLogin = auction.SellerLogin,
                            Reason = "noBids",
                            OriginId = auction.OriginId,
                            ItemSnapshot = auction.ItemSnapshot,
                            HeldStorageId = auction.HeldStorageId,
                            CreatedAtUtc = utc,
                        });
                        AppendActivity(state, cfg, $"{utc:O} expired_no_bids {auction.Id} seller={auction.SellerLogin}");
                    }
                    else
                    {
                        auction.Status = ItemAuctionStatus.Settled;
                        state.PendingDeliveries.Add(new ItemAuctionPendingDelivery
                        {
                            OperationId = Guid.CreateVersion7(),
                            AuctionId = auction.Id,
                            RecipientLogin = auction.HighestBidderLogin,
                            OriginalHolderLogin = auction.SellerLogin,
                            Reason = "won",
                            OriginId = auction.OriginId,
                            ItemSnapshot = auction.ItemSnapshot,
                            HeldStorageId = auction.HeldStorageId,
                            CreatedAtUtc = utc,
                        });

                        var (fee, net) = cfg.ComputeSaleFee(auction.CurrentBid);
                        if (net > 0)
                        {
                            state.PendingPayouts.Add(new ItemAuctionPendingPayout
                            {
                                OperationId = Guid.CreateVersion7(),
                                AuctionId = auction.Id,
                                RecipientLogin = auction.SellerLogin,
                                Currency = auction.Currency,
                                Amount = net,
                                Reason = "saleProceeds",
                                CreatedAtUtc = utc,
                            });
                        }

                        AppendActivity(state, cfg, $"{utc:O} settled {auction.Id} winner={auction.HighestBidderLogin} bid={auction.CurrentBid} fee={fee} net={net} {auction.Currency}");
                    }

                    settledCount++;
                }

                return state;
            });
        }
#pragma warning disable CA1031 // Settlement errors are logged and retried on the next 15-second tick.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            activeLogger.LogWarning(ex, "Item auction settlement failed; will retry on the next tick.");
            return 0;
        }

        return settledCount;
    }

    /// <summary>Reconciles any in-flight pending creates/bids for <paramref name="player"/> by checking their durable operation receipts.</summary>
    /// <param name="player">The player whose pending operations to recover.</param>
    /// <returns>The number of pending create/bid intents reconciled.</returns>
    public ValueTask<int> RecoverPendingOperationsAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.RunPersistenceExclusiveAsync(() => this.RecoverPendingOperationsCoreAsync(player));
    }

    /// <summary>Reconciles pending creates/bids, settles ended auctions, and claims all deliverable items and payouts for <paramref name="player"/>.</summary>
    /// <param name="player">The claiming player.</param>
    /// <returns>The claim summary.</returns>
    public async ValueTask<ItemAuctionResult> ClaimPendingAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        _ = await this.RecoverPendingOperationsAsync(player).ConfigureAwait(false);
        _ = this.SettleEndedAuctions(player.GameContext.Clock.UtcNow, player.Logger);
        return await player.RunPersistenceExclusiveAsync(() => this.ClaimPendingCoreAsync(player)).ConfigureAwait(false);
    }

    private static ItemDefinition? FindDefinition(
        MarketItemSnapshot? snapshot,
        byte group,
        short number,
        IReadOnlyCollection<ItemDefinition>? itemDefinitions)
    {
        if (itemDefinitions is null || itemDefinitions.Count == 0)
        {
            return null;
        }

        if (snapshot?.DefinitionId is { } id && id != Guid.Empty
            && itemDefinitions.FirstOrDefault(d => d.GetId() == id) is { } byId)
        {
            return byId;
        }

        return itemDefinitions.FirstOrDefault(d => d.Group == group && d.Number == number);
    }

    private static string BuildItemIconUrl(
        MarketItemSnapshot? snapshot,
        byte group,
        short number,
        byte level,
        IReadOnlyCollection<ItemDefinition>? itemDefinitions)
    {
        var def = FindDefinition(snapshot, group, number, itemDefinitions);
        var isWearable = def is not null ? def.ItemSlot is not null : group < 12;
        var options = snapshot?.Options ?? [];
        var hasAncient = (snapshot?.ItemSets.Count ?? 0) > 0
            || options.Any(o => o.OptionTypeId == ItemOptionTypes.AncientBonus.Id || o.OptionTypeId == ItemOptionTypes.AncientOption.Id);
        var hasExcellent = options.Any(o => o.OptionTypeId == ItemOptionTypes.Excellent.Id);
        return ItemExtensions.BuildIconPath(group, number, level, def?.IsWing() ?? false, isWearable, hasAncient, hasExcellent, leadingSlash: true);
    }

    private static ItemAuctionPublicEntry BuildPublicEntry(
        ItemAuctionRecord auction,
        bool showSellerName,
        IReadOnlyCollection<ItemDefinition>? itemDefinitions)
    {
        var snapshot = auction.ItemSnapshot;
        var options = snapshot?.Options ?? [];
        var hasLuck = options.Any(o => o.OptionTypeId == ItemOptionTypes.Luck.Id);
        var optionLevel = options
            .Where(o => o.OptionTypeId == ItemOptionTypes.Option.Id)
            .Select(o => o.Level)
            .DefaultIfEmpty(0)
            .Max();
        var excellentMask = 0;
        foreach (var opt in options)
        {
            if ((opt.OptionTypeId == ItemOptionTypes.Excellent.Id || opt.OptionTypeId == ItemOptionTypes.Wing.Id)
                && opt.Number is >= 1 and <= 31)
            {
                excellentMask |= 1 << (opt.Number - 1);
            }
        }

        var (nameEn, nameVi) = ResolveItemNames(snapshot, auction.Group, auction.Number, itemDefinitions);
        var iconUrl = BuildItemIconUrl(snapshot, auction.Group, auction.Number, auction.Level, itemDefinitions);
        var endUtc = auction.EndsAtUtc.Kind == DateTimeKind.Utc
            ? auction.EndsAtUtc
            : DateTime.SpecifyKind(auction.EndsAtUtc, DateTimeKind.Utc);
        var endMs = new DateTimeOffset(endUtc).ToUnixTimeMilliseconds();

        return new ItemAuctionPublicEntry(
            auction.Group,
            auction.Number,
            auction.Level,
            snapshot?.HasSkill ?? false,
            hasLuck,
            optionLevel,
            excellentMask,
            nameEn,
            nameVi,
            iconUrl,
            auction.Currency,
            auction.StartingPrice,
            auction.CurrentBid,
            auction.BidCount,
            endMs,
            showSellerName ? auction.SellerCharacterName : string.Empty);
    }

    private static bool IsCurrencyAllowed(IGameContext context, ItemAuctionConfiguration cfg, string? currency, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(currency))
        {
            return false;
        }

        if (string.Equals(currency, "Zen", StringComparison.OrdinalIgnoreCase))
        {
            canonical = "Zen";
            return cfg.AllowZen;
        }

        var supportsCashShop = SeasonRegistry.Get(context.Realm).SupportsCashShop
            && (context.Realm != RealmKind.Classic || CashShopFeaturePlugIn.GetSettings(context) is not null);
        if (!supportsCashShop)
        {
            return false;
        }

        if (string.Equals(currency, nameof(CashShopCoinType.WCoinC), StringComparison.OrdinalIgnoreCase))
        {
            canonical = nameof(CashShopCoinType.WCoinC);
            return cfg.AllowWCoinC;
        }

        if (string.Equals(currency, nameof(CashShopCoinType.WCoinP), StringComparison.OrdinalIgnoreCase))
        {
            canonical = nameof(CashShopCoinType.WCoinP);
            return cfg.AllowWCoinP;
        }

        if (string.Equals(currency, nameof(CashShopCoinType.GoblinPoints), StringComparison.OrdinalIgnoreCase))
        {
            canonical = nameof(CashShopCoinType.GoblinPoints);
            return cfg.AllowGoblinPoints;
        }

        return false;
    }

    private static bool TryParseCoinType(string currency, out CashShopCoinType coinType)
    {
        coinType = default;
        if (string.Equals(currency, nameof(CashShopCoinType.WCoinC), StringComparison.OrdinalIgnoreCase))
        {
            coinType = CashShopCoinType.WCoinC;
            return true;
        }

        if (string.Equals(currency, nameof(CashShopCoinType.WCoinP), StringComparison.OrdinalIgnoreCase))
        {
            coinType = CashShopCoinType.WCoinP;
            return true;
        }

        if (string.Equals(currency, nameof(CashShopCoinType.GoblinPoints), StringComparison.OrdinalIgnoreCase))
        {
            coinType = CashShopCoinType.GoblinPoints;
            return true;
        }

        return false;
    }

    private static bool IsPlayerBusy(Player player)
        => player.SavesDisabled
            || !player.IsAlive
            || player.IsLeaving
            || player.HasOfferedItems
            || player.TradeSession is not null
            || player.OpenedNpc is not null
            || player.Vault is not null
            || player.DuelRoom is not null
            || player.PlayerState.CurrentState != PlayerState.EnteredWorld;

    private static ItemAuctionResult Fail(Player player, string error, string messageEn, string messageVi)
    {
        player.ShowMessage(() => player.GetText(messageEn, messageVi));
        return new ItemAuctionResult
        {
            Success = false,
            Error = error,
            MessageEn = messageEn,
            MessageVi = messageVi,
        };
    }

    private static void AppendActivity(ItemAuctionState state, ItemAuctionConfiguration cfg, string entry)
    {
        state.ActivityLog.Add(entry);
        var max = Math.Max(10, cfg.MaxActivityEntries);
        if (state.ActivityLog.Count > max)
        {
            state.ActivityLog.RemoveRange(0, state.ActivityLog.Count - max);
        }
    }

    private static int GetMaximumMoney(Player player)
        => player.MaximumMoney > 0 ? player.MaximumMoney : FallbackMaximumMoney;

    private static long GetMaxAllowedAmount(Player player, string canonicalCurrency)
        => string.Equals(canonicalCurrency, "Zen", StringComparison.OrdinalIgnoreCase)
            ? GetMaximumMoney(player)
            : int.MaxValue;

    private static Guid ResolveOperationId(Guid storedOperationId, string referenceId)
        => storedOperationId != Guid.Empty ? storedOperationId : ToOperationId(referenceId);

    private static string ApplyCommittedCreate(ItemAuctionState state, ItemAuctionPendingCreate pending, ItemAuctionConfiguration cfg, DateTime nowUtc)
    {
        var opKey = pending.OperationId.ToString("N");
        state.PendingCreates.RemoveAll(c => c.OperationId == pending.OperationId);
        if (!state.AppliedOperationRefs.Add(opKey))
        {
            return pending.AuctionId;
        }

        if (state.Auctions.Any(a => string.Equals(a.Id, pending.AuctionId, StringComparison.Ordinal)))
        {
            return pending.AuctionId;
        }

        var record = new ItemAuctionRecord
        {
            Id = pending.AuctionId,
            SellerLogin = pending.SellerLogin,
            SellerCharacterName = pending.SellerCharacterName,
            Group = pending.Group,
            Number = pending.Number,
            Level = pending.Level,
            OriginId = pending.OriginId,
            ItemSnapshot = pending.ItemSnapshot,
            Currency = pending.Currency,
            StartingPrice = pending.StartingPrice,
            CurrentBid = 0,
            BidCount = 0,
            CreatedAtUtc = pending.CreatedAtUtc,
            EndsAtUtc = pending.EndsAtUtc,
            Status = ItemAuctionStatus.Active,
            Version = 1,
        };
        state.Auctions.Add(record);
        AppendActivity(state, cfg, $"{nowUtc:O} create {record.Id} seller={pending.SellerLogin} item={pending.Group}:{pending.Number}+{pending.Level} start={pending.StartingPrice} {pending.Currency}");
        return record.Id;
    }

    private static bool ApplyCommittedBid(ItemAuctionState state, ItemAuctionPendingBid pending, ItemAuctionConfiguration cfg, DateTime nowUtc)
    {
        var opKey = pending.OperationId.ToString("N");
        state.PendingBids.RemoveAll(b => b.OperationId == pending.OperationId);
        if (!state.AppliedOperationRefs.Add(opKey))
        {
            return true;
        }

        var target = state.Auctions.FirstOrDefault(a => string.Equals(a.Id, pending.AuctionId, StringComparison.Ordinal));
        var required = target is null ? null : cfg.ComputeMinimumNextBid(target.CurrentBid, target.StartingPrice, target.BidCount);
        var rejected = target is null
            || target.Status != ItemAuctionStatus.Active
            || target.EndsAtUtc <= nowUtc
            || string.Equals(target.SellerLogin, pending.BidderLogin, StringComparison.OrdinalIgnoreCase)
            || string.Equals(target.HighestBidderLogin, pending.BidderLogin, StringComparison.OrdinalIgnoreCase)
            || required is null
            || pending.BidAmount < required.Value;

        if (rejected)
        {
            // Funds were already saved atomically with the bidder's operation receipt; queue a guaranteed full refund payout.
            state.PendingPayouts.Add(new ItemAuctionPendingPayout
            {
                OperationId = Guid.CreateVersion7(),
                AuctionId = pending.AuctionId,
                RecipientLogin = pending.BidderLogin,
                Currency = pending.Currency,
                Amount = pending.BidAmount,
                Reason = "outbidRefund",
                CreatedAtUtc = nowUtc,
            });
            AppendActivity(state, cfg, $"{nowUtc:O} bid_refund_queued {pending.AuctionId} bidder={pending.BidderLogin} amount={pending.BidAmount} {pending.Currency}");
            return false;
        }

        if (target!.BidCount > 0 && target.CurrentBid > 0 && !string.IsNullOrWhiteSpace(target.HighestBidderLogin))
        {
            state.PendingPayouts.Add(new ItemAuctionPendingPayout
            {
                OperationId = Guid.CreateVersion7(),
                AuctionId = target.Id,
                RecipientLogin = target.HighestBidderLogin,
                Currency = target.Currency,
                Amount = target.CurrentBid,
                Reason = "outbidRefund",
                CreatedAtUtc = nowUtc,
            });
        }

        target.CurrentBid = pending.BidAmount;
        target.HighestBidderLogin = pending.BidderLogin;
        target.HighestBidderCharacterName = pending.BidderCharacterName;
        target.BidCount++;
        target.Version++;

        var extSeconds = Math.Clamp(cfg.AntiSnipeExtensionSeconds, 0, 600);
        if (extSeconds > 0)
        {
            var ext = TimeSpan.FromSeconds(extSeconds);
            if (target.EndsAtUtc - nowUtc <= ext)
            {
                target.EndsAtUtc = nowUtc + ext;
            }
        }

        AppendActivity(state, cfg, $"{nowUtc:O} bid {target.Id} bidder={pending.BidderLogin} amount={pending.BidAmount} {target.Currency}");
        return true;
    }

    private static async ValueTask<bool> IsOperationCommittedAsync(Player player, Guid operationId)
    {
        if (operationId == Guid.Empty)
        {
            return false;
        }

        return await player.PersistenceContext.GetAssetOperationAsync(operationId).ConfigureAwait(false) is not null;
    }

    private async ValueTask<int> RecoverPendingOperationsCoreAsync(Player player)
    {
        if (player.Account is not { } account)
        {
            return 0;
        }

        var cfg = this.Configuration;
        var state = this.StateStore.Read<ItemAuctionState>(cfg.FileName, SectionKey);
        if (state is null)
        {
            return 0;
        }

        var nowUtc = player.GameContext.Clock.UtcNow.ToUniversalTime();
        var reconciled = 0;

        var myCreates = state.PendingCreates
            .Where(c => string.Equals(c.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var pending in myCreates)
        {
            var committed = await IsOperationCommittedAsync(player, pending.OperationId).ConfigureAwait(false);
            _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
            {
                var next = existing ?? new ItemAuctionState();
                if (committed)
                {
                    _ = ApplyCommittedCreate(next, pending, cfg, nowUtc);
                }
                else
                {
                    next.PendingCreates.RemoveAll(c => c.OperationId == pending.OperationId);
                    AppendActivity(next, cfg, $"{nowUtc:O} create_aborted {pending.AuctionId} seller={pending.SellerLogin}");
                }

                return next;
            });
            reconciled++;
        }

        var myBids = state.PendingBids
            .Where(b => string.Equals(b.BidderLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var pending in myBids)
        {
            var committed = await IsOperationCommittedAsync(player, pending.OperationId).ConfigureAwait(false);
            _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
            {
                var next = existing ?? new ItemAuctionState();
                if (committed)
                {
                    _ = ApplyCommittedBid(next, pending, cfg, nowUtc);
                }
                else
                {
                    next.PendingBids.RemoveAll(b => b.OperationId == pending.OperationId);
                    AppendActivity(next, cfg, $"{nowUtc:O} bid_aborted {pending.AuctionId} bidder={pending.BidderLogin}");
                }

                return next;
            });
            reconciled++;
        }

        return reconciled;
    }

    private async ValueTask<ItemAuctionResult> CreateAuctionCoreAsync(Player player, byte slot, string currency, long startingPrice, int? durationHours)
    {
        var cfg = this.Configuration;
        if (!cfg.Enabled)
        {
            return Fail(player, "disabled", "Item auctions are disabled.", "Đấu giá vật phẩm đang tắt.");
        }

        if (cfg.IsClosing)
        {
            return Fail(player, "closing", "The auction house is closing; new listings are disabled.", "Nhà đấu giá đang đóng; không thể đăng vật phẩm mới.");
        }

        if (player.Account is not { } account || player.SelectedCharacter is not { } character || player.Inventory is not { } inventory)
        {
            return Fail(player, "invalid", "You cannot create an auction right now.", "Bạn không thể tạo đấu giá lúc này.");
        }

        if (IsPlayerBusy(player))
        {
            return Fail(player, "busy", "Close all windows and finish trading before creating an auction.", "Hãy đóng mọi cửa sổ và hoàn tất giao dịch trước khi đăng đấu giá.");
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            return Fail(player, "safeZoneOnly", "You must be in a safe zone to create an auction.", "Bạn phải đứng trong khu an toàn để đăng đấu giá.");
        }

        if (startingPrice <= 0)
        {
            return Fail(player, "invalidPrice", "Starting price must be positive.", "Giá khởi điểm phải lớn hơn 0.");
        }

        if (!IsCurrencyAllowed(player.GameContext, cfg, currency, out var canonicalCurrency))
        {
            return Fail(player, "currencyDisabled", "This currency is not available for auctions.", "Loại tiền này không khả dụng cho đấu giá.");
        }

        var maxStartingPrice = GetMaxAllowedAmount(player, canonicalCurrency);
        if (startingPrice > maxStartingPrice)
        {
            return Fail(
                player,
                "priceTooHigh",
                $"Starting price exceeds the maximum allowed amount ({maxStartingPrice.ToString(CultureInfo.InvariantCulture)}).",
                $"Giá khởi điểm vượt quá mức tối đa cho phép ({maxStartingPrice.ToString(CultureInfo.InvariantCulture)}).");
        }

        if (slot < StorageLayout.Inventory.SingleSlotCount || slot == EquipmentSlots.PentagramSlot || inventory.GetItem(slot) is not { Definition: { } def } item)
        {
            return Fail(player, "invalidSlot", "Choose a valid item from your bag.", "Hãy chọn vật phẩm hợp lệ trong túi đồ.");
        }

        if (def.IsQuestItem)
        {
            return Fail(player, "questItem", "Quest items cannot be auctioned.", "Vật phẩm nhiệm vụ không thể đấu giá.");
        }

        if (player.GameContext.Restrictions.IsBound(item))
        {
            return Fail(player, "boundItem", "Bound items cannot be auctioned.", "Vật phẩm khóa tài khoản không thể đấu giá.");
        }

        if (AccountSafetyPlugIn.Find(player.GameContext)?.IsItemLocked(player, item) is true)
        {
            return Fail(player, "itemLocked", "This item is locked. Unlock it first.", "Vật phẩm đang bị khóa. Hãy mở khóa trước.");
        }

        if (this.IsItemCooldownProtected?.Invoke(player, item) is true)
        {
            return Fail(player, "cooldownProtected", "This item is still under cooldown protection.", "Vật phẩm vẫn đang trong thời gian chờ bảo vệ.");
        }

        var itemKey = $"{def.Group}:{def.Number}";
        if (cfg.BannedItems.Contains(itemKey, StringComparer.OrdinalIgnoreCase))
        {
            return Fail(player, "bannedItem", "This item is not allowed on the auction house.", "Vật phẩm này không được phép đấu giá.");
        }

        var listingFee = Math.Clamp(cfg.ListingZenFee, 0L, 100_000_000L);
        if (listingFee > 0 && player.Money < listingFee)
        {
            return Fail(player, "notEnoughZen", "You do not have enough Zen for the listing fee.", "Bạn không đủ Zen để trả phí đăng đấu giá.");
        }

        var originId = item.EnsureSerial();
        var snapshot = MarketItemSnapshot.Capture(item);
        var nowUtc = player.GameContext.Clock.UtcNow.ToUniversalTime();
        var pending = new ItemAuctionPendingCreate
        {
            OperationId = Guid.CreateVersion7(),
            AuctionId = Guid.NewGuid().ToString("N")[..12],
            SellerLogin = account.LoginName,
            SellerCharacterName = character.Name,
            Group = def.Group,
            Number = def.Number,
            Level = item.Level,
            OriginId = originId,
            ItemSnapshot = snapshot,
            Currency = canonicalCurrency,
            StartingPrice = startingPrice,
            ListingZenFee = listingFee,
            CreatedAtUtc = nowUtc,
            EndsAtUtc = nowUtc.AddHours(cfg.ClampDurationHours(durationHours)),
        };

        // STEP 1: Record durable pending create intent BEFORE taking the seller's item or listing fee.
        var preReject = string.Empty;
        _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new ItemAuctionState();
            if (this.Configuration.IsClosing)
            {
                preReject = "closing";
                return state;
            }

            var myCount = state.Auctions.Count(a => a.Status == ItemAuctionStatus.Active && string.Equals(a.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
                + state.PendingCreates.Count(c => string.Equals(c.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase));
            if (myCount >= Math.Clamp(cfg.MaxActiveAuctionsPerAccount, 1, 50))
            {
                preReject = "limitReached";
                return state;
            }

            if (state.Auctions.Any(a => a.Status == ItemAuctionStatus.Active && a.OriginId == originId)
                || state.PendingCreates.Any(c => c.OriginId == originId))
            {
                preReject = "duplicateItem";
                return state;
            }

            state.PendingCreates.Add(pending);
            return state;
        });

        if (preReject.Length > 0)
        {
            return preReject switch
            {
                "closing" => Fail(player, preReject, "The auction house is closing; new listings are disabled.", "Nhà đấu giá đang đóng; không thể đăng vật phẩm mới."),
                "limitReached" => Fail(player, preReject, "You have reached your active auction limit.", "Bạn đã đạt giới hạn số phiên đấu giá đang hoạt động."),
                _ => Fail(player, preReject, "This item is already listed in an active auction.", "Vật phẩm này đang nằm trong một phiên đấu giá khác."),
            };
        }

        // STEP 2: Deduct listing fee and escrow item, then commit atomically with OperationId receipt.
        var originalSlot = item.ItemSlot;
        if (listingFee > 0 && !player.TryRemoveMoney((int)listingFee))
        {
            this.RemovePendingCreate(pending.OperationId);
            return Fail(player, "notEnoughZen", "You do not have enough Zen for the listing fee.", "Bạn không đủ Zen để trả phí đăng đấu giá.");
        }

        if (!await inventory.RemoveItemAsync(item).ConfigureAwait(false))
        {
            if (listingFee > 0)
            {
                player.TryAddMoney((int)listingFee);
            }

            this.RemovePendingCreate(pending.OperationId);
            return Fail(player, "removeFailed", "Could not remove the item from your bag.", "Không thể lấy vật phẩm khỏi túi đồ.");
        }

        var (saveOutcome, _) = await this.SavePlayerWithReceiptAsync(player, pending.OperationId, "AuctionCreate", pending.AuctionId).ConfigureAwait(false);
        if (saveOutcome == MarketSaveOutcome.DefinitiveFailure)
        {
            await inventory.AddItemAsync(originalSlot, item).ConfigureAwait(false);
            if (listingFee > 0)
            {
                player.TryAddMoney((int)listingFee);
            }

            this.RemovePendingCreate(pending.OperationId);
            return Fail(player, "saveFailed", "Could not save your auction. Item and fee were returned.", "Không thể lưu đấu giá. Vật phẩm và phí đã được hoàn lại.");
        }

        if (saveOutcome == MarketSaveOutcome.Unknown)
        {
            this.MarkAccountUncertain(account.LoginName);
            this.Logger.LogWarning("Uncertain commit while creating auction {AuctionId} ({OpId}) for {Login}; leaving pending create for recovery.", pending.AuctionId, pending.OperationId, account.LoginName);
            return Fail(player, "saveUnknown", "Auction save status is uncertain. Please relog to verify.", "Trạng thái lưu đấu giá chưa xác định. Vui lòng đăng nhập lại để kiểm tra.");
        }

        // STEP 3: Finalize pending create into an active auction (idempotent via OperationId).
        var createdId = pending.AuctionId;
        try
        {
            _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new ItemAuctionState();
                createdId = ApplyCommittedCreate(state, pending, cfg, nowUtc);
                return state;
            });
        }
#pragma warning disable CA1031 // PendingCreate remains durably recorded with its committed OperationId for recovery on next login.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this.Logger.LogWarning(ex, "Auction finalize write failed for {AuctionId} ({OpId}); pending create remains for recovery.", pending.AuctionId, pending.OperationId);
            return Fail(player, "finalizePending", "Auction was saved and will finish activating shortly.", "Phiên đấu giá đã được lưu và sẽ hoàn tất kích hoạt ngay sau đó.");
        }

        player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(originalSlot));
        if (listingFee > 0)
        {
            player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        var okEn = $"Auction {createdId} created.";
        var okVi = $"Đã tạo phiên đấu giá {createdId}.";
        player.ShowMessage(() => player.GetText(okEn, okVi));
        return new ItemAuctionResult { Success = true, AuctionId = createdId, MessageEn = okEn, MessageVi = okVi };
    }

    private async ValueTask<ItemAuctionResult> PlaceBidCoreAsync(Player player, string auctionId, long bidAmount)
    {
        var cfg = this.Configuration;
        if (!cfg.Enabled)
        {
            return Fail(player, "disabled", "Item auctions are disabled.", "Đấu giá vật phẩm đang tắt.");
        }

        if (cfg.IsClosing)
        {
            return Fail(player, "closing", "The auction house is closing; new bids are disabled.", "Nhà đấu giá đang đóng; không thể đặt giá mới.");
        }

        if (player.Account is not { } account || player.SelectedCharacter is not { } character)
        {
            return Fail(player, "invalid", "You cannot place a bid right now.", "Bạn không thể đặt giá lúc này.");
        }

        if (IsPlayerBusy(player))
        {
            return Fail(player, "busy", "Close all windows and finish trading before bidding.", "Hãy đóng mọi cửa sổ và hoàn tất giao dịch trước khi đặt giá.");
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            return Fail(player, "safeZoneOnly", "You must be in a safe zone to place a bid.", "Bạn phải đứng trong khu an toàn để đặt giá.");
        }

        if (bidAmount <= 0)
        {
            return Fail(player, "invalidBid", "Bid amount must be positive.", "Số tiền đặt giá phải lớn hơn 0.");
        }

        var nowUtc = player.GameContext.Clock.UtcNow.ToUniversalTime();
        var currentState = this.StateStore.Read<ItemAuctionState>(cfg.FileName, SectionKey);
        var preview = currentState?.Auctions.FirstOrDefault(a => string.Equals(a.Id, auctionId, StringComparison.Ordinal));
        if (preview is null)
        {
            return Fail(player, "notFound", "Auction not found.", "Không tìm thấy phiên đấu giá.");
        }

        if (preview.Status != ItemAuctionStatus.Active || preview.EndsAtUtc <= nowUtc)
        {
            return Fail(player, "ended", "This auction has already ended.", "Phiên đấu giá này đã kết thúc.");
        }

        if (!IsCurrencyAllowed(player.GameContext, cfg, preview.Currency, out var canonicalCurrency))
        {
            return Fail(player, "currencyDisabled", "This currency is not available for bidding.", "Loại tiền này không khả dụng để đặt giá.");
        }

        if (bidAmount > GetMaxAllowedAmount(player, canonicalCurrency))
        {
            return Fail(player, "amountTooHigh", "Bid amount exceeds supported currency limit.", "Số tiền đặt giá vượt giới hạn hỗ trợ.");
        }

        var pending = new ItemAuctionPendingBid
        {
            OperationId = Guid.CreateVersion7(),
            AuctionId = auctionId,
            BidderLogin = account.LoginName,
            BidderCharacterName = character.Name,
            Currency = canonicalCurrency,
            BidAmount = bidAmount,
            CreatedAtUtc = nowUtc,
        };

        // STEP 1: Record durable pending bid intent BEFORE deducting bidder funds.
        var preReject = string.Empty;
        long? preMinBid = null;
        _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new ItemAuctionState();
            var target = state.Auctions.FirstOrDefault(a => string.Equals(a.Id, auctionId, StringComparison.Ordinal));
            if (this.Configuration.IsClosing)
            {
                preReject = "closing";
                return state;
            }

            if (target is null)
            {
                preReject = "notFound";
                return state;
            }

            if (target.Status != ItemAuctionStatus.Active || target.EndsAtUtc <= nowUtc)
            {
                preReject = "ended";
                return state;
            }

            if (string.Equals(target.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
            {
                preReject = "selfBid";
                return state;
            }

            if (string.Equals(target.HighestBidderLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
            {
                preReject = "alreadyHighest";
                return state;
            }

            preMinBid = cfg.ComputeMinimumNextBid(target.CurrentBid, target.StartingPrice, target.BidCount);
            if (preMinBid is null || bidAmount < preMinBid.Value)
            {
                preReject = "bidTooLow";
                return state;
            }

            state.PendingBids.Add(pending);
            return state;
        });

        if (preReject.Length > 0)
        {
            return preReject switch
            {
                "selfBid" => Fail(player, preReject, "You cannot bid on your own auction.", "Bạn không thể tự đặt giá đấu giá của chính mình."),
                "alreadyHighest" => Fail(player, preReject, "You are already the highest bidder.", "Bạn đang là người đặt giá cao nhất."),
                "bidTooLow" => Fail(player, preReject, $"Minimum next bid is {preMinBid?.ToString(CultureInfo.InvariantCulture) ?? "unavailable"}.", $"Giá đặt tối thiểu tiếp theo là {preMinBid?.ToString(CultureInfo.InvariantCulture) ?? "không khả dụng"}."),
                "ended" => Fail(player, preReject, "This auction has already ended.", "Phiên đấu giá này đã kết thúc."),
                "closing" => Fail(player, preReject, "The auction house is closing; new bids are disabled.", "Nhà đấu giá đang đóng; không thể đặt giá mới."),
                _ => Fail(player, preReject, "Auction not found.", "Không tìm thấy phiên đấu giá."),
            };
        }

        // STEP 2: Deduct funds and commit atomically with OperationId receipt.
        CashShopCoinType coinType = default;
        CashShopCoinGrant? receipt = null;
        var isZen = string.Equals(canonicalCurrency, "Zen", StringComparison.OrdinalIgnoreCase);
        if (isZen)
        {
            if (player.Money < bidAmount || !player.TryRemoveMoney((int)bidAmount))
            {
                this.RemovePendingBid(pending.OperationId);
                return Fail(player, "notEnoughFunds", "You do not have enough Zen for this bid.", "Bạn không đủ Zen để đặt giá này.");
            }
        }
        else if (!TryParseCoinType(canonicalCurrency, out coinType) || !account.TryPay(coinType, (int)bidAmount))
        {
            this.RemovePendingBid(pending.OperationId);
            return Fail(player, "notEnoughFunds", "You do not have enough coins for this bid.", "Bạn không đủ coin để đặt giá này.");
        }
        else
        {
            receipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, (coinType, -(int)bidAmount), CashShopBalanceReason.Escrow, auctionId, nowUtc);
        }

        var (saveOutcome, _) = await this.SavePlayerWithReceiptAsync(player, pending.OperationId, "AuctionBid", auctionId).ConfigureAwait(false);
        if (saveOutcome == MarketSaveOutcome.DefinitiveFailure)
        {
            await this.RefundLocalBidAsync(player, account, isZen, coinType, (int)bidAmount, receipt).ConfigureAwait(false);
            this.RemovePendingBid(pending.OperationId);
            return Fail(player, "saveFailed", "Could not save your bid. Your funds were returned.", "Không thể lưu lượt đặt giá. Tiền đã được hoàn lại.");
        }

        if (saveOutcome == MarketSaveOutcome.Unknown)
        {
            this.MarkAccountUncertain(account.LoginName);
            this.Logger.LogWarning("Uncertain commit while bidding on auction {AuctionId} ({OpId}) for {Login}; leaving pending bid for recovery.", auctionId, pending.OperationId, account.LoginName);
            return Fail(player, "saveUnknown", "Bid save status is uncertain. Please relog to verify.", "Trạng thái lưu đặt giá chưa xác định. Vui lòng đăng nhập lại để kiểm tra.");
        }

        // STEP 3: Finalize pending bid (idempotent via OperationId; auto-queues refund if outbid/ended concurrently).
        var accepted = false;
        try
        {
            _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new ItemAuctionState();
                accepted = ApplyCommittedBid(state, pending, cfg, nowUtc);
                return state;
            });
        }
#pragma warning disable CA1031 // PendingBid remains durably recorded with its committed OperationId for recovery on next login.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this.Logger.LogWarning(ex, "Auction finalize bid write failed for {AuctionId} ({OpId}); pending bid remains for recovery.", auctionId, pending.OperationId);
            return Fail(player, "finalizePending", "Bid was saved and will finish applying shortly.", "Lượt đặt giá đã được lưu và sẽ hoàn tất áp dụng ngay sau đó.");
        }

        if (!accepted)
        {
            return Fail(player, "outbidRefunded", "Auction state changed while saving; a full refund payout was queued.", "Phiên đấu giá đã thay đổi khi lưu; tiền hoàn lại đã được xếp hàng chờ nhận.");
        }

        if (isZen)
        {
            player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        var okEn = $"Bid of {bidAmount} {canonicalCurrency} placed on auction {auctionId}.";
        var okVi = $"Đã đặt giá {bidAmount} {canonicalCurrency} cho phiên đấu giá {auctionId}.";
        player.ShowMessage(() => player.GetText(okEn, okVi));
        return new ItemAuctionResult { Success = true, AuctionId = auctionId, MessageEn = okEn, MessageVi = okVi };
    }

    private async ValueTask<ItemAuctionResult> CancelAuctionCoreAsync(Player player, string auctionId)
    {
        var cfg = this.Configuration;
        if (player.Account is not { } account)
        {
            return Fail(player, "invalid", "You cannot cancel this auction right now.", "Bạn không thể hủy phiên đấu giá lúc này.");
        }

        if (player.SavesDisabled)
        {
            return Fail(player, "savesDisabled", "Saving is disabled; cannot cancel right now.", "Chế độ lưu đang tắt; không thể hủy lúc này.");
        }

        var nowUtc = player.GameContext.Clock.UtcNow.ToUniversalTime();
        var rejectCode = string.Empty;
        _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new ItemAuctionState();
            var target = state.Auctions.FirstOrDefault(a => string.Equals(a.Id, auctionId, StringComparison.Ordinal));
            if (target is null)
            {
                rejectCode = "notFound";
                return state;
            }

            if (!string.Equals(target.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
            {
                rejectCode = "notOwner";
                return state;
            }

            if (target.Status != ItemAuctionStatus.Active)
            {
                rejectCode = "notActive";
                return state;
            }

            if (target.BidCount > 0)
            {
                rejectCode = "hasBids";
                return state;
            }

            target.Status = ItemAuctionStatus.Cancelled;
            target.Version++;
            state.PendingDeliveries.Add(new ItemAuctionPendingDelivery
            {
                OperationId = Guid.CreateVersion7(),
                AuctionId = target.Id,
                RecipientLogin = target.SellerLogin,
                OriginalHolderLogin = target.SellerLogin,
                Reason = "cancelled",
                OriginId = target.OriginId,
                ItemSnapshot = target.ItemSnapshot,
                HeldStorageId = target.HeldStorageId,
                CreatedAtUtc = nowUtc,
            });
            AppendActivity(state, cfg, $"{nowUtc:O} cancel {target.Id} seller={account.LoginName}");
            return state;
        });

        if (rejectCode.Length > 0)
        {
            return rejectCode switch
            {
                "hasBids" => Fail(player, rejectCode, "Cannot cancel an auction that already has bids.", "Không thể hủy phiên đấu giá đã có người đặt giá."),
                "notOwner" => Fail(player, rejectCode, "Only the seller can cancel this auction.", "Chỉ người đăng bán mới có thể hủy phiên đấu giá này."),
                _ => Fail(player, rejectCode, "This auction cannot be cancelled.", "Không thể hủy phiên đấu giá này."),
            };
        }

        var claim = await this.ClaimPendingCoreAsync(player).ConfigureAwait(false);
        return new ItemAuctionResult
        {
            Success = true,
            AuctionId = auctionId,
            ClaimedItems = claim.ClaimedItems,
            MessageEn = $"Auction {auctionId} cancelled.",
            MessageVi = $"Đã hủy phiên đấu giá {auctionId}.",
        };
    }

    private async ValueTask<ItemAuctionResult> ClaimPendingCoreAsync(Player player)
    {
        var result = new ItemAuctionResult { Success = true };
        var cfg = this.Configuration;
        if (player.Account is not { } account || player.Inventory is not { } inventory)
        {
            return result;
        }

        if (player.SavesDisabled)
        {
            return Fail(player, "savesDisabled", "Saving is disabled; cannot claim right now.", "Chế độ lưu đang tắt; không thể nhận vật phẩm/tiền lúc này.");
        }

        var state = this.StateStore.Read<ItemAuctionState>(cfg.FileName, SectionKey);
        if (state is null)
        {
            return result;
        }

        if (state.AccountsWithUncertainCommit.Contains(account.LoginName))
        {
            return Fail(player, "uncertainCommit", "Claims are paused after an uncertain save. Please contact staff or relog.", "Việc nhận vật phẩm/tiền đang tạm dừng do lần lưu trước chưa xác định. Vui lòng liên hệ quản trị viên.");
        }

        var deliveries = state.PendingDeliveries
            .Where(d => string.Equals(d.RecipientLogin, account.LoginName, StringComparison.OrdinalIgnoreCase) && !d.NeedsStaffReview)
            .ToList();

        foreach (var delivery in deliveries)
        {
            var opId = ResolveOperationId(delivery.OperationId, delivery.ReferenceId);
            if (await IsOperationCommittedAsync(player, opId).ConfigureAwait(false))
            {
                this.RemovePendingDelivery(delivery.ReferenceId);
                continue;
            }

            if (delivery.ItemSnapshot is not { } snapshot || snapshot.FindDefinition(player.GameContext) is not { } definition)
            {
                this.FlagDeliveryForReview(delivery.ReferenceId, "missingHeldItem");
                result.ReviewFlagged++;
                this.Logger.LogWarning("Auction delivery {Ref} (auction {AuctionId}) is missing its held item; flagged for staff review.", delivery.ReferenceId, delivery.AuctionId);
                player.ShowMessage(() => player.GetText("An auction item is missing and has been flagged for staff review.", "Một vật phẩm đấu giá bị thiếu và đã được đánh dấu để quản trị viên kiểm tra."));
                continue;
            }

            var itemSerial = delivery.OriginId ?? snapshot.Serial;
            var isBoundToOther = itemSerial is { } s && s != Guid.Empty
                && GiftItemRegistry.Instance.IsBound(s)
                && !string.IsNullOrWhiteSpace(delivery.OriginalHolderLogin)
                && !string.Equals(delivery.OriginalHolderLogin, account.LoginName, StringComparison.OrdinalIgnoreCase);
            if (isBoundToOther)
            {
                this.FlagDeliveryForReview(delivery.ReferenceId, "boundToOtherAccount");
                result.ReviewFlagged++;
                this.Logger.LogWarning("Auction delivery {Ref} (auction {AuctionId}) is bound to another account; held for staff review.", delivery.ReferenceId, delivery.AuctionId);
                player.ShowMessage(() => player.GetText("This auction item is bound to another account and is held for staff review.", "Vật phẩm đấu giá này gắn với tài khoản khác và đang chờ quản trị viên kiểm tra."));
                continue;
            }

            var newItem = player.PersistenceContext.CreateNew<Item>();
            snapshot.Restore(newItem, definition, player.PersistenceContext);
            if (inventory.CheckInvSpace(newItem) is not { } freeSlot || !await inventory.AddItemAsync(freeSlot, newItem).ConfigureAwait(false))
            {
                await player.PersistenceContext.DeleteAsync(newItem).ConfigureAwait(false);
                player.ShowMessage(() => player.GetText("Make space in your bag to claim your auction item. It will stay saved.", "Hãy chừa chỗ trống trong túi đồ để nhận vật phẩm đấu giá. Vật phẩm vẫn được giữ an toàn."));
                continue;
            }

            var (outcome, alreadyCommitted) = await this.SavePlayerWithReceiptAsync(player, opId, "AuctionDelivery", delivery.AuctionId).ConfigureAwait(false);
            if (outcome == MarketSaveOutcome.DefinitiveFailure || alreadyCommitted)
            {
                _ = await inventory.RemoveItemAsync(newItem).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(newItem).ConfigureAwait(false);
                if (alreadyCommitted)
                {
                    this.RemovePendingDelivery(delivery.ReferenceId);
                }

                continue;
            }

            if (outcome == MarketSaveOutcome.Unknown)
            {
                this.MarkAccountUncertain(account.LoginName);
                this.Logger.LogWarning("Uncertain commit claiming auction delivery {Ref} ({OpId}) for {Login}; halting further claims.", delivery.ReferenceId, opId, account.LoginName);
                result.Success = false;
                result.Error = "saveUnknown";
                player.ShowMessage(() => player.GetText("Claim save status is uncertain. Further claims are paused.", "Trạng thái lưu nhận vật phẩm chưa xác định. Các lượt nhận tiếp theo đã tạm dừng."));
                return result;
            }

            this.RemovePendingDelivery(delivery.ReferenceId);
            result.ClaimedItems++;
            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(newItem));

            if (delivery.HeldStorageId is { } heldStorageId && this.HeldStorageCleaner is { } cleaner)
            {
                try
                {
                    cleaner(heldStorageId);
                }
#pragma warning disable CA1031 // Post-commit held storage cleanup failure must never undo a committed claim.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    this.Logger.LogWarning(ex, "Could not clean up empty held storage {StorageId} after committed auction claim {Ref}.", heldStorageId, delivery.ReferenceId);
                }
            }
        }

        var payouts = state.PendingPayouts
            .Where(p => string.Equals(p.RecipientLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var payout in payouts)
        {
            if (payout.Amount <= 0)
            {
                continue;
            }

            var opId = ResolveOperationId(payout.OperationId, payout.ReferenceId);
            if (await IsOperationCommittedAsync(player, opId).ConfigureAwait(false))
            {
                this.RemovePendingPayout(payout.ReferenceId);
                continue;
            }

            var isZen = string.Equals(payout.Currency, "Zen", StringComparison.OrdinalIgnoreCase);
            CashShopCoinType coinType = default;
            CashShopCoinGrant? receipt = null;
            if (isZen)
            {
                var maxZen = GetMaximumMoney(player);
                if (payout.Amount > int.MaxValue || (long)player.Money + payout.Amount > maxZen || !player.TryAddMoney((int)payout.Amount))
                {
                    player.ShowMessage(() => player.GetText("Your Zen bag is full; your auction payout stays saved.", "Túi Zen đã đầy; tiền đấu giá vẫn được giữ an toàn."));
                    continue;
                }
            }
            else if (!TryParseCoinType(payout.Currency, out coinType)
                || payout.Amount > int.MaxValue
                || (long)account.GetCoins(coinType) + payout.Amount > int.MaxValue
                || !account.TryChangeCoins(coinType, (int)payout.Amount, out _))
            {
                this.Logger.LogWarning("Could not deliver auction coin payout {Ref} ({Currency} {Amount}) for {Login}; keeping pending.", payout.ReferenceId, payout.Currency, payout.Amount, account.LoginName);
                player.ShowMessage(() => player.GetText(CoinPayoutFailedMessageEn, CoinPayoutFailedMessageVi));
                continue;
            }
            else
            {
                receipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, (coinType, (int)payout.Amount), CashShopBalanceReason.Escrow, payout.AuctionId, player.GameContext.Clock.UtcNow);
            }

            var (outcome, alreadyCommitted) = await this.SavePlayerWithReceiptAsync(player, opId, "AuctionPayout", payout.AuctionId).ConfigureAwait(false);
            if (outcome == MarketSaveOutcome.DefinitiveFailure || alreadyCommitted)
            {
                if (isZen)
                {
                    player.TryRemoveMoney((int)payout.Amount);
                }
                else
                {
                    await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
                    _ = account.TryChangeCoins(coinType, -(int)payout.Amount, out _);
                    if (!alreadyCommitted)
                    {
                        player.ShowMessage(() => player.GetText(CoinPayoutFailedMessageEn, CoinPayoutFailedMessageVi));
                    }
                }

                if (alreadyCommitted)
                {
                    this.RemovePendingPayout(payout.ReferenceId);
                }

                continue;
            }

            if (outcome == MarketSaveOutcome.Unknown)
            {
                this.MarkAccountUncertain(account.LoginName);
                this.Logger.LogWarning("Uncertain commit claiming auction payout {Ref} ({OpId}) for {Login}; halting further claims.", payout.ReferenceId, opId, account.LoginName);
                result.Success = false;
                result.Error = "saveUnknown";
                player.ShowMessage(() => player.GetText("Payout save status is uncertain. Further claims are paused.", "Trạng thái lưu nhận tiền chưa xác định. Các lượt nhận tiếp theo đã tạm dừng."));
                return result;
            }

            this.RemovePendingPayout(payout.ReferenceId);

            if (isZen)
            {
                result.ClaimedZen += payout.Amount;
                player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
            }
            else
            {
                result.ClaimedCoins[coinType] = result.ClaimedCoins.GetValueOrDefault(coinType) + payout.Amount;
            }
        }

        return result;
    }

    private async ValueTask RefundLocalBidAsync(Player player, Account account, bool isZen, CashShopCoinType coinType, int amount, CashShopCoinGrant? receipt)
    {
        if (isZen)
        {
            player.TryAddMoney(amount);
        }
        else
        {
            await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
            _ = account.TryChangeCoins(coinType, amount, out _);
        }
    }

    private void RemovePendingCreate(Guid operationId)
    {
        _ = this.StateStore.Update<ItemAuctionState>(this.Configuration.FileName, SectionKey, existing =>
        {
            var next = existing ?? new ItemAuctionState();
            next.PendingCreates.RemoveAll(c => c.OperationId == operationId);
            return next;
        });
    }

    private void RemovePendingBid(Guid operationId)
    {
        _ = this.StateStore.Update<ItemAuctionState>(this.Configuration.FileName, SectionKey, existing =>
        {
            var next = existing ?? new ItemAuctionState();
            next.PendingBids.RemoveAll(b => b.OperationId == operationId);
            return next;
        });
    }

    private void RemovePendingDelivery(string referenceId)
    {
        _ = this.StateStore.Update<ItemAuctionState>(this.Configuration.FileName, SectionKey, existing =>
        {
            var next = existing ?? new ItemAuctionState();
            next.PendingDeliveries.RemoveAll(d => string.Equals(d.ReferenceId, referenceId, StringComparison.Ordinal));
            return next;
        });
    }

    private void RemovePendingPayout(string referenceId)
    {
        _ = this.StateStore.Update<ItemAuctionState>(this.Configuration.FileName, SectionKey, existing =>
        {
            var next = existing ?? new ItemAuctionState();
            next.PendingPayouts.RemoveAll(p => string.Equals(p.ReferenceId, referenceId, StringComparison.Ordinal));
            return next;
        });
    }

    private void FlagDeliveryForReview(string referenceId, string reason)
    {
        _ = this.StateStore.Update<ItemAuctionState>(this.Configuration.FileName, SectionKey, existing =>
        {
            var state = existing ?? new ItemAuctionState();
            if (state.PendingDeliveries.FirstOrDefault(d => string.Equals(d.ReferenceId, referenceId, StringComparison.Ordinal)) is { } match)
            {
                match.NeedsStaffReview = true;
                match.ReviewReason = reason;
            }

            return state;
        });
    }

    private void MarkAccountUncertain(string loginName)
    {
        try
        {
            _ = this.StateStore.Update<ItemAuctionState>(this.Configuration.FileName, SectionKey, existing =>
            {
                var state = existing ?? new ItemAuctionState();
                state.AccountsWithUncertainCommit.Add(loginName);
                return state;
            });
        }
#pragma warning disable CA1031 // Best-effort durable halt flag; do not mask the uncertain save outcome.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this.Logger.LogWarning(ex, "Could not persist uncertain-commit flag for auction account {Login}.", loginName);
        }
    }

    private async ValueTask<(MarketSaveOutcome Outcome, bool AlreadyCommitted)> SavePlayerWithReceiptAsync(Player player, Guid operationId, string kind, string detail)
    {
        if (player.SavesDisabled)
        {
            return (MarketSaveOutcome.DefinitiveFailure, false);
        }

        if (this.SavePlayerWithOutcome is { } hook)
        {
            try
            {
                return (await hook(player, operationId.ToString("N")).ConfigureAwait(false), false);
            }
#pragma warning disable CA1031 // Unknown exception from persistence hook must halt blindly reverting local state.
            catch (Exception)
#pragma warning restore CA1031
            {
                return (MarketSaveOutcome.Unknown, false);
            }
        }

        if (player.Account is { } account && account.GetAccountId() is var accountId && accountId != Guid.Empty)
        {
            try
            {
                var request = new AssetOperationRequest
                {
                    OperationId = operationId,
                    AccountId = accountId,
                    Kind = kind,
                    PayloadHash = operationId.ToString("N"),
                    Source = SeasonRegistry.ToFeatureSeasonKey(player.GameContext.Realm),
                    Detail = detail,
                };
                if (SharedAccountStore.Current is ICoordinatedSharedCoinStore coordinatedStore)
                {
                    var coordinated = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(coordinatedStore, player, request.Source, request).ConfigureAwait(false);
                    return coordinated.Outcome switch
                    {
                        SharedCoinCommitOutcome.Committed => (MarketSaveOutcome.Saved, false),
                        SharedCoinCommitOutcome.AlreadyCommitted => (MarketSaveOutcome.Saved, true),
                        SharedCoinCommitOutcome.NoCoinChange => (coordinated.IsSaved ? MarketSaveOutcome.Saved : MarketSaveOutcome.DefinitiveFailure, false),
                        SharedCoinCommitOutcome.Indeterminate => (MarketSaveOutcome.Unknown, false),
                        _ => (MarketSaveOutcome.DefinitiveFailure, false),
                    };
                }

                var status = await player.PersistenceContext.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
                return status switch
                {
                    AssetCommitStatus.Committed => (MarketSaveOutcome.Saved, false),
                    AssetCommitStatus.AlreadyCommitted => (MarketSaveOutcome.Saved, true),
                    _ => (MarketSaveOutcome.DefinitiveFailure, false),
                };
            }
            catch (PersistenceConflictException)
            {
                return (MarketSaveOutcome.DefinitiveFailure, false);
            }
#pragma warning disable CA1031 // Unknown exception must halt blindly reverting local state.
            catch (Exception)
#pragma warning restore CA1031
            {
                return (player.PersistenceContext.LastSaveFailedBeforeCommit ? MarketSaveOutcome.DefinitiveFailure : MarketSaveOutcome.Unknown, false);
            }
        }

        try
        {
            var saved = await player.SaveProgressAsync().ConfigureAwait(false);
            if (saved)
            {
                return (MarketSaveOutcome.Saved, false);
            }

            return (player.PersistenceContext.HasIndeterminateCoinCommit ? MarketSaveOutcome.Unknown : MarketSaveOutcome.DefinitiveFailure, false);
        }
#pragma warning disable CA1031 // Indeterminate save exception must halt blindly reverting local state.
        catch (Exception)
#pragma warning restore CA1031
        {
            return (MarketSaveOutcome.Unknown, false);
        }
    }
}
