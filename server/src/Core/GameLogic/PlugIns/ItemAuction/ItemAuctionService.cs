// <copyright file="ItemAuctionService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views.Inventory;
using Microsoft.Extensions.Logging;

/// <summary>
/// Player-to-player Item Auction service with atomic escrow holding, outbid refunds, anti-snipe extensions,
/// periodic 15-second settlement, login auto-claim, and safe recovery on uncertain commits.
/// </summary>
public sealed class ItemAuctionService
{
    /// <summary>Section key inside <see cref="IHnmoStateStore"/>.</summary>
    public const string SectionKey = "itemAuction";

    /// <summary>Fallback maximum inventory Zen when <see cref="Player.MaximumMoney"/> is unavailable.</summary>
    public const int FallbackMaximumMoney = 2_000_000_000;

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

    /// <summary>Gets or sets an optional outcome-aware save hook used to persist player state deterministically.</summary>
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

    /// <summary>Delivers pending auction items and payouts on player login when a service is bound.</summary>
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

    /// <summary>Returns public auction listings, masking seller identity when <see cref="ItemAuctionConfiguration.ShowSellerName"/> is <c>false</c>.</summary>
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
                SellerLogin = cfg.ShowSellerName ? a.SellerLogin : string.Empty,
                SellerCharacterName = cfg.ShowSellerName ? a.SellerCharacterName : string.Empty,
                Group = a.Group,
                Number = a.Number,
                Level = a.Level,
                OriginId = a.OriginId,
                ItemSnapshot = a.ItemSnapshot,
                Currency = a.Currency,
                StartingPrice = a.StartingPrice,
                CurrentBid = a.CurrentBid,
                HighestBidderLogin = a.HighestBidderLogin,
                HighestBidderCharacterName = a.HighestBidderCharacterName,
                BidCount = a.BidCount,
                CreatedAtUtc = a.CreatedAtUtc,
                EndsAtUtc = a.EndsAtUtc,
                Status = a.Status,
                Version = a.Version,
            })
            .ToList();
    }

    /// <summary>Creates an auction by escrowing the item from <paramref name="slot"/> and charging the flat Zen listing fee atomically.</summary>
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

    /// <summary>Places a bid on an active auction, deducting funds atomically and queuing a full refund for any outbid bidder.</summary>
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

    /// <summary>Settles ended auctions and claims all deliverable items and payouts for <paramref name="player"/>.</summary>
    /// <param name="player">The claiming player.</param>
    /// <returns>The claim summary.</returns>
    public async ValueTask<ItemAuctionResult> ClaimPendingAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        _ = this.SettleEndedAuctions(player.GameContext.Clock.UtcNow, player.Logger);
        return await player.RunPersistenceExclusiveAsync(() => this.ClaimPendingCoreAsync(player)).ConfigureAwait(false);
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

        var originId = item.EnsureSerial();
        var currentState = this.StateStore.Read<ItemAuctionState>(cfg.FileName, SectionKey);
        if (currentState is not null)
        {
            if (currentState.Auctions.Count(a => a.Status == ItemAuctionStatus.Active && string.Equals(a.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase)) >= Math.Clamp(cfg.MaxActiveAuctionsPerAccount, 1, 50))
            {
                return Fail(player, "limitReached", "You have reached your active auction limit.", "Bạn đã đạt giới hạn số phiên đấu giá đang hoạt động.");
            }

            if (currentState.Auctions.Any(a => a.Status == ItemAuctionStatus.Active && a.OriginId == originId))
            {
                return Fail(player, "duplicateItem", "This item is already listed in an active auction.", "Vật phẩm này đang nằm trong một phiên đấu giá khác.");
            }
        }

        var listingFee = Math.Clamp(cfg.ListingZenFee, 0L, 100_000_000L);
        if (listingFee > 0 && (player.Money < listingFee || !player.TryRemoveMoney((int)listingFee)))
        {
            return Fail(player, "notEnoughZen", "You do not have enough Zen for the listing fee.", "Bạn không đủ Zen để trả phí đăng đấu giá.");
        }

        var snapshot = MarketItemSnapshot.Capture(item);
        var originalSlot = item.ItemSlot;
        if (!await inventory.RemoveItemAsync(item).ConfigureAwait(false))
        {
            if (listingFee > 0)
            {
                player.TryAddMoney((int)listingFee);
            }

            return Fail(player, "removeFailed", "Could not remove the item from your bag.", "Không thể lấy vật phẩm khỏi túi đồ.");
        }

        var opRef = Guid.NewGuid().ToString("N");
        var saveOutcome = await this.SavePlayerOutcomeAsync(player, opRef).ConfigureAwait(false);
        if (saveOutcome == MarketSaveOutcome.DefinitiveFailure)
        {
            await inventory.AddItemAsync(originalSlot, item).ConfigureAwait(false);
            if (listingFee > 0)
            {
                player.TryAddMoney((int)listingFee);
            }

            return Fail(player, "saveFailed", "Could not save your auction. Item and fee were returned.", "Không thể lưu đấu giá. Vật phẩm và phí đã được hoàn lại.");
        }

        if (saveOutcome == MarketSaveOutcome.Unknown)
        {
            this.MarkAccountUncertain(account.LoginName);
            this.Logger.LogWarning("Uncertain commit while creating auction {OpRef} for {Login}; not reverting local state.", opRef, account.LoginName);
            return Fail(player, "saveUnknown", "Auction save status is uncertain. Please relog to verify.", "Trạng thái lưu đấu giá chưa xác định. Vui lòng đăng nhập lại để kiểm tra.");
        }

        var nowUtc = player.GameContext.Clock.UtcNow.ToUniversalTime();
        var endsAtUtc = nowUtc.AddHours(cfg.ClampDurationHours(durationHours));
        var createdId = string.Empty;
        var rejectCode = string.Empty;
        try
        {
            _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new ItemAuctionState();
                if (this.Configuration.IsClosing)
                {
                    rejectCode = "closing";
                    return state;
                }

                if (state.Auctions.Count(a => a.Status == ItemAuctionStatus.Active && string.Equals(a.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase)) >= Math.Clamp(cfg.MaxActiveAuctionsPerAccount, 1, 50))
                {
                    rejectCode = "limitReached";
                    return state;
                }

                if (state.Auctions.Any(a => a.Status == ItemAuctionStatus.Active && a.OriginId == originId))
                {
                    rejectCode = "duplicateItem";
                    return state;
                }

                var record = new ItemAuctionRecord
                {
                    SellerLogin = account.LoginName,
                    SellerCharacterName = character.Name,
                    Group = def.Group,
                    Number = def.Number,
                    Level = item.Level,
                    OriginId = originId,
                    ItemSnapshot = snapshot,
                    Currency = canonicalCurrency,
                    StartingPrice = startingPrice,
                    CurrentBid = 0,
                    BidCount = 0,
                    CreatedAtUtc = nowUtc,
                    EndsAtUtc = endsAtUtc,
                    Status = ItemAuctionStatus.Active,
                    Version = 1,
                };
                createdId = record.Id;
                state.Auctions.Add(record);
                state.AppliedOperationRefs.Add(opRef);
                AppendActivity(state, cfg, $"{nowUtc:O} create {record.Id} seller={account.LoginName} item={def.Group}:{def.Number}+{item.Level} start={startingPrice} {canonicalCurrency}");
                return state;
            });
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Auction store write failed for {OpRef}; restoring item and fee.", opRef);
            rejectCode = "storeFailed";
        }

        if (rejectCode.Length > 0)
        {
            await inventory.AddItemAsync(originalSlot, item).ConfigureAwait(false);
            if (listingFee > 0)
            {
                player.TryAddMoney((int)listingFee);
            }

            _ = await this.SavePlayerOutcomeAsync(player, $"{opRef}:rollback").ConfigureAwait(false);
            return Fail(player, rejectCode, "Could not create the auction. Item and fee were returned.", "Không thể tạo đấu giá. Vật phẩm và phí đã được hoàn lại.");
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

        if (string.Equals(preview.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            return Fail(player, "selfBid", "You cannot bid on your own auction.", "Bạn không thể tự đặt giá đấu giá của chính mình.");
        }

        if (string.Equals(preview.HighestBidderLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            return Fail(player, "alreadyHighest", "You are already the highest bidder.", "Bạn đang là người đặt giá cao nhất.");
        }

        var minBid = cfg.ComputeMinimumNextBid(preview.CurrentBid, preview.StartingPrice, preview.BidCount);
        if (minBid is null || bidAmount < minBid.Value)
        {
            return Fail(player, "bidTooLow", $"Minimum next bid is {minBid?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unavailable"}.", $"Giá đặt tối thiểu tiếp theo là {minBid?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "không khả dụng"}.");
        }

        if (bidAmount > int.MaxValue)
        {
            return Fail(player, "amountTooHigh", "Bid amount exceeds supported currency limit.", "Số tiền đặt giá vượt giới hạn hỗ trợ.");
        }

        CashShopCoinType coinType = default;
        CashShopCoinGrant? receipt = null;
        var isZen = string.Equals(canonicalCurrency, "Zen", StringComparison.OrdinalIgnoreCase);
        if (isZen)
        {
            if (player.Money < bidAmount || !player.TryRemoveMoney((int)bidAmount))
            {
                return Fail(player, "notEnoughFunds", "You do not have enough Zen for this bid.", "Bạn không đủ Zen để đặt giá này.");
            }
        }
        else if (!TryParseCoinType(canonicalCurrency, out coinType) || !account.TryPay(coinType, (int)bidAmount))
        {
            return Fail(player, "notEnoughFunds", "You do not have enough coins for this bid.", "Bạn không đủ coin để đặt giá này.");
        }
        else
        {
            receipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, (coinType, -(int)bidAmount), CashShopBalanceReason.Escrow, auctionId, nowUtc);
        }

        var opRef = Guid.NewGuid().ToString("N");
        var saveOutcome = await this.SavePlayerOutcomeAsync(player, opRef).ConfigureAwait(false);
        if (saveOutcome == MarketSaveOutcome.DefinitiveFailure)
        {
            await this.RefundLocalBidAsync(player, account, isZen, coinType, (int)bidAmount, receipt).ConfigureAwait(false);
            return Fail(player, "saveFailed", "Could not save your bid. Your funds were returned.", "Không thể lưu lượt đặt giá. Tiền đã được hoàn lại.");
        }

        if (saveOutcome == MarketSaveOutcome.Unknown)
        {
            this.MarkAccountUncertain(account.LoginName);
            this.Logger.LogWarning("Uncertain commit while bidding on auction {AuctionId} ({OpRef}) for {Login}; not reverting local state.", auctionId, opRef, account.LoginName);
            return Fail(player, "saveUnknown", "Bid save status is uncertain. Please relog to verify.", "Trạng thái lưu đặt giá chưa xác định. Vui lòng đăng nhập lại để kiểm tra.");
        }

        var rejectCode = string.Empty;
        try
        {
            _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new ItemAuctionState();
                var target = state.Auctions.FirstOrDefault(a => string.Equals(a.Id, auctionId, StringComparison.Ordinal));
                if (this.Configuration.IsClosing)
                {
                    rejectCode = "closing";
                    return state;
                }

                if (target is null)
                {
                    rejectCode = "notFound";
                    return state;
                }

                if (target.Status != ItemAuctionStatus.Active || target.EndsAtUtc <= nowUtc)
                {
                    rejectCode = "ended";
                    return state;
                }

                if (string.Equals(target.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
                {
                    rejectCode = "selfBid";
                    return state;
                }

                if (string.Equals(target.HighestBidderLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
                {
                    rejectCode = "alreadyHighest";
                    return state;
                }

                var required = cfg.ComputeMinimumNextBid(target.CurrentBid, target.StartingPrice, target.BidCount);
                if (required is null || bidAmount < required.Value)
                {
                    rejectCode = "bidTooLow";
                    return state;
                }

                if (target.BidCount > 0 && target.CurrentBid > 0 && !string.IsNullOrWhiteSpace(target.HighestBidderLogin))
                {
                    state.PendingPayouts.Add(new ItemAuctionPendingPayout
                    {
                        AuctionId = target.Id,
                        RecipientLogin = target.HighestBidderLogin,
                        Currency = target.Currency,
                        Amount = target.CurrentBid,
                        Reason = "outbidRefund",
                        CreatedAtUtc = nowUtc,
                    });
                }

                target.CurrentBid = bidAmount;
                target.HighestBidderLogin = account.LoginName;
                target.HighestBidderCharacterName = character.Name;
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

                state.AppliedOperationRefs.Add(opRef);
                AppendActivity(state, cfg, $"{nowUtc:O} bid {target.Id} bidder={account.LoginName} amount={bidAmount} {target.Currency}");
                return state;
            });
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Auction store bid write failed for {AuctionId}; restoring funds.", auctionId);
            rejectCode = "storeFailed";
        }

        if (rejectCode.Length > 0)
        {
            await this.RefundLocalBidAsync(player, account, isZen, coinType, (int)bidAmount, receipt).ConfigureAwait(false);
            _ = await this.SavePlayerOutcomeAsync(player, $"{opRef}:rollback").ConfigureAwait(false);
            return Fail(player, rejectCode, "Bid could not be accepted. Your funds were returned.", "Không thể chấp nhận lượt đặt giá. Tiền đã được hoàn lại.");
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

            var outcome = await this.SavePlayerOutcomeAsync(player, delivery.ReferenceId).ConfigureAwait(false);
            if (outcome == MarketSaveOutcome.DefinitiveFailure)
            {
                _ = await inventory.RemoveItemAsync(newItem).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(newItem).ConfigureAwait(false);
                continue;
            }

            if (outcome == MarketSaveOutcome.Unknown)
            {
                this.MarkAccountUncertain(account.LoginName);
                this.Logger.LogWarning("Uncertain commit claiming auction delivery {Ref} for {Login}; halting further claims.", delivery.ReferenceId, account.LoginName);
                result.Success = false;
                result.Error = "saveUnknown";
                player.ShowMessage(() => player.GetText("Claim save status is uncertain. Further claims are paused.", "Trạng thái lưu nhận vật phẩm chưa xác định. Các lượt nhận tiếp theo đã tạm dừng."));
                return result;
            }

            _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
            {
                var next = existing ?? new ItemAuctionState();
                next.PendingDeliveries.RemoveAll(d => string.Equals(d.ReferenceId, delivery.ReferenceId, StringComparison.Ordinal));
                return next;
            });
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
                continue;
            }
            else
            {
                receipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, (coinType, (int)payout.Amount), CashShopBalanceReason.Escrow, payout.AuctionId, player.GameContext.Clock.UtcNow);
            }

            var outcome = await this.SavePlayerOutcomeAsync(player, payout.ReferenceId).ConfigureAwait(false);
            if (outcome == MarketSaveOutcome.DefinitiveFailure)
            {
                if (isZen)
                {
                    player.TryRemoveMoney((int)payout.Amount);
                }
                else
                {
                    await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
                    _ = account.TryChangeCoins(coinType, -(int)payout.Amount, out _);
                }

                continue;
            }

            if (outcome == MarketSaveOutcome.Unknown)
            {
                this.MarkAccountUncertain(account.LoginName);
                this.Logger.LogWarning("Uncertain commit claiming auction payout {Ref} for {Login}; halting further claims.", payout.ReferenceId, account.LoginName);
                result.Success = false;
                result.Error = "saveUnknown";
                player.ShowMessage(() => player.GetText("Payout save status is uncertain. Further claims are paused.", "Trạng thái lưu nhận tiền chưa xác định. Các lượt nhận tiếp theo đã tạm dừng."));
                return result;
            }

            _ = this.StateStore.Update<ItemAuctionState>(cfg.FileName, SectionKey, existing =>
            {
                var next = existing ?? new ItemAuctionState();
                next.PendingPayouts.RemoveAll(p => string.Equals(p.ReferenceId, payout.ReferenceId, StringComparison.Ordinal));
                return next;
            });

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

    private async ValueTask<MarketSaveOutcome> SavePlayerOutcomeAsync(Player player, string referenceId)
    {
        if (player.SavesDisabled)
        {
            return MarketSaveOutcome.DefinitiveFailure;
        }

        if (this.SavePlayerWithOutcome is { } hook)
        {
            try
            {
                return await hook(player, referenceId).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Unknown exception from persistence hook must halt blindly reverting local state.
            catch (Exception)
#pragma warning restore CA1031
            {
                return MarketSaveOutcome.Unknown;
            }
        }

        try
        {
            var saved = await player.SaveProgressAsync().ConfigureAwait(false);
            if (saved)
            {
                return MarketSaveOutcome.Saved;
            }

            return player.PersistenceContext.HasIndeterminateCoinCommit
                ? MarketSaveOutcome.Unknown
                : MarketSaveOutcome.DefinitiveFailure;
        }
#pragma warning disable CA1031 // Indeterminate save exception must halt blindly reverting local state.
        catch (Exception)
#pragma warning restore CA1031
        {
            return MarketSaveOutcome.Unknown;
        }
    }
}
