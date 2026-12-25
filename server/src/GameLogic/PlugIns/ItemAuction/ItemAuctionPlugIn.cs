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
[Display(Name = "HNMO Item Auction", Description = "Per-season Item Auction with escrow, last-minute extension, and Gremory Case delivery (OFF by default).")]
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

    /// <summary>Gets or sets an optional store override for unit tests.</summary>
    internal IAuctionStore? StoreOverride { get; set; }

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
        var existingActive = await store.ListActiveAuctionsAsync(200).ConfigureAwait(false);
        if (existingActive.Any(a => a.Item.Serial == serial))
        {
            await NotifyPlayerAsync(player, "This item is already in an active auction.", "Vật phẩm này đang nằm trong một phiên đấu giá khác.").ConfigureAwait(false);
            return false;
        }

        var dto = ToDto(MarketPlugIn.SnapshotFromItem(item));
        var held = await HeldItems.HoldAsync(player, item).ConfigureAwait(false);
        if (held is null || held.Id == Guid.Empty)
        {
            await NotifyPlayerAsync(player, "Could not lock item for auction; it stays in your bag.", "Không thể khóa vật phẩm để đấu giá; vật phẩm vẫn ở trong túi.").ConfigureAwait(false);
            return false;
        }

        dto.StorageId = held.Id;
        dto.HeldByAccountId = HNMO.Persistence.ObjectExtensions.GetId(account);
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

        var createStatus = await store.CreateAuctionAsync(auction, cfg.MaxAuctionsPerAccount).ConfigureAwait(false);
        if (createStatus != AuctionCreateStatus.Success)
        {
            if (feePaid)
            {
                player.TryAddMoney(fee);
            }

            await HeldItems.ReleaseAsync(player, held).ConfigureAwait(false);
            await NotifyPlayerAsync(
                player,
                createStatus == AuctionCreateStatus.LimitReached
                    ? $"You reached the maximum of {cfg.MaxAuctionsPerAccount} active auctions."
                    : "Could not create auction.",
                createStatus == AuctionCreateStatus.LimitReached
                    ? $"Bạn đã đạt giới hạn {cfg.MaxAuctionsPerAccount} phiên đấu giá đang mở."
                    : "Không thể tạo phiên đấu giá.").ConfigureAwait(false);
            return false;
        }

        var saved = await player.SaveProgressAsync().ConfigureAwait(false);
        if (!saved)
        {
            await store.CancelAuctionAsync(auction.Id, login, now).ConfigureAwait(false);
            if (feePaid)
            {
                player.TryAddMoney(fee);
            }

            await HeldItems.ReleaseAsync(player, held).ConfigureAwait(false);
            await NotifyPlayerAsync(player, "Could not save auction; item returned to your bag.", "Không thể lưu đấu giá; vật phẩm đã trả về túi.").ConfigureAwait(false);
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

        if (!await this.TryDebitBidAsync(player, account, existing.Currency, amount).ConfigureAwait(false))
        {
            return false;
        }

        var now = this.TimeProvider.GetUtcNow().UtcDateTime;
        var bidResult = await store.PlaceBidAsync(
            auctionId,
            login,
            charName,
            amount,
            cfg.MinBidStepAbsolute,
            cfg.MinBidStepPercent,
            cfg.LastMinuteExtensionSeconds,
            now).ConfigureAwait(false);

        if (bidResult.Status != AuctionBidStatus.Success)
        {
            await this.RefundBidAsync(player, account, existing.Currency, amount).ConfigureAwait(false);
            var (en, vi) = bidResult.Status switch
            {
                AuctionBidStatus.Ended => ("This auction has already ended.", "Phiên đấu giá đã kết thúc."),
                AuctionBidStatus.SelfBidForbidden => ("You cannot bid on your own auction.", "Bạn không thể tự đặt giá cho phiên của mình."),
                AuctionBidStatus.AlreadyHighestBidder => ("You are already the highest bidder.", "Bạn đang là người trả giá cao nhất."),
                AuctionBidStatus.BidTooLow => ($"Bid too low. Minimum required: {bidResult.RequiredMinimumBid:N0}.", $"Giá đặt quá thấp. Tối thiểu: {bidResult.RequiredMinimumBid:N0}."),
                _ => ("Bid rejected.", "Không thể đặt giá."),
            };
            await NotifyPlayerAsync(player, en, vi).ConfigureAwait(false);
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

        var deliveries = await store.PeekDeliveriesAsync(login).ConfigureAwait(false);
        var payouts = await store.PeekPayoutsAsync(login).ConfigureAwait(false);
        if (deliveries.Count == 0 && payouts.Count == 0)
        {
            if (notifyIfEmpty)
            {
                await NotifyPlayerAsync(player, "You have no pending auction items or payouts.", "Bạn không có vật phẩm hoặc tiền đấu giá chờ nhận.").ConfigureAwait(false);
            }

            return;
        }

        var itemsClaimed = 0;
        var gremoryClaimed = 0;
        foreach (var d in deliveries)
        {
            await store.MarkDeliveryAttemptAsync(d.Id, this.TimeProvider.GetUtcNow().UtcDateTime).ConfigureAwait(false);
            var giveResult = d.Item.StorageId == Guid.Empty
                ? (await GiftCodeRewards.GiveGoodsAsync(player, ToOwedReward(d.Item)).ConfigureAwait(false) ? HeldItems.GiveResult.Given : HeldItems.GiveResult.NoRoom)
                : await HeldItems.GiveAsync(player, d.Item.StorageId, d.Item.HeldByAccountId).ConfigureAwait(false);

            if (giveResult == HeldItems.GiveResult.Given || giveResult == HeldItems.GiveResult.Gone)
            {
                await store.CompleteDeliveryAsync(d.Id).ConfigureAwait(false);
                itemsClaimed++;
            }
            else if (giveResult == HeldItems.GiveResult.NoRoom)
            {
                if (await this.TryDeliverToGremoryCaseAsync(player, d, cfg.GremoryExpiryDays).ConfigureAwait(false))
                {
                    await store.CompleteDeliveryAsync(d.Id).ConfigureAwait(false);
                    gremoryClaimed++;
                }
            }
        }

        var zenClaimed = 0L;
        var claimId = Guid.NewGuid().ToString("N");
        var maxZen = player.GameContext.Configuration.MaximumInventoryMoney > 0
            ? player.GameContext.Configuration.MaximumInventoryMoney
            : 2_000_000_000;

        foreach (var p in payouts)
        {
            if (!await store.BeginPayoutClaimAsync(p.Id, claimId).ConfigureAwait(false))
            {
                continue;
            }

            var ok = false;
            try
            {
                if (p.Currency == AuctionCurrency.Zen)
                {
                    if ((long)player.Money + p.Amount > maxZen)
                    {
                        await NotifyPlayerAsync(
                            player,
                            $"Cannot claim {p.Amount:N0} Zen: inventory Zen limit ({maxZen:N0}) reached.",
                            $"Không thể nhận {p.Amount:N0} Zen: đã đạt giới hạn Zen túi đồ ({maxZen:N0}).").ConfigureAwait(false);
                        ok = false;
                    }
                    else if (player.TryAddMoney(p.Amount) && await player.SaveProgressAsync().ConfigureAwait(false))
                    {
                        zenClaimed += p.Amount;
                        ok = true;
                    }
                }
                else
                {
                    var coinType = ToCoinType(p.Currency);
                    if (CashShopCoinExtensions.TryRestoreOrQueueCashShopCoins(
                            player.PersistenceContext,
                            account,
                            coinType,
                            p.Amount,
                            CashShopBalanceReason.MarketPurchase,
                            "HNMO Item Auction",
                            $"auction-payout:{p.Id}",
                            logger: player.Logger)
                        && await player.SaveProgressAsync().ConfigureAwait(false))
                    {
                        ok = true;
                    }
                }
            }
            finally
            {
                await store.EndPayoutClaimAsync(p.Id, claimId, ok).ConfigureAwait(false);
            }
        }

        if (itemsClaimed > 0 || gremoryClaimed > 0 || zenClaimed > 0)
        {
            await NotifyPlayerAsync(
                player,
                $"Claimed {itemsClaimed} bag item(s), {gremoryClaimed} Gremory Case item(s), {zenClaimed:N0} Zen.",
                $"Đã nhận {itemsClaimed} vật phẩm vào túi, {gremoryClaimed} vào Gremory Case, {zenClaimed:N0} Zen.").ConfigureAwait(false);
        }
    }

    private async ValueTask<bool> TryDeliverToGremoryCaseAsync(Player player, AuctionDeliveryRecord delivery, int expiryDays)
    {
        try
        {
            Item? itemToStore = null;
            ItemStorage? heldStorage = null;
            if (delivery.Item.StorageId != Guid.Empty)
            {
                heldStorage = await player.PersistenceContext.GetByIdAsync<ItemStorage>(delivery.Item.StorageId).ConfigureAwait(false);
                itemToStore = heldStorage?.Items.FirstOrDefault();
            }
            else
            {
                var def = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == delivery.Item.Group && i.Number == delivery.Item.Number);
                if (def is not null)
                {
                    itemToStore = player.PersistenceContext.CreateNew<Item>();
                    itemToStore.Definition = def;
                    itemToStore.Level = delivery.Item.Level;
                    itemToStore.Durability = delivery.Item.Durability;
                    itemToStore.HasSkill = delivery.Item.Skill;
                }
            }

            if (itemToStore?.Definition is null)
            {
                return false;
            }

            var addResult = await GremoryCaseService.AddForCharacterAsync(player, itemToStore, GremoryCaseSource.Other, expiryDays).ConfigureAwait(false);
            if (!addResult.Added)
            {
                return false;
            }

            if (heldStorage is not null)
            {
                await player.PersistenceContext.DeleteAsync(heldStorage).ConfigureAwait(false);
                await player.SaveProgressAsync().ConfigureAwait(false);
            }

            return true;
        }
        catch (Exception ex)
        {
            player.Logger.LogWarning(ex, "ItemAuction: Gremory Case fallback failed for delivery {DeliveryId}.", delivery.Id);
            return false;
        }
    }

    private async ValueTask<bool> TryDebitBidAsync(Player player, Account account, AuctionCurrency currency, int amount)
    {
        if (currency == AuctionCurrency.Zen)
        {
            if (player.SavesDisabled || !player.TryRemoveMoney(amount))
            {
                await NotifyPlayerAsync(player, $"Not enough Zen ({amount:N0} required).", $"Không đủ Zen (cần {amount:N0}).").ConfigureAwait(false);
                return false;
            }

            if (!await player.SaveProgressAsync().ConfigureAwait(false))
            {
                player.TryAddMoney(amount);
                return false;
            }

            return true;
        }

        var coinType = ToCoinType(currency);
        if (!account.TrySubtractCashShopCoins(coinType, amount))
        {
            await NotifyPlayerAsync(player, $"Not enough {currency} ({amount:N0} required).", $"Không đủ {currency} (cần {amount:N0}).").ConfigureAwait(false);
            return false;
        }

        CashShopBalanceReceipt.Record(player.PersistenceContext, account, coinType, -amount, CashShopBalanceReason.MarketPurchase);

        if (!await player.SaveProgressAsync().ConfigureAwait(false))
        {
            CashShopCoinExtensions.TryRestoreOrQueueCashShopCoins(
                player.PersistenceContext,
                account,
                coinType,
                amount,
                CashShopBalanceReason.MarketPurchase,
                "HNMO Item Auction",
                "auction-bid-rollback",
                logger: player.Logger);
            return false;
        }

        return true;
    }

    private async ValueTask RefundBidAsync(Player player, Account account, AuctionCurrency currency, int amount)
    {
        if (currency == AuctionCurrency.Zen)
        {
            player.TryAddMoney(amount);
            await player.SaveProgressAsync().ConfigureAwait(false);
            return;
        }

        var coinType = ToCoinType(currency);
        CashShopCoinExtensions.TryRestoreOrQueueCashShopCoins(
            player.PersistenceContext,
            account,
            coinType,
            amount,
            CashShopBalanceReason.MarketPurchase,
            "HNMO Item Auction",
            "auction-bid-refund",
            logger: player.Logger);
        await player.SaveProgressAsync().ConfigureAwait(false);
    }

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

    private static GiftCodeOwedReward ToOwedReward(AuctionItemDto s) => new()
    {
        Items =
        [
            new GiftCodeItem
            {
                Group = s.Group,
                Number = s.Number,
                Level = s.Level,
                Durability = s.Durability,
                Count = 1,
                Skill = s.Skill,
                Luck = s.Luck,
                OptionLevel = s.OptionLevel,
                ExcellentOptions = s.ExcellentOptions,
            },
        ],
    };

    private static async ValueTask NotifyPlayerAsync(Player player, string en, string vi)
    {
        var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(isVi ? vi : en, MessageType.BlueNormal)).ConfigureAwait(false);
    }
}
