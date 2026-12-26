// <copyright file="ItemAuctionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Server-side Item Auction plug-in: lists escrowed items for timed bidding, extends last-minute bids,
/// settles due auctions, delivers won/cancelled/expired items (falling back to Gremory Case when the bag is full),
/// and pays out Zen/coins safely.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemAuctionPlugIn_Name), Description = nameof(PlugInResources.ItemAuctionPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B9E3A640-9C2F-4F4A-9B3C-8D2A7D1E4F10")]
public sealed class ItemAuctionPlugIn :
    IFeaturePlugIn,
    IPeriodicTaskPlugIn,
    IPlayerStateChangedPlugIn,
    ISupportCustomConfiguration<AuctionConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    private readonly InMemoryAuctionStore _fallbackStore = new();
    private DateTime _lastSettleUtc = DateTime.MinValue;
    private int _settling;

    /// <inheritdoc />
    public AuctionConfiguration? Configuration { get; set; }

    /// <summary>
    /// Gets a value indicating whether this host may not use auctions any more. Auctions have no entry in the signed feature
    /// list, so the rules for this host are asked directly.
    /// </summary>
    public static bool IsClosing => !HostFeatureSource.IsAllowed(HostFeatureKeys.ItemAuction);

    /// <summary>Gets or sets an optional store override for unit tests.</summary>
    internal IAuctionStore? StoreOverride { get; set; }

    /// <summary>Gets or sets an optional commit override for unit tests (simulates failed or lost commits).</summary>
    internal Func<Player, AssetOperationRequest, ValueTask<AssetCommitStatus?>>? CommitForTests { get; set; }

    /// <summary>Gets or sets a time provider override for unit tests.</summary>
    internal TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Gets the active <see cref="IAuctionStore"/> (configured PostgreSQL store or fallback in-memory store).</summary>
    /// <returns>The store.</returns>
    public IAuctionStore GetStore()
    {
        if (this.StoreOverride is { } storeOverride)
        {
            return storeOverride;
        }

        if (AuctionStoreRegistry.Current is { } registered)
        {
            return registered;
        }

        return this._fallbackStore;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new AuctionConfiguration();

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var utcNow = this.TimeProvider.GetUtcNow().UtcDateTime;
        if (utcNow - this._lastSettleUtc < TimeSpan.FromSeconds(15))
        {
            return;
        }

        if (Interlocked.Exchange(ref this._settling, 1) == 1)
        {
            return;
        }

        try
        {
            this._lastSettleUtc = utcNow;
            var cfg = this.Configuration ?? new AuctionConfiguration();
            await this.GetStore().SettleDueAuctionsAsync(utcNow, cfg.FeePercent).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            gameContext.LoggerFactory.CreateLogger<ItemAuctionPlugIn>().LogWarning(ex, "ItemAuction: periodic settle tick failed.");
        }
        finally
        {
            Interlocked.Exchange(ref this._settling, 0);
        }
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.EnteredWorld && player.SelectedCharacter is not null)
        {
            await this.ClaimAsync(player, notifyIfEmpty: false).ConfigureAwait(false);
        }
    }

    /// <summary>Creates a new auction from an item in <paramref name="player"/>'s bag.</summary>
    /// <param name="player">The seller.</param>
    /// <param name="slot">Inventory bag slot.</param>
    /// <param name="currency">Auction currency.</param>
    /// <param name="startPrice">Starting bid price.</param>
    /// <param name="durationHours">Duration in hours (0 uses default).</param>
    /// <returns>True if created.</returns>
    public async ValueTask<bool> CreateAuctionAsync(Player player, byte slot, AuctionCurrency currency, int startPrice, int durationHours = 0)
    {
        if (await RefuseWhileClosingAsync(player).ConfigureAwait(false))
        {
            return false;
        }

        if (!MarketPlugIn.IsReadyForAccountFeatureAction(player, requireAlive: true))
        {
            await NotifyPlayerAsync(player, "Close open windows and stand alive in the world before starting an auction.", "Hãy đóng cửa sổ đang mở và đứng an toàn trước khi mở đấu giá.").ConfigureAwait(false);
            return false;
        }

        var cfg = this.Configuration ?? new AuctionConfiguration();
        if (!await this.EnsureSafeZoneAsync(player, cfg).ConfigureAwait(false))
        {
            return false;
        }

        if (!cfg.IsCurrencyAllowed((MarketCurrency)currency))
        {
            await NotifyPlayerAsync(player, "That currency is disabled for auctions.", "Loại tiền tệ này hiện bị tắt cho đấu giá.").ConfigureAwait(false);
            return false;
        }

        if (currency != AuctionCurrency.Zen && !IsCashShopCurrencyAllowed(player))
        {
            await NotifyPlayerAsync(player, "Only Zen auctions are allowed on this realm.", "Kênh chơi này chỉ cho phép đấu giá bằng Zen.").ConfigureAwait(false);
            return false;
        }

        if (startPrice <= 0)
        {
            await NotifyPlayerAsync(player, "Starting price must be greater than 0.", "Giá khởi điểm phải lớn hơn 0.").ConfigureAwait(false);
            return false;
        }

        var hours = durationHours <= 0 ? cfg.DefaultDurationHours : durationHours;
        if (hours < cfg.MinDurationHours || hours > cfg.MaxDurationHours)
        {
            await NotifyPlayerAsync(
                player,
                $"Duration must be between {cfg.MinDurationHours} and {cfg.MaxDurationHours} hours.",
                $"Thời gian đấu giá phải từ {cfg.MinDurationHours} đến {cfg.MaxDurationHours} giờ.").ConfigureAwait(false);
            return false;
        }

        if (player.Account is not { LoginName: { Length: > 0 } login } account || player.SelectedCharacter is not { Name: { Length: > 0 } charName })
        {
            return false;
        }

        var item = player.Inventory?.GetItem(slot);
        if (item?.Definition is null || slot < InventoryConstants.EquippableSlotsCount || slot >= InventoryConstants.FirstStoreItemSlotIndex)
        {
            await NotifyPlayerAsync(player, "Pick an item inside your bag (not equipped).", "Hãy chọn vật phẩm trong túi đồ.").ConfigureAwait(false);
            return false;
        }

        if (cfg.IsItemBanned(item.Definition.Group, item.Definition.Number) || IsQuestOrBoundDefinition(item.Definition))
        {
            await NotifyPlayerAsync(player, "This item cannot be auctioned.", "Vật phẩm này không thể đưa lên đấu giá.").ConfigureAwait(false);
            return false;
        }

        if (GiftItemRegistry.IsBound(item.Serial))
        {
            await NotifyPlayerAsync(player, "Bound gift items cannot be auctioned.", "Vật phẩm quà tặng đã khóa không thể đấu giá.").ConfigureAwait(false);
            return false;
        }

        if (AccountSafetyPlugIn.Get(player.GameContext) is { } safety && await safety.RefuseLockedItemAsync(player, item).ConfigureAwait(false))
        {
            return false;
        }

        if (await EscrowContractsPlugIn.RefuseCooldownItemAsync(player, item).ConfigureAwait(false))
        {
            return false;
        }

        var fee = Math.Max(0, cfg.ListingZenFee);
        if (fee > 0 && player.Money < fee)
        {
            await NotifyPlayerAsync(player, $"Need {fee:N0} Zen listing fee.", $"Cần {fee:N0} Zen phí mở đấu giá.").ConfigureAwait(false);
            return false;
        }

        var store = this.GetStore();
        var serial = item.EnsureSerial();
        if (await store.HasActiveAuctionWithSerialAsync(serial).ConfigureAwait(false))
        {
            await NotifyPlayerAsync(player, "This item is already in an active auction.", "Vật phẩm này đang nằm trong một phiên đấu giá khác.").ConfigureAwait(false);
            return false;
        }

        var dto = ToDto(MarketPlugIn.SnapshotFromItem(item));
        var accountId = HNMO.Persistence.ObjectExtensions.GetId(account);
        var now = this.TimeProvider.GetUtcNow().UtcDateTime;
        var auction = new AuctionRecord
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            SellerLogin = login,
            SellerCharacter = charName,
            Item = dto,
            Currency = currency,
            StartPrice = startPrice,
            CurrentBid = 0,
            BidCount = 0,
            CreatedAtUtc = now,
            EndsAtUtc = now.AddHours(hours),
            Status = AuctionStatus.Active,
            Version = 1,
        };

        var createStatus = AuctionCreateStatus.InvalidInput;
        var committed = await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (!MarketPlugIn.IsReadyForAccountFeatureAction(player, requireAlive: true)
                || player.SavesDisabled
                || !ReferenceEquals(player.Inventory?.GetItem(slot), item))
            {
                createStatus = AuctionCreateStatus.InvalidItem;
                return false;
            }

            if (fee > 0 && player.Money < fee)
            {
                await NotifyPlayerAsync(player, $"Need {fee:N0} Zen listing fee.", $"Cần {fee:N0} Zen phí mở đấu giá.").ConfigureAwait(false);
                return false;
            }

            var held = await HeldItems.HoldAsync(player, item).ConfigureAwait(false);
            if (held is null || held.Id == Guid.Empty)
            {
                await NotifyPlayerAsync(player, "Could not lock item for auction; it stays in your bag.", "Không thể khóa vật phẩm để đấu giá; vật phẩm vẫn ở trong túi.").ConfigureAwait(false);
                return false;
            }

            dto.StorageId = held.Id;
            dto.HeldByAccountId = accountId;
            dto.HeldByLogin = login;

            var feePaid = false;
            if (fee > 0)
            {
                feePaid = player.TryRemoveMoney(fee);
                if (!feePaid)
                {
                    await HeldItems.ReleaseAsync(player, held).ConfigureAwait(false);
                    await NotifyPlayerAsync(player, $"Need {fee:N0} Zen listing fee.", $"Cần {fee:N0} Zen phí mở đấu giá.").ConfigureAwait(false);
                    return false;
                }
            }

            var opId = Guid.NewGuid();
            var request = new AssetOperationRequest(
                opId,
                accountId,
                "auction-create",
                AssetOperationCommitter.PayloadHash($"auction-create|{auction.Id}|{login}|{fee}|{held.Id:N}"),
                "game",
                auction.Id,
                [],
                TransactionalAction: async (conn, tx, ct) =>
                {
                    createStatus = await store.CreateAuctionInTxAsync(conn, tx, auction, cfg.MaxAuctionsPerAccount, ct).ConfigureAwait(false);
                    return createStatus == AuctionCreateStatus.Success;
                });

            var status = await this.CommitOperationAsync(player, request).ConfigureAwait(false);
            if (status is AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted)
            {
                return true;
            }

            if (status is not null)
            {
                if (feePaid)
                {
                    player.TryAddMoney(fee);
                }

                await HeldItems.ReleaseAsync(player, held).ConfigureAwait(false);
                var (en, vi) = createStatus switch
                {
                    AuctionCreateStatus.LimitReached => ($"You reached the maximum of {cfg.MaxAuctionsPerAccount} active auctions.", $"Bạn đã đạt giới hạn {cfg.MaxAuctionsPerAccount} phiên đấu giá đang mở."),
                    AuctionCreateStatus.DuplicateSerial => ("This item is already in an active auction.", "Vật phẩm này đang nằm trong một phiên đấu giá khác."),
                    _ => ("Could not save auction; item returned to your bag.", "Không thể lưu đấu giá; vật phẩm đã trả về túi."),
                };
                await NotifyPlayerAsync(player, en, vi).ConfigureAwait(false);
            }

            return false;
        }).ConfigureAwait(false);

        if (!committed)
        {
            return false;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            TimestampUtc = now,
            Kind = ActivityKind.ItemMarket,
            Account = login,
            Character = charName,
            Details = $"Created auction {auction.Id} for {dto.NameEn} starting at {startPrice:N0} {currency}.",
        });

        await NotifyPlayerAsync(
            player,
            $"Auction {auction.Id} started for {dto.NameEn} ({startPrice:N0} {currency}, {hours}h).",
            $"Đã mở đấu giá {auction.Id} cho {dto.NameVi} ({startPrice:N0} {currency}, {hours} giờ).").ConfigureAwait(false);
        return true;
    }

    /// <summary>Places a bid on an active auction.</summary>
    /// <param name="player">The bidder.</param>
    /// <param name="auctionId">Auction id.</param>
    /// <param name="amount">Bid amount.</param>
    /// <returns>True if bid succeeded.</returns>
    public async ValueTask<bool> PlaceBidAsync(Player player, string auctionId, int amount)
    {
        if (await RefuseWhileClosingAsync(player).ConfigureAwait(false))
        {
            return false;
        }

        if (amount <= 0)
        {
            await NotifyPlayerAsync(player, "Bid amount must be greater than 0.", "Giá đặt phải lớn hơn 0.").ConfigureAwait(false);
            return false;
        }

        if (!MarketPlugIn.IsReadyForAccountFeatureAction(player, requireAlive: true))
        {
            await NotifyPlayerAsync(player, "Close open windows before bidding.", "Hãy đóng cửa sổ đang mở trước khi đặt giá.").ConfigureAwait(false);
            return false;
        }

        var cfg = this.Configuration ?? new AuctionConfiguration();
        if (!await this.EnsureSafeZoneAsync(player, cfg).ConfigureAwait(false))
        {
            return false;
        }

        if (player.Account is not { LoginName: { Length: > 0 } login } account || player.SelectedCharacter is not { Name: { Length: > 0 } charName })
        {
            return false;
        }

        var store = this.GetStore();
        var existing = await store.GetAuctionAsync(auctionId).ConfigureAwait(false);
        if (existing is null)
        {
            await NotifyPlayerAsync(player, "Auction not found.", "Không tìm thấy phiên đấu giá.").ConfigureAwait(false);
            return false;
        }

        if (string.Equals(existing.SellerLogin, login, StringComparison.OrdinalIgnoreCase))
        {
            await NotifyPlayerAsync(player, "You cannot bid on your own auction.", "Bạn không thể tự đặt giá cho phiên đấu giá của mình.").ConfigureAwait(false);
            return false;
        }

        if (existing.Currency != AuctionCurrency.Zen && !IsCashShopCurrencyAllowed(player))
        {
            await NotifyPlayerAsync(player, "Only Zen auctions are allowed on this realm.", "Kênh chơi này chỉ cho phép đấu giá bằng Zen.").ConfigureAwait(false);
            return false;
        }

        var now = this.TimeProvider.GetUtcNow().UtcDateTime;
        var accountId = HNMO.Persistence.ObjectExtensions.GetId(account);
        AuctionBidResult? bidResult = null;
        var committed = await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (!MarketPlugIn.IsReadyForAccountFeatureAction(player, requireAlive: true) || player.SavesDisabled)
            {
                return false;
            }

            CashShopCoinGrant? coinReceipt = null;
            if (existing.Currency == AuctionCurrency.Zen)
            {
                if (!player.TryRemoveMoney(amount))
                {
                    await NotifyPlayerAsync(player, $"Not enough Zen ({amount:N0} required).", $"Không đủ Zen (cần {amount:N0}).").ConfigureAwait(false);
                    return false;
                }
            }
            else
            {
                await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
                var coinType = ToCoinType(existing.Currency);
                if (!account.TrySubtractCashShopCoins(coinType, amount))
                {
                    await NotifyPlayerAsync(player, $"Not enough {existing.Currency} ({amount:N0} required).", $"Không đủ {existing.Currency} (cần {amount:N0}).").ConfigureAwait(false);
                    return false;
                }

                coinReceipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, coinType, -amount, CashShopBalanceReason.MarketPurchase);
            }

            var opId = Guid.NewGuid();
            var request = new AssetOperationRequest(
                opId,
                accountId,
                "auction-bid",
                AssetOperationCommitter.PayloadHash($"auction-bid|{auctionId}|{login}|{existing.Currency}|{amount}"),
                "game",
                auctionId,
                [],
                TransactionalAction: async (conn, tx, ct) =>
                {
                    bidResult = await store.PlaceBidInTxAsync(
                        conn,
                        tx,
                        auctionId,
                        login,
                        charName,
                        amount,
                        cfg.MinBidStepAbsolute,
                        cfg.MinBidStepPercent,
                        cfg.LastMinuteExtensionSeconds,
                        now,
                        ct).ConfigureAwait(false);
                    return bidResult.Status == AuctionBidStatus.Success;
                });

            var status = await this.CommitOperationAsync(player, request).ConfigureAwait(false);
            if (status is AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted)
            {
                return true;
            }

            if (status is not null)
            {
                if (existing.Currency == AuctionCurrency.Zen)
                {
                    player.TryAddMoney(amount);
                }
                else
                {
                    var coinType = ToCoinType(existing.Currency);
                    account.TryAddCashShopCoins(coinType, amount);
                    if (coinReceipt is not null)
                    {
                        await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, coinReceipt).ConfigureAwait(false);
                    }
                }

                var (en, vi) = bidResult?.Status switch
                {
                    AuctionBidStatus.Ended => ("This auction has already ended.", "Phiên đấu giá đã kết thúc."),
                    AuctionBidStatus.SelfBidForbidden => ("You cannot bid on your own auction.", "Bạn không thể tự đặt giá cho phiên của mình."),
                    AuctionBidStatus.AlreadyHighestBidder => ("You are already the highest bidder.", "Bạn đang là người trả giá cao nhất."),
                    AuctionBidStatus.BidTooLow => ($"Bid too low. Minimum required: {bidResult.RequiredMinimumBid:N0}.", $"Giá đặt quá thấp. Tối thiểu: {bidResult.RequiredMinimumBid:N0}."),
                    _ => ("Could not save bid.", "Không thể lưu đặt giá."),
                };
                await NotifyPlayerAsync(player, en, vi).ConfigureAwait(false);
            }

            return false;
        }).ConfigureAwait(false);

        if (!committed)
        {
            return false;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            TimestampUtc = now,
            Kind = ActivityKind.ItemMarket,
            Account = login,
            Character = charName,
            Details = $"Bid {amount:N0} {existing.Currency} on auction {auctionId}.",
        });

        await NotifyPlayerAsync(
            player,
            $"Bid placed: {amount:N0} {existing.Currency} on {existing.Id}.",
            $"Đã đặt giá {amount:N0} {existing.Currency} cho phiên {existing.Id}.").ConfigureAwait(false);
        return true;
    }

    /// <summary>Cancels an active auction owned by <paramref name="player"/> when it has zero bids.</summary>
    /// <param name="player">The seller.</param>
    /// <param name="auctionId">Auction id.</param>
    /// <returns>True if cancelled.</returns>
    public async ValueTask<bool> CancelAuctionAsync(Player player, string auctionId)
    {
        if (!MarketPlugIn.IsReadyForAccountFeatureAction(player, requireAlive: false) || player.Account is not { LoginName: { Length: > 0 } login })
        {
            return false;
        }

        var now = this.TimeProvider.GetUtcNow().UtcDateTime;
        var status = await this.GetStore().CancelAuctionAsync(auctionId, login, now).ConfigureAwait(false);
        if (status != AuctionCancelStatus.Success)
        {
            var (en, vi) = status switch
            {
                AuctionCancelStatus.HasBids => ("Cannot cancel an auction that already has bids.", "Không thể hủy phiên đấu giá đã có người trả giá."),
                AuctionCancelStatus.NotSeller => ("Only the seller can cancel this auction.", "Chỉ người bán mới có thể hủy phiên này."),
                AuctionCancelStatus.NotActive => ("Auction is no longer active.", "Phiên đấu giá không còn mở."),
                _ => ("Auction not found.", "Không tìm thấy phiên đấu giá."),
            };
            await NotifyPlayerAsync(player, en, vi).ConfigureAwait(false);
            return false;
        }

        await this.ClaimAsync(player, notifyIfEmpty: false).ConfigureAwait(false);
        await NotifyPlayerAsync(player, $"Auction {auctionId} cancelled.", $"Đã hủy phiên đấu giá {auctionId}.").ConfigureAwait(false);
        return true;
    }

    /// <summary>Claims pending item deliveries (to bag, or Gremory Case if bag is full) and currency payouts.</summary>
    /// <param name="player">The player.</param>
    /// <param name="notifyIfEmpty">Whether to notify when nothing is pending.</param>
    /// <returns>A task.</returns>
    public async ValueTask ClaimAsync(Player player, bool notifyIfEmpty = true)
    {
        if (player.Account is not { LoginName: { Length: > 0 } login } account || !MarketPlugIn.IsReadyForAccountFeatureAction(player, requireAlive: false))
        {
            return;
        }

        var cfg = this.Configuration ?? new AuctionConfiguration();
        var store = this.GetStore();
        await store.SettleDueAuctionsAsync(this.TimeProvider.GetUtcNow().UtcDateTime, cfg.FeePercent).ConfigureAwait(false);

        var nothingPending = false;
        var itemsClaimed = 0;
        var gremoryClaimed = 0;
        var zenClaimed = 0L;
        var wCoinCClaimed = 0L;
        var wCoinPClaimed = 0L;
        var goblinClaimed = 0L;
        var accountId = HNMO.Persistence.ObjectExtensions.GetId(account);

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (!MarketPlugIn.IsReadyForAccountFeatureAction(player, requireAlive: false) || player.SavesDisabled)
            {
                return;
            }

            var deliveries = await store.PeekDeliveriesAsync(login).ConfigureAwait(false);
            var payouts = await store.PeekPayoutsAsync(login).ConfigureAwait(false);
            if (deliveries.Count == 0 && payouts.Count == 0)
            {
                nothingPending = true;
                return;
            }

            foreach (var d in deliveries)
            {
                if (d.Item.StorageId == Guid.Empty)
                {
                    player.Logger.LogWarning("ItemAuction: delivery {DeliveryId} has no held storage; skipping.", d.Id);
                    continue;
                }

                await store.MarkDeliveryAttemptAsync(d.Id, this.TimeProvider.GetUtcNow().UtcDateTime).ConfigureAwait(false);
                var giveResult = await this.TryDeliverToBagInTxAsync(player, store, d, login, accountId).ConfigureAwait(false);
                if (giveResult == HeldItems.GiveResult.Given)
                {
                    itemsClaimed++;
                }
                else if (giveResult == HeldItems.GiveResult.Gone)
                {
                    player.Logger.LogWarning("ItemAuction: delivery {DeliveryId} (auction {AuctionId}) has a missing held item (storage {StorageId}) for {Login}.", d.Id, d.AuctionId, d.Item.StorageId, login);
                    await NotifyPlayerAsync(
                        player,
                        $"Delivery {d.Id} could not be found in storage; the server team will look into it.",
                        $"Không tìm thấy vật phẩm giao dịch {d.Id} trong kho giữ; đội ngũ máy chủ sẽ kiểm tra.").ConfigureAwait(false);
                }
                else if (giveResult == HeldItems.GiveResult.Bound)
                {
                    player.Logger.LogWarning("ItemAuction: delivery {DeliveryId} (auction {AuctionId}) is bound and blocked from delivery to {Login}.", d.Id, d.AuctionId, login);
                    await NotifyPlayerAsync(
                        player,
                        $"Delivery {d.Id} is bound and held for admin review.",
                        $"Vật phẩm giao dịch {d.Id} đã bị khóa và đang được giữ để kiểm tra.").ConfigureAwait(false);
                }
                else if (giveResult == HeldItems.GiveResult.NoRoom)
                {
                    if (await this.TryDeliverToGremoryCaseInTxAsync(player, store, d, login, accountId, cfg.GremoryExpiryDays).ConfigureAwait(false))
                    {
                        gremoryClaimed++;
                    }
                    else
                    {
                        break;
                    }
                }
                else if (giveResult == HeldItems.GiveResult.Failed)
                {
                    break;
                }
            }

            var maxZen = player.GameContext.Configuration.MaximumInventoryMoney > 0
                ? player.GameContext.Configuration.MaximumInventoryMoney
                : 2_000_000_000;

            foreach (var p in payouts)
            {
                if (p.Currency == AuctionCurrency.Zen)
                {
                    if ((long)player.Money + p.Amount > maxZen)
                    {
                        await NotifyPlayerAsync(
                            player,
                            $"Cannot claim {p.Amount:N0} Zen: inventory Zen limit ({maxZen:N0}) reached.",
                            $"Không thể nhận {p.Amount:N0} Zen: đã đạt giới hạn Zen túi đồ ({maxZen:N0}).").ConfigureAwait(false);
                        continue;
                    }

                    if (!player.TryAddMoney(p.Amount))
                    {
                        continue;
                    }

                    var payReq = new AssetOperationRequest(
                        Guid.NewGuid(),
                        accountId,
                        "auction-claim-zen",
                        AssetOperationCommitter.PayloadHash($"auction-claim-zen|{p.Id}|{login}|{p.Amount}"),
                        "game",
                        p.Id,
                        [],
                        TransactionalAction: (conn, tx, ct) => new ValueTask<bool>(store.CompletePayoutInTxAsync(conn, tx, p.Id, login, ct)));
                    var payStatus = await this.CommitOperationAsync(player, payReq).ConfigureAwait(false);
                    if (payStatus is AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted)
                    {
                        zenClaimed += p.Amount;
                    }
                    else if (payStatus is not null)
                    {
                        player.TryRemoveMoney(p.Amount);
                    }
                    else
                    {
                        break;
                    }
                }
                else
                {
                    if (!IsCashShopCurrencyAllowed(player))
                    {
                        continue;
                    }

                    var coinType = ToCoinType(p.Currency);
                    if (!account.TryAddCashShopCoins(coinType, p.Amount))
                    {
                        continue;
                    }

                    var receipt = CashShopBalanceReceipt.Record(
                        player.PersistenceContext,
                        account,
                        coinType,
                        p.Amount,
                        CashShopBalanceReason.MarketPurchase,
                        $"auction-payout:{p.Id}");

                    var payReq = new AssetOperationRequest(
                        Guid.NewGuid(),
                        accountId,
                        "auction-claim-coins",
                        AssetOperationCommitter.PayloadHash($"auction-claim-coins|{p.Id}|{login}|{p.Currency}|{p.Amount}"),
                        "game",
                        p.Id,
                        [],
                        TransactionalAction: (conn, tx, ct) => new ValueTask<bool>(store.CompletePayoutInTxAsync(conn, tx, p.Id, login, ct)));
                    var payStatus = await this.CommitOperationAsync(player, payReq).ConfigureAwait(false);
                    if (payStatus is AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted)
                    {
                        switch (p.Currency)
                        {
                            case AuctionCurrency.WCoinC: wCoinCClaimed += p.Amount; break;
                            case AuctionCurrency.WCoinP: wCoinPClaimed += p.Amount; break;
                            case AuctionCurrency.GoblinPoints: goblinClaimed += p.Amount; break;
                        }
                    }
                    else
                    {
                        if (payStatus is not null)
                        {
                            account.TrySubtractCashShopCoins(coinType, p.Amount);
                            await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
                        }
                        else
                        {
                            break;
                        }
                    }
                }
            }
        }).ConfigureAwait(false);

        if (nothingPending)
        {
            if (notifyIfEmpty)
            {
                await NotifyPlayerAsync(player, "You have no pending auction items or payouts.", "Bạn không có vật phẩm hoặc tiền đấu giá chờ nhận.").ConfigureAwait(false);
            }

            return;
        }

        if (itemsClaimed > 0 || gremoryClaimed > 0 || zenClaimed > 0 || wCoinCClaimed > 0 || wCoinPClaimed > 0 || goblinClaimed > 0)
        {
            var enParts = new List<string>();
            var viParts = new List<string>();
            if (itemsClaimed > 0) { enParts.Add($"{itemsClaimed} bag item(s)"); viParts.Add($"{itemsClaimed} vật phẩm vào túi"); }
            if (gremoryClaimed > 0) { enParts.Add($"{gremoryClaimed} Gremory Case item(s)"); viParts.Add($"{gremoryClaimed} vào Gremory Case"); }
            if (zenClaimed > 0) { enParts.Add($"{zenClaimed:N0} Zen"); viParts.Add($"{zenClaimed:N0} Zen"); }
            if (wCoinCClaimed > 0) { enParts.Add($"{wCoinCClaimed:N0} WCoinC"); viParts.Add($"{wCoinCClaimed:N0} WCoinC"); }
            if (wCoinPClaimed > 0) { enParts.Add($"{wCoinPClaimed:N0} WCoinP"); viParts.Add($"{wCoinPClaimed:N0} WCoinP"); }
            if (goblinClaimed > 0) { enParts.Add($"{goblinClaimed:N0} Goblin Points"); viParts.Add($"{goblinClaimed:N0} Điểm Goblin"); }
            await NotifyPlayerAsync(
                player,
                $"Claimed {string.Join(", ", enParts)}.",
                $"Đã nhận {string.Join(", ", viParts)}.").ConfigureAwait(false);
        }
    }

    private async ValueTask<HeldItems.GiveResult> TryDeliverToBagInTxAsync(
        Player player,
        IAuctionStore store,
        AuctionDeliveryRecord delivery,
        string login,
        Guid accountId)
    {
        if (player.Inventory is not { } inventory || delivery.Item.StorageId == Guid.Empty)
        {
            return HeldItems.GiveResult.Failed;
        }

        var storage = await player.PersistenceContext.GetByIdAsync<ItemStorage>(delivery.Item.StorageId).ConfigureAwait(false);
        if (storage is null || storage.Items.FirstOrDefault() is not { } item)
        {
            return HeldItems.GiveResult.Gone;
        }

        if (delivery.Item.HeldByAccountId != Guid.Empty
            && accountId != delivery.Item.HeldByAccountId
            && GiftItemRegistry.IsBound(item.Serial))
        {
            return HeldItems.GiveResult.Bound;
        }

        if (inventory.CheckInvSpace(item) is not { } slot)
        {
            return HeldItems.GiveResult.NoRoom;
        }

        storage.Items.Remove(item);
        if (!await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
        {
            storage.Items.Add(item);
            return HeldItems.GiveResult.NoRoom;
        }

        var req = new AssetOperationRequest(
            Guid.NewGuid(),
            accountId,
            "auction-claim-item",
            AssetOperationCommitter.PayloadHash($"auction-claim-item|{delivery.Id}|{login}"),
            "game",
            delivery.Id,
            [],
            TransactionalAction: (conn, tx, ct) => new ValueTask<bool>(store.CompleteDeliveryInTxAsync(conn, tx, delivery.Id, login, ct)));
        var status = await this.CommitOperationAsync(player, req).ConfigureAwait(false);
        if (status is AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted)
        {
            try
            {
                await player.PersistenceContext.DeleteAsync(storage).ConfigureAwait(false);
                await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogWarning(ex, "ItemAuction: could not remove empty held storage {StorageId}.", delivery.Item.StorageId);
            }

            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
            return HeldItems.GiveResult.Given;
        }

        if (status is not null)
        {
            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            item.ItemSlot = 0;
            storage.Items.Add(item);
        }

        return HeldItems.GiveResult.Failed;
    }

    private async ValueTask<bool> TryDeliverToGremoryCaseInTxAsync(
        Player player,
        IAuctionStore store,
        AuctionDeliveryRecord delivery,
        string login,
        Guid accountId,
        int expiryDays)
    {
        try
        {
            if (delivery.Item.StorageId == Guid.Empty)
            {
                return false;
            }

            var heldStorage = await player.PersistenceContext.GetByIdAsync<ItemStorage>(delivery.Item.StorageId).ConfigureAwait(false);
            var itemToStore = heldStorage?.Items.FirstOrDefault();
            if (heldStorage is null || itemToStore?.Definition is null)
            {
                return false;
            }

            var staged = GremoryCaseStore.StageCharacterRewardInContext(player, itemToStore, GremoryCaseSource.Other, expiryDays, out var boundTag);
            if (staged is not { } s)
            {
                return false;
            }

            var request = new AssetOperationRequest(
                Guid.NewGuid(),
                accountId,
                "auction-claim-gremory",
                AssetOperationCommitter.PayloadHash($"auction-claim-gremory|{delivery.Id}|{s.Id:N}|{login}"),
                "game",
                delivery.Id,
                [],
                TransactionalAction: (conn, tx, ct) => new ValueTask<bool>(store.CompleteDeliveryInTxAsync(conn, tx, delivery.Id, login, ct)));
            var status = await this.CommitOperationAsync(player, request).ConfigureAwait(false);
            if (status is AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted)
            {
                try
                {
                    await player.PersistenceContext.DeleteAsync(heldStorage).ConfigureAwait(false);
                    await player.SaveProgressAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    player.Logger.LogWarning(ex, "ItemAuction: could not remove held storage {StorageId} after Gremory Case move.", delivery.Item.StorageId);
                }

                if (boundTag is not null)
                {
                    HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.AddPending(GremoryCaseService.BoundOriginKey(s.Id), boundTag, "GremoryCase");
                }

                return true;
            }

            if (status is not null)
            {
                await player.PersistenceContext.DeleteAsync(s.Operation).ConfigureAwait(false);
            }

            return false;
        }
        catch (Exception ex)
        {
            player.Logger.LogWarning(ex, "ItemAuction: Gremory Case fallback failed for delivery {DeliveryId}.", delivery.Id);
            return false;
        }
    }

    private ValueTask<AssetCommitStatus?> CommitOperationAsync(Player player, AssetOperationRequest request) =>
        this.CommitForTests is not null
            ? this.CommitForTests(player, request)
            : AssetOperationCommitter.CommitAsync(player, request);

    /// <summary>This host may not use auctions any more: no new ones and no new bids. Running ones end as usual and are paid out.</summary>
    private static async ValueTask<bool> RefuseWhileClosingAsync(Player player)
    {
        if (!IsClosing)
        {
            return false;
        }

        await NotifyPlayerAsync(player, "Item Auction takes no new auctions and bids. Running auctions end as usual, and you can still claim what is yours.", "Đấu giá đã ngừng nhận phiên và lượt đặt giá mới. Các phiên đang chạy vẫn kết thúc bình thường, bạn vẫn nhận được đồ và tiền của mình.").ConfigureAwait(false);
        return true;
    }

    private static bool IsCashShopCurrencyAllowed(Player player) =>
        !ClassicRules.Active
        && CashShop.CashShopFeaturePlugIn.GetSettings(player.GameContext) is not null;

    private async ValueTask<bool> EnsureSafeZoneAsync(Player player, AuctionConfiguration cfg)
    {
        if (!cfg.SafeZoneOnly || player.CurrentMap is null)
        {
            return true;
        }

        if (player.CurrentMap.Terrain.SafezoneMap[player.Position.X, player.Position.Y])
        {
            return true;
        }

        await NotifyPlayerAsync(player, "Enter a town safe zone to use Item Auction.", "Hãy vào vùng an toàn trong thành để dùng Đấu giá vật phẩm.").ConfigureAwait(false);
        return false;
    }

    private static bool IsQuestOrBoundDefinition(ItemDefinition def)
        => def.IsBoundToCharacter || (def.Group == 14 && def.Number is >= 23 and <= 26);

    private static CashShopCoinType ToCoinType(AuctionCurrency currency) => currency switch
    {
        AuctionCurrency.WCoinC => CashShopCoinType.WCoinC,
        AuctionCurrency.WCoinP => CashShopCoinType.WCoinP,
        AuctionCurrency.GoblinPoints => CashShopCoinType.GoblinPoints,
        _ => CashShopCoinType.WCoinC,
    };

    private static AuctionItemDto ToDto(MarketItemSnapshot s) => new()
    {
        Group = s.Group,
        Number = s.Number,
        Level = s.Level,
        Durability = s.Durability,
        Skill = s.Skill,
        Luck = s.Luck,
        OptionLevel = s.OptionLevel,
        ExcellentOptions = s.ExcellentOptions,
        NameEn = s.NameEn,
        NameVi = s.NameVi,
        StorageId = s.StorageId,
        Serial = s.Serial ?? Guid.Empty,
        HeldByAccountId = s.HeldByAccountId,
        HeldByLogin = s.HeldByLogin,
    };

    private static async ValueTask NotifyPlayerAsync(Player player, string en, string vi)
    {
        var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(isVi ? vi : en, MessageType.BlueNormal)).ConfigureAwait(false);
    }
}
