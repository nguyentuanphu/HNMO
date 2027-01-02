// <copyright file="MarketPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Escrow Item Market plug-in (OFF by default): list bag items for Zen or CashShop coins (<kbd>Shift+T</kbd>, Market Julia NPC, or website),
/// atomic concurrent purchase handling, market fee, banned item filters, and full audit logging.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MarketPlugIn_Name), Description = nameof(PlugInResources.MarketPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A41D9B83-27F6-409C-B1E4-5C83D2F6E790")]
public sealed class MarketPlugIn :
    IPeriodicTaskPlugIn,
    IPlayerStateChangedPlugIn,
    IPlayerTalkToNpcPlugIn,
    ISupportCustomConfiguration<MarketConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    private readonly SemaphoreSlim _accessGate = new(1, 1);
    private (MarketConfiguration Config, MarketEngine Engine)? _engine;
    private DateTime _lastExpireUtc = DateTime.MinValue;
    private int _reconciling;

    /// <inheritdoc />
    public MarketConfiguration? Configuration { get; set; }

    /// <summary>
    /// Gets a value indicating whether the market takes no new listings and purchases, but still gives back what players have
    /// in it. See <see cref="IHubFeatureGate.IsFeatureClosing"/>.
    /// </summary>
    public static bool IsClosing => HubFeatureGate.Default.IsFeatureClosing("payments-vip:market");

    /// <summary>Gets a value indicating whether Market is closing for this realm (Hub closing OR Classic 0.97d without ClassicOptIn).</summary>
    public bool IsClosingForCurrentRealm => IsClosing || (ClassicRules.Active && !ClassicOptInMigration.IsUncertain(typeof(MarketPlugIn).GUID) && !(this.Configuration ?? new MarketConfiguration()).ClassicOptIn);

    /// <summary>Gets the active <see cref="MarketPlugIn"/> for a game context, or <c>null</c> when disabled.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The active plug-in, or <c>null</c>.</returns>
    public static MarketPlugIn? Get(IGameContext gameContext) =>
        gameContext.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<MarketPlugIn>().FirstOrDefault();

    /// <summary>Checks whether <paramref name="player"/> is in a clean world state safe for account economy mutations.</summary>
    /// <param name="player">Target player.</param>
    /// <param name="requireAlive">Whether the player must also be alive.</param>
    /// <returns><see langword="true"/> when not trading, dueling, opening NPC dialog, or using a backup inventory.</returns>
    internal static bool IsReadyForAccountFeatureAction(Player player, bool requireAlive = true) =>
        player.PlayerState.CurrentState == PlayerState.EnteredWorld
        && player.BackupInventory is null
        && (!requireAlive || player.IsAlive)
        && player.DuelRoom is null
        && !player.IsTemplatePlayer
        && player.Account?.IsBot != true;

    /// <summary>Captures a portable item snapshot from an inventory item entity.</summary>
    /// <param name="item">The source item.</param>
    /// <returns>The item snapshot.</returns>
    public static MarketItemSnapshot SnapshotFromItem(Item item)
    {
        var def = item.Definition!;
        var optionLevel = (byte)(item.ItemOptions.FirstOrDefault(o => o.ItemOption?.OptionType == ItemOptionTypes.Option)?.Level ?? 0);
        var hasLuck = item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Luck);
        var exMask = (byte)item.ItemOptions
            .Where(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent && o.ItemOption.Number is >= 1 and <= 8)
            .Aggregate(0, (mask, o) => mask | (1 << (o.ItemOption!.Number - 1)));
        var en = def.Name.GetTranslation(CultureInfo.GetCultureInfo("en")) ?? def.Name.ValueInNeutralLanguage;
        var vi = def.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) ?? en;

        return new MarketItemSnapshot
        {
            Group = def.Group,
            Number = def.Number,
            Level = item.Level,
            Durability = (byte)Math.Clamp((int)item.Durability, 0, 255),
            Skill = item.HasSkill,
            Luck = hasLuck,
            OptionLevel = optionLevel,
            ExcellentOptions = exMask,
            NameEn = ItemCosts.NameWithPieces(item, en),
            NameVi = ItemCosts.NameWithPieces(item, vi),
            Serial = item.EnsureSerial(),
            Valuable = ItemTraceHelper.IsValuable(item),
        };
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MarketConfiguration();

    /// <summary>Gets or sets a test hook run after a Zen payout was paid and before its claim ends (MF-C tests).</summary>
    internal Func<MarketPendingZen, ValueTask>? AfterZenPaidForTests { get; set; }

    /// <summary>Gets or sets a test hook which commits a Zen payout in place of <see cref="AssetOperationCommitter.CommitAsync"/> (MF-D, SF-4 tests).</summary>
    internal Func<Player, HNMO.Persistence.AssetOperationRequest, ValueTask<HNMO.Persistence.AssetCommitStatus?>>? CommitForTests { get; set; }

    /// <summary>Gets or creates the market engine for the current configuration.</summary>
    /// <returns>The engine.</returns>
    public MarketEngine GetEngine()
    {
        var cfg = this.Configuration ??= new MarketConfiguration();
        if (this._engine is { } cached && ReferenceEquals(cached.Config, cfg))
        {
            return cached.Engine;
        }

        var engine = new MarketEngine(cfg, MarketStore.Open(cfg.FileName), enabled: true);
        this._engine = (cfg, engine);
        return engine;
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var utcNow = DateTime.UtcNow;
        if (utcNow - this._lastExpireUtc < TimeSpan.FromMinutes(1))
        {
            return;
        }

        if (Interlocked.Exchange(ref this._reconciling, 1) == 1)
        {
            return;
        }

        try
        {
            this._lastExpireUtc = utcNow;
            var engine = this.GetEngine();
            engine.ExpireDueListings(utcNow);
            var logger = gameContext.LoggerFactory.CreateLogger<MarketPlugIn>();
            await MarketReconciler.ReconcilePendingPurchasesAsync(
                engine,
                gameContext.PersistenceContextProvider,
                null,
                gameContext.Configuration,
                logger,
                MarketReconciler.DefaultMinAgeForRelease).ConfigureAwait(false);
            await MarketReconciler.ReconcileCoinPayoutsInGameAsync(engine, gameContext, logger).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            gameContext.LoggerFactory.CreateLogger<MarketPlugIn>().LogWarning(ex, "Market: periodic reconciliation tick failed.");
        }
        finally
        {
            Interlocked.Exchange(ref this._reconciling, 0);
        }
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.EnteredWorld && player.SelectedCharacter is not null)
        {
            if (player.Account?.LoginName is { Length: > 0 } login)
            {
                await MarketReconciler.ReconcileCoinPayoutsInGameAsync(this.GetEngine(), player.GameContext, player.Logger, sellerLoginFilter: login).ConfigureAwait(false);
            }

            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (npc.Definition.Number != cfg.MarketNpcNumber || cfg.MarketNpcNumber <= 0)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        await this.SendStateAsync(player, requested: true, actionResult: "Open").ConfigureAwait(false);
    }

    /// <summary>Sends the player's Item Market snapshot via <c>F5 39</c>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested by the client.</param>
    /// <param name="actionResult">Optional action result code.</param>
    /// <param name="messageEn">Optional English notice.</param>
    /// <param name="messageVi">Optional Vietnamese notice.</param>
    /// <returns>A task representing the send.</returns>
    public async ValueTask SendStateAsync(
        Player player,
        bool requested,
        string? actionResult = null,
        string? messageEn = null,
        string? messageVi = null)
    {
        var login = player.Account?.LoginName;
        if (string.IsNullOrWhiteSpace(login))
        {
            return;
        }

        var bagItems = CollectBagItems(player);
        var json = MarketStateWriter.WriteAccountState(this.GetEngine(), login, bagItems, DateTime.UtcNow, actionResult, messageEn, messageVi);
        await player.InvokeViewPlugInAsync<IHnmoMarketViewPlugIn>(p => p.ShowMarketAsync(json, requested)).ConfigureAwait(false);
    }

    /// <summary>Moves a bag item into escrow and lists it on the market.</summary>
    /// <param name="player">The seller.</param>
    /// <param name="slot">Inventory bag slot.</param>
    /// <param name="currency">Requested currency.</param>
    /// <param name="price">Asking price.</param>
    /// <returns>A task representing the listing.</returns>
    public ValueTask ListItemAsync(Player player, byte slot, MarketCurrency currency, int price)
        => player.RunPersistenceExclusiveAsync(() => this.ListItemLockedAsync(player, slot, currency, price));

    private async ValueTask ListItemLockedAsync(Player player, byte slot, MarketCurrency currency, int price)
    {
        var login = player.Account?.LoginName;
        var charName = player.SelectedCharacter?.Name;
        if (string.IsNullOrWhiteSpace(login) || string.IsNullOrWhiteSpace(charName) || player.Inventory is null)
        {
            return;
        }

        if (await this.RefuseWhileClosingAsync(player).ConfigureAwait(false))
        {
            return;
        }

        if (TestModeSpeedController.Default.HasUsedSpeedUp(login))
        {
            await this.NotifyAsync(player, "TestSpeedUp", "A test account can't trade on the Item Market after the speed-up was used on this server.", "Tài khoản thử không thể mua bán trên Chợ Vật Phẩm sau khi server này đã dùng tăng tốc.").ConfigureAwait(false);
            return;
        }

        if (!IsReadyForAccountFeatureAction(player))
        {
            await this.NotifyAsync(player, "BusyState", "Finish trading, NPC dialog, or duel before using Item Market.", "Vui lòng đóng giao dịch, NPC hoặc đấu trường trước khi dùng Chợ Vật Phẩm.").ConfigureAwait(false);
            return;
        }

        var engine = this.GetEngine();
        if (!await this.EnsureSafeZoneAsync(player, engine).ConfigureAwait(false))
        {
            return;
        }

        if (!await this.EnsureAccessAsync(player, engine, login).ConfigureAwait(false))
        {
            return;
        }

        var item = player.Inventory.GetItem(slot);
        if (item?.Definition is null || slot < InventoryConstants.EquippableSlotsCount || slot >= InventoryConstants.FirstStoreItemSlotIndex)
        {
            await this.NotifyAsync(player, "MissingItem", "Pick an item inside your bag (not equipped).", "Hãy chọn vật phẩm trong túi đồ.").ConfigureAwait(false);
            return;
        }

        if (item.IsBoundToOwner())
        {
            await this.NotifyAsync(
                player,
                "BoundGiftItem",
                "Bound gift items cannot be listed on the market.",
                "Vật phẩm quà tặng đã khóa không thể rao bán trên chợ.").ConfigureAwait(false);
            await this.SendStateAsync(player, true).ConfigureAwait(false);
            return;
        }

        if (AccountSafetyPlugIn.Get(player.GameContext) is { } safety && await safety.RefuseLockedItemAsync(player, item).ConfigureAwait(false))
        {
            await this.SendStateAsync(player, true).ConfigureAwait(false);
            return;
        }

        if (await Escrow.EscrowContractsPlugIn.RefuseCooldownItemAsync(player, item).ConfigureAwait(false))
        {
            await this.SendStateAsync(player, true).ConfigureAwait(false);
            return;
        }

        var fee = Math.Max(0, engine.Configuration.ListingZenFee);
        if (fee > 0 && player.Money < fee)
        {
            await this.NotifyAsync(player, "NotEnoughZen", $"Need {fee:N0} Zen listing fee.", $"Cần {fee:N0} Zen phí đăng bán.").ConfigureAwait(false);
            return;
        }

        // The real item leaves the bag into a storage of its own; the listing keeps that storage's id, so the buyer
        // gets this very item with all its details. Listing, fee and move are saved together; anything failing on
        // the way puts everything back.
        item.EnsureSerial(); // K4: the market trace follows this serial.
        var snapshot = SnapshotFromItem(item);
        var held = await HeldItems.HoldAsync(player, item).ConfigureAwait(false);
        if (held is null || held.Id == Guid.Empty)
        {
            await this.NotifyAsync(player, "ListFailed", "The item could not be listed; it stays in your bag.", "Không thể đăng bán; vật phẩm vẫn ở trong túi đồ.").ConfigureAwait(false);
            return;
        }

        MarketListing? listing = null;
        var feePaid = false;
        var saved = false;
        var keepOnUncertain = false;
        try
        {
            snapshot.StorageId = held.Id;
            snapshot.HeldByAccountId = player.Account is { } holder ? HNMO.Persistence.ObjectExtensions.GetId(holder) : Guid.Empty;
            snapshot.HeldByLogin = login;
            var listResult = engine.CreateListing(login, charName, snapshot, currency, price, DateTime.UtcNow, out listing);
            if (listResult != MarketListResult.Success || listing is null)
            {
                var (en, vi) = listResult switch
                {
                    MarketListResult.ItemBanned => ($"{snapshot.NameEn} is banned from listing on the market.", $"{snapshot.NameVi} nằm trong danh sách cấm rao bán."),
                    MarketListResult.CurrencyDisabled => ("That currency is disabled on this server.", "Loại tiền tệ này hiện bị tắt."),
                    MarketListResult.InvalidPrice => ("Enter a price greater than 0.", "Giá bán phải lớn hơn 0."),
                    MarketListResult.ListingLimitReached => ("You reached the maximum active market listings.", "Bạn đã đạt số lượng tin đăng tối đa."),
                    _ => ("Cannot list this item.", "Không thể đăng bán vật phẩm này."),
                };
                await this.NotifyAsync(player, listResult.ToString(), en, vi).ConfigureAwait(false);
                return;
            }

            if (fee > 0)
            {
                feePaid = player.TryRemoveMoney(fee);
                if (!feePaid)
                {
                    await this.NotifyAsync(player, "InsufficientFunds", $"Need {fee:N0} Zen listing fee.", $"Cần {fee:N0} Zen phí đăng bán.").ConfigureAwait(false);
                    return;
                }
            }

            // Default to fail-closed before calling SaveProgressAsync so any unknown-outcome exception keeps
            // the listing, held item, and listing fee intact instead of risking a duplicate item.
            keepOnUncertain = true;
            Exception? unknownOutcome = null;
            try
            {
                saved = await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (PersistenceConflictException ex)
            {
                player.Logger.LogWarning(ex, "Market: persistence conflict saving listing {ListingId}.", listing.Id);
                saved = false;
                keepOnUncertain = false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                unknownOutcome = ex;
            }

            if (!saved)
            {
                if (unknownOutcome is not null || player.SavesDisabled)
                {
                    player.Logger.LogError(unknownOutcome, "Market: save outcome lost for listing {ListingId} of {Login}; keeping listing and held item without rollback.", listing.Id, login);
                    await this.NotifyAsync(player, "ListingPending", "Could not confirm saving your listing; please relog to check its status.", "Chưa xác nhận được lưu tin đăng; vui lòng đăng nhập lại để kiểm tra trạng thái.").ConfigureAwait(false);
                    return;
                }

                keepOnUncertain = false;
                await this.NotifyAsync(player, "ListFailed", "The item could not be listed; it stays in your bag.", "Không thể đăng bán; vật phẩm vẫn ở trong túi đồ.").ConfigureAwait(false);
                return;
            }

            keepOnUncertain = false;
        }
        finally
        {
            if (!saved && !keepOnUncertain && !player.SavesDisabled)
            {
                if (listing is not null)
                {
                    engine.WithdrawListing(listing.Id);
                }

                await HeldItems.ReleaseAsync(player, held).ConfigureAwait(false);
                if (feePaid)
                {
                    player.TryAddMoney(fee);
                }
            }
        }

        if (feePaid)
        {
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"mkt-list-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.ItemMarket,
            Account = login,
            Character = charName,
            ItemSummary = snapshot.NameEn,
            ItemSerials = snapshot.Serial?.ToString("N") ?? string.Empty,
            ZenDelta = feePaid ? -fee : 0,
            Details = $"Listed market {listing!.Id} for {price:N0} {currency} (fee {fee:N0} Zen).",
        });

        await this.NotifyAsync(player, "Listed", $"Listed {snapshot.NameEn} for {price:N0} {currency}!", $"Đã đăng bán {snapshot.NameVi} với giá {price:N0} {currency}!").ConfigureAwait(false);
    }

    /// <summary>The market takes nothing new while it is being closed: no listing, no purchase, no access fee.</summary>
    private async ValueTask<bool> RefuseWhileClosingAsync(Player player)
    {
        if (!this.IsClosingForCurrentRealm)
        {
            return false;
        }

        await this.NotifyAsync(player, "Closing", "The Item Market is closed for new listings and purchases. You can still cancel your listings and collect what is yours.", "Chợ Vật Phẩm đã ngừng đăng bán và mua mới. Bạn vẫn hủy tin đăng và nhận lại đồ, tiền của mình được.").ConfigureAwait(false);
        return true;
    }

    /// <summary>Atomically claims and purchases an active market listing in-game.</summary>
    /// <param name="player">The buyer.</param>
    /// <param name="listingId">Listing identifier.</param>
    /// <returns>A task representing the purchase.</returns>
    public ValueTask BuyAsync(Player player, string listingId)
        => player.RunPersistenceExclusiveAsync(() => this.BuyLockedAsync(player, listingId));

    private async ValueTask BuyLockedAsync(Player player, string listingId)
    {
        var login = player.Account?.LoginName;
        if (string.IsNullOrWhiteSpace(login) || player.Account is null)
        {
            return;
        }

        if (await this.RefuseWhileClosingAsync(player).ConfigureAwait(false))
        {
            return;
        }

        if (TestModeSpeedController.Default.HasUsedSpeedUp(login))
        {
            await this.NotifyAsync(player, "TestSpeedUp", "A test account can't trade on the Item Market after the speed-up was used on this server.", "Tài khoản thử không thể mua bán trên Chợ Vật Phẩm sau khi server này đã dùng tăng tốc.").ConfigureAwait(false);
            return;
        }

        if (!IsReadyForAccountFeatureAction(player))
        {
            await this.NotifyAsync(player, "BusyState", "Finish trading, NPC dialog, or duel before using Item Market.", "Vui lòng đóng giao dịch, NPC hoặc đấu trường trước khi dùng Chợ Vật Phẩm.").ConfigureAwait(false);
            return;
        }

        var engine = this.GetEngine();
        if (!await this.EnsureSafeZoneAsync(player, engine).ConfigureAwait(false))
        {
            return;
        }

        if (!await this.EnsureAccessAsync(player, engine, login, seller: false).ConfigureAwait(false))
        {
            return;
        }

        var attemptId = Guid.NewGuid();
        MarketReconciler.BeginActiveAttempt(attemptId);
        try
        {
            var (claim, pending) = engine.TryClaimAndRecordPendingPurchase(attemptId, login, listingId, "game", DateTime.UtcNow);
            if (claim.Result != MarketClaimResult.Claimed || claim.Listing is null || pending is null)
            {
                var (en, vi) = claim.Result == MarketClaimResult.CannotBuyOwnListing
                    ? ("You cannot buy your own listing.", "Bạn không thể mua đồ của chính mình.")
                    : ("That listing was already sold or removed.", "Vật phẩm đã có người mua hoặc bị hủy.");
                await this.NotifyAsync(player, claim.Result.ToString(), en, vi).ConfigureAwait(false);
                return;
            }

            var listing = claim.Listing;
            var keepPendingForReconciliation = false;
            var finalized = false;
            try
            {
                // K3: an item bound while it was listed is not sold: checked before any payment. The listing is taken down and
                // the item goes back to the seller's claim list.
                if (await HeldItems.IsBoundNowAsync(player.PersistenceContext, listing.Item.StorageId, listing.Item.Serial).ConfigureAwait(false))
                {
                    engine.RestoreClaimedListing(listing);
                    engine.CancelListing(listing.SellerLogin, listing.Id, isAdmin: true, "bound", DateTime.UtcNow);
                    finalized = true;
                    player.Logger.LogWarning("Market: listing {ListingId} holds an item bound since it was listed; it is returned to {Seller}.", listing.Id, listing.SellerLogin);
                    await this.NotifyAsync(player, "ItemBound", "This item is bound now and can't be sold; it was returned to its seller.", "Vật phẩm này đã bị khóa nên không bán được; đã trả lại người bán.").ConfigureAwait(false);
                    return;
                }

                // Keep PendingPurchase until TryPayBuyerAsync explicitly proves nothing was paid (returns false).
                // On unknown-outcome exceptions, null returns, or post-debit failures, the listing must NOT be restored.
                keepPendingForReconciliation = true;
                var paidStatus = await this.TryPayBuyerAsync(player, listing.Currency, listing.Price, attemptId, pending.PaymentReference).ConfigureAwait(false);
                if (paidStatus is null)
                {
                    // Uncertain commit outcome: keep PendingPurchase so startup/tick reconciliation resolves it by DB proof.
                    await this.NotifyAsync(player, "PaymentPending", "Could not confirm payment outcome; it will reconcile automatically.", "Chưa xác nhận được giao dịch; hệ thống sẽ tự đối soát lại.").ConfigureAwait(false);
                    return;
                }

                if (paidStatus == false)
                {
                    keepPendingForReconciliation = false;
                    await this.NotifyAsync(player, "InsufficientFunds", $"Not enough {listing.Currency} ({listing.Price:N0} needed).", $"Không đủ {listing.Currency} (cần {listing.Price:N0}).").ConfigureAwait(false);
                    return;
                }

                // Payout seller coins immediately via MissionCoinGranter; on any failure, persist a durable retryable coin payout.
                if (listing.Currency != MarketCurrency.Zen && claim.NetAmount > 0)
                {
                    var coinType = listing.Currency switch
                    {
                        MarketCurrency.WCoinC => CashShopCoinType.WCoinC,
                        MarketCurrency.WCoinP => CashShopCoinType.WCoinP,
                        _ => CashShopCoinType.GoblinPoints,
                    };
                    Missions.CoinGrantResult grantResult;
                    string? grantError = null;
                    try
                    {
                        grantResult = await MissionCoinGranter.GrantOnceAsync(
                            player.GameContext,
                            new CoinGrant(listing.SellerLogin, coinType, claim.NetAmount, CashShopBalanceReceipt.Describe(CashShopBalanceReason.MarketSale), $"market:{listing.Id}"),
                            "HNMO Item Market").ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        grantResult = Missions.CoinGrantResult.Failed;
                        grantError = ex.Message;
                    }

                    if (grantResult is not (Missions.CoinGrantResult.Granted or Missions.CoinGrantResult.AlreadyGranted))
                    {
                        engine.RecordPendingCoinPayout(listing.Id, listing.SellerLogin, coinType, claim.NetAmount, DateTime.UtcNow, grantError ?? grantResult.ToString());
                        player.Logger.LogWarning("Market: immediate seller payout for {Seller} ({Amount} {Coin}, listing {ListingId}) returned {Result}; queued for automatic retry.", listing.SellerLogin, claim.NetAmount, coinType, listing.Id, grantResult);
                    }
                }

                // Try immediate bag delivery; fall back to the market's claim list if the bag is full or the delivery fails,
                // so the paid purchase is always recorded.
                bool deliveredDirectly;
                try
                {
                    deliveredDirectly = await GiveItemAsync(player, listing.Item, listing.Id).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    player.Logger.LogError(ex, "Market: listing {ListingId} bought, the item goes to the claim list.", listing.Id);
                    deliveredDirectly = false;
                }

                engine.FinalizePurchase(
                    login,
                    claim,
                    "game",
                    DateTime.UtcNow,
                    enqueueItemDelivery: !deliveredDirectly,
                    enqueueZenPayout: listing.Currency == MarketCurrency.Zen);
                finalized = true;

                ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                {
                    Id = $"mkt-buy-{Guid.NewGuid():N}",
                    TimestampUtc = DateTime.UtcNow,
                    Kind = ActivityKind.ItemMarket,
                    Account = login,
                    Character = player.SelectedCharacter?.Name ?? string.Empty,
                    PartnerAccount = listing.SellerLogin,
                    PartnerCharacter = listing.SellerCharacter,
                    ItemSummary = listing.Item.NameEn,
                    ItemSerials = listing.Item.Serial?.ToString("N") ?? string.Empty,
                    ZenDelta = listing.Currency == MarketCurrency.Zen ? -listing.Price : 0,
                    Details = $"Bought market {listing.Id} for {listing.Price:N0} {listing.Currency} (net {claim.NetAmount:N0}, fee {claim.FeeAmount:N0}).",
                });

                var enDone = deliveredDirectly
                    ? $"Bought {listing.Item.NameEn} for {listing.Price:N0} {listing.Currency}!"
                    : $"Bought {listing.Item.NameEn}! Bag was full; claim it in the Market window.";
                var viDone = deliveredDirectly
                    ? $"Đã mua {listing.Item.NameVi} giá {listing.Price:N0} {listing.Currency}!"
                    : $"Đã mua {listing.Item.NameVi}! Túi đồ đầy, hãy nhận ở mục Kho chợ.";
                await this.NotifyAsync(player, "Bought", enDone, viDone).ConfigureAwait(false);
            }
            finally
            {
                if (!finalized && !keepPendingForReconciliation)
                {
                    engine.RestoreClaimedListing(listing);
                }
            }
        }
        finally
        {
            MarketReconciler.EndActiveAttempt(attemptId);
        }
    }

    /// <summary>Cancels one of the seller's listings and places the item into escrow delivery.</summary>
    /// <param name="player">The seller.</param>
    /// <param name="listingId">Listing identifier.</param>
    /// <returns>A task representing cancellation.</returns>
    public async ValueTask CancelAsync(Player player, string listingId)
    {
        var login = player.Account?.LoginName;
        if (string.IsNullOrWhiteSpace(login))
        {
            return;
        }

        if (!IsReadyForAccountFeatureAction(player))
        {
            await this.NotifyAsync(player, "BusyState", "Finish trading, NPC dialog, or duel before using Item Market.", "Vui lòng đóng giao dịch, NPC hoặc đấu trường trước khi dùng Chợ Vật Phẩm.").ConfigureAwait(false);
            return;
        }

        var engine = this.GetEngine();
        if (!engine.CancelListing(login, listingId, isAdmin: false, "game", DateTime.UtcNow))
        {
            await this.NotifyAsync(player, "CancelFailed", "Listing not found or no longer active.", "Không tìm thấy tin đăng.").ConfigureAwait(false);
            return;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"mkt-can-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.ItemMarket,
            Account = login,
            Character = player.SelectedCharacter?.Name ?? string.Empty,
            Details = $"Cancelled market listing {listingId}.",
        });

        await this.ClaimAsync(player).ConfigureAwait(false);
    }

    /// <summary>Delivers pending escrowed items and pending Zen payouts to the online player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>A task representing delivery.</returns>
    public ValueTask ClaimAsync(Player player)
        => player.RunPersistenceExclusiveAsync(() => this.ClaimLockedAsync(player));

    private async ValueTask ClaimLockedAsync(Player player)
    {
        var login = player.Account?.LoginName;
        if (string.IsNullOrWhiteSpace(login) || !IsReadyForAccountFeatureAction(player, requireAlive: false))
        {
            return;
        }

        var engine = this.GetEngine();
        var deliveries = engine.PeekDeliveries(login);
        var itemsGiven = 0;
        var bagFull = false;
        foreach (var d in deliveries)
        {
            if (d.Item.StorageId != Guid.Empty)
            {
                // Recorded before the give: a held item found gone later was given by an earlier claim (N-d).
                engine.MarkGiveAttempt(d.Id, DateTime.UtcNow);
            }

            var result = await GiveItemResultAsync(player, d.Item, d.Id).ConfigureAwait(false);
            if (result == HeldItems.GiveResult.Given)
            {
                engine.CompleteDelivery(d.Id);
                itemsGiven++;
            }
            else if (result == HeldItems.GiveResult.Gone)
            {
                // The held item was given before (a claim ran twice, or a stop came before the delivery was taken out):
                // the delivery is done and doesn't block the others. With no earlier give recorded, it is an error.
                if (d.GiveAttemptedAtUtc is null)
                {
                    player.Logger.LogError("Market: the held item of delivery {DeliveryId} (storage {StorageId}) is gone and no earlier give of it was recorded; the delivery is closed.", d.Id, d.Item.StorageId);
                }
                else
                {
                    player.Logger.LogWarning("Market: the held item of delivery {DeliveryId} (storage {StorageId}) was given by an earlier claim.", d.Id, d.Item.StorageId);
                }

                engine.CompleteDelivery(d.Id);
            }
            else if (result == HeldItems.GiveResult.Bound)
            {
                // K3: the item was bound while held; the other deliveries go on.
                await this.HandleBoundDeliveryAsync(player, engine, d).ConfigureAwait(false);
            }
            else
            {
                bagFull = true;
                break;
            }
        }

        long zenGiven = 0;
        var claimId = PayoutClaims.Begin();
        try
        {
            foreach (var z in engine.PeekZenPayouts(login))
            {
                // SF-4 (round 9): after an unknown outcome no more is paid in this claim; the player is disconnected without
                // a save and the next claim, after a fresh login, settles it by the receipt.
                if (player.SavesDisabled)
                {
                    break;
                }

                // SF-A: a mark left by a claim which stopped is settled by the receipt first: written means it was paid.
                if (z.ClaimId.Length > 0 && !PayoutClaims.IsRunning(z.ClaimId))
                {
                    var receipt = await EscrowContractsPlugIn.HasAllReceiptsAsync(player, $"market:zen-payout:{z.Id}").ConfigureAwait(false);
                    if (receipt is null)
                    {
                        continue;
                    }

                    if (receipt == true)
                    {
                        engine.RecordStaleZenPaid(z.Id, z.ClaimId);
                        player.Logger.LogWarning("Market: payout {PayoutId} was paid by a claim which stopped before it ended (its receipt is written); it is closed.", z.Id);
                        continue;
                    }
                }

                // MF-C: marked before it is paid, so a buyer's claim meanwhile sees it as claimed; paid once by its receipt
                // (an admin release of a frozen payout keeps the id, so it can't pay twice). MF-D: the mark is lifted only
                // when it is certain nothing was paid; an unknown outcome or an error keeps it.
                if (!engine.BeginZenClaim(z.Id, claimId))
                {
                    continue;
                }

                var outcome = GiveOutcome.Unknown;
                try
                {
                    outcome = await EscrowContractsPlugIn.GiveGoodsOnceAsync(
                        player,
                        $"market:zen-payout:{z.Id}",
                        "market-zen-payout",
                        z.Id,
                        new GiftCodeOwedReward { Reference = z.Id, Zen = z.NetZen },
                        this.CommitForTests).ConfigureAwait(false);
                    if (outcome == GiveOutcome.Given)
                    {
                        zenGiven += z.NetZen;
                        if (this.AfterZenPaidForTests is { } afterPaid)
                        {
                            await afterPaid(z).ConfigureAwait(false);
                        }
                    }
                }
                finally
                {
                    engine.EndZenClaim(z.Id, claimId, outcome);
                }

                if (outcome == GiveOutcome.Unknown)
                {
                    break;
                }
            }
        }
        finally
        {
            PayoutClaims.End(claimId);
        }

        var en = bagFull
            ? $"Claimed {itemsGiven} item(s) and {zenGiven:N0} Zen; free more bag space for the rest."
            : $"Claimed {itemsGiven} item(s) and {zenGiven:N0} Zen from escrow.";
        var vi = bagFull
            ? $"Đã nhận {itemsGiven} vật phẩm và {zenGiven:N0} Zen; hãy dọn thêm túi đồ cho phần còn lại."
            : $"Đã nhận {itemsGiven} vật phẩm và {zenGiven:N0} Zen từ kho chợ.";
        await this.NotifyAsync(player, bagFull ? "BagFull" : "Claimed", en, vi).ConfigureAwait(false);
    }

    /// <summary>
    /// K3: a delivery whose held item is bound now (the item is still held: the give found it in its storage). A
    /// purchase is never undone automatically: nothing is refunded and the sale is frozen for an admin
    /// (<see cref="MarketEngine.ResolveBoundPurchase"/>). Any other delivery goes back to the account
    /// which held the item, or is set aside for an admin when none is recorded. Nothing here blocks the other deliveries
    /// or creates Zen or coins.
    /// </summary>
    /// <param name="player">The recipient.</param>
    /// <param name="engine">The engine.</param>
    /// <param name="delivery">The delivery.</param>
    /// <returns>A task.</returns>
    private async ValueTask HandleBoundDeliveryAsync(Player player, MarketEngine engine, MarketPendingDelivery delivery)
    {
        if (string.Equals(delivery.Reason, "Purchased", StringComparison.Ordinal))
        {
            var payment = engine.FindPurchasePayment(delivery);
            if (engine.ResolveBoundPurchase(delivery.Id, payment, DateTime.UtcNow) is not { } resolved)
            {
                return;
            }

            // Round 8: never undone automatically; frozen for an admin, whatever was found.
            player.Logger.LogError(
                "Market: delivery {DeliveryId} (listing {ListingId}) was paid ({Amount} {Currency}) by {Buyer} to {Seller} but its item is bound ({Reason}); nothing is refunded, the sale is frozen for an admin.",
                delivery.Id,
                payment?.ListingId,
                resolved.Amount,
                resolved.Currency,
                resolved.BuyerLogin,
                resolved.SellerLogin,
                resolved.ReasonCode);
            await this.NotifyAsync(
                player,
                "BoundFrozen",
                $"{delivery.Item.NameEn} is bound now and can't be given to you; the sale is held for an administrator, who will settle it.",
                $"{delivery.Item.NameVi} đã bị khóa nên không giao cho bạn được; giao dịch được giữ lại để quản trị viên xử lý.").ConfigureAwait(false);
            return;
        }

        var login = player.Account?.LoginName ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(delivery.Item.HeldByLogin) && !string.Equals(delivery.Item.HeldByLogin, login, StringComparison.OrdinalIgnoreCase))
        {
            engine.RedirectDelivery(delivery.Id, delivery.Item.HeldByLogin, "ReturnedBound");
            player.Logger.LogWarning("Market: delivery {DeliveryId} holds a bound item; it is returned to {Seller}.", delivery.Id, delivery.Item.HeldByLogin);
            return;
        }

        engine.SetAsideBoundDelivery(delivery.Id, "BoundNoHolder");
        player.Logger.LogError("Market: delivery {DeliveryId} holds a bound item and no account to return it to; it is set aside for an admin (market page).", delivery.Id);
    }

    /// <summary>Pays one of the market's one-off access fees for the player's account.</summary>
    /// <param name="player">The player.</param>
    /// <param name="seller"><c>true</c> for the seller access (selling and buying), <c>false</c> for buying only.</param>
    /// <returns>A task representing the payment.</returns>
    public ValueTask PayAccessAsync(Player player, bool seller = true)
        => player.RunPersistenceExclusiveAsync(() => this.PayAccessLockedAsync(player, seller));

    private async ValueTask PayAccessLockedAsync(Player player, bool seller = true)
    {
        if (player.Account is not { LoginName: { Length: > 0 } login } account)
        {
            return;
        }

        if (await this.RefuseWhileClosingAsync(player).ConfigureAwait(false))
        {
            return;
        }

        var engine = this.GetEngine();
        var cfg = engine.Configuration;
        if (seller ? engine.HasAccess(login) : engine.HasBuyerAccess(login))
        {
            await this.NotifyAsync(player, "AccessPaid", seller ? "Your account can already sell on this market." : "Your account can already buy on this market.", seller ? "Tài khoản của bạn đã được bán ở chợ này." : "Tài khoản của bạn đã được mua ở chợ này.").ConfigureAwait(false);
            return;
        }

        var fee = seller ? cfg.AccessFee : cfg.BuyerAccessFee;
        await this._accessGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (seller ? engine.HasAccess(login) : engine.HasBuyerAccess(login))
            {
                await this.NotifyAsync(player, "AccessPaid", seller ? "Your account can already sell on this market." : "Your account can already buy on this market.", seller ? "Tài khoản của bạn đã được bán ở chợ này." : "Tài khoản của bạn đã được mua ở chợ này.").ConfigureAwait(false);
                return;
            }

            if (player.SavesDisabled)
            {
                await this.NotifyAsync(player, "AccessPending", "Could not confirm your previous save; please relog before purchasing access.", "Chưa xác nhận được lần lưu trước; vui lòng đăng nhập lại trước khi mở quyền.").ConfigureAwait(false);
                return;
            }

            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
            var balance = account.GetCashShopCoins(cfg.AccessFeeCoinType);
            if (!account.TrySubtractCashShopCoins(cfg.AccessFeeCoinType, fee))
            {
                await this.NotifyAsync(player, "AccessNotEnough", $"This costs {fee:N0} {cfg.AccessFeeCoinType}; you have {balance:N0}.", $"Cần {fee:N0} {cfg.AccessFeeCoinType}; bạn có {balance:N0}.").ConfigureAwait(false);
                return;
            }

            var receipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, cfg.AccessFeeCoinType, -fee, CashShopBalanceReason.MarketAccess);
            bool saved;
            try
            {
                saved = await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (PersistenceConflictException ex)
            {
                player.Logger.LogWarning(ex, "Market: persistence conflict saving access fee payment for {Login}.", login);
                saved = false;
            }

            if (!saved)
            {
                if (player.SavesDisabled)
                {
                    await this.NotifyAsync(player, "AccessPending", "Could not confirm payment outcome; please relog to check.", "Chưa xác nhận được giao dịch; vui lòng đăng nhập lại để kiểm tra.").ConfigureAwait(false);
                    return;
                }

                // Nothing is bought when the payment couldn't be saved: only the exact debited fee goes back (or is queued if full).
                if (!CashShopCoinExtensions.TryRestoreOrQueueCashShopCoins(
                        player.PersistenceContext,
                        account,
                        cfg.AccessFeeCoinType,
                        fee,
                        CashShopBalanceReason.MarketAccess,
                        "HNMO Item Market",
                        "market-access-refund",
                        logger: player.Logger))
                {
                    player.Logger.LogError("Market: couldn't restore {Amount} {CoinType} directly to {Login}; queued as a pending grant.", fee, cfg.AccessFeeCoinType, login);
                }
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
                await this.NotifyAsync(player, "AccessFailed", "The payment couldn't be saved; no coins were taken. Please try again.", "Không lưu được giao dịch, chưa trừ xu. Vui lòng thử lại.").ConfigureAwait(false);
                return;
            }

            engine.GrantAccess(login, seller);
        }
        finally
        {
            this._accessGate.Release();
        }

        var (en, vi) = seller
            ? ($"Selling unlocked on this market ({fee:N0} {cfg.AccessFeeCoinType}); you can buy too. Every sale pays a {cfg.FeePercent:0.#}% tax.", $"Đã mở quyền bán ở chợ này ({fee:N0} {cfg.AccessFeeCoinType}); bạn cũng mua được. Mỗi lần bán đóng thuế {cfg.FeePercent:0.#}%.")
            : ($"Buying unlocked on this market ({fee:N0} {cfg.AccessFeeCoinType}).", $"Đã mở quyền mua ở chợ này ({fee:N0} {cfg.AccessFeeCoinType}).");
        await this.NotifyAsync(player, "AccessPaid", en, vi).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    /// <summary>
    /// Gives the item of a listing or delivery: the real held item when the market keeps one, otherwise (listings made
    /// before) an item made from the record. Returns whether it's in the bag now (a held item is saved there at once).
    /// </summary>
    private static async ValueTask<bool> GiveItemAsync(Player player, MarketItemSnapshot item, string reference)
    {
        var result = await GiveItemResultAsync(player, item, reference).ConfigureAwait(false);
        if (result == HeldItems.GiveResult.Gone)
        {
            player.Logger.LogWarning("Market: the held item of {Reference} (storage {StorageId}) was not found; it was given before.", reference, item.StorageId);
        }

        return result == HeldItems.GiveResult.Given;
    }

    private static async ValueTask<HeldItems.GiveResult> GiveItemResultAsync(Player player, MarketItemSnapshot item, string reference)
    {
        if (item.StorageId == Guid.Empty)
        {
            return await GiftCodeRewards.GiveGoodsAsync(player, ToOwedReward(item)).ConfigureAwait(false) ? HeldItems.GiveResult.Given : HeldItems.GiveResult.NoRoom;
        }

        return await HeldItems.GiveAsync(player, item.StorageId, item.HeldByAccountId).ConfigureAwait(false);
    }

    private static GiftCodeOwedReward ToOwedReward(MarketItemSnapshot s) => new()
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

    private static List<(byte Slot, MarketItemSnapshot Item)> CollectBagItems(Player player)
    {
        var list = new List<(byte, MarketItemSnapshot)>();
        if (player.Inventory is null)
        {
            return list;
        }

        foreach (var item in player.Inventory.Items)
        {
            if (item.ItemSlot < InventoryConstants.EquippableSlotsCount || item.ItemSlot >= InventoryConstants.FirstStoreItemSlotIndex || item.Definition is null)
            {
                continue;
            }

            list.Add((item.ItemSlot, SnapshotFromItem(item)));
        }

        return list.OrderBy(x => x.Item1).ToList();
    }

    private async ValueTask<bool?> TryPayBuyerAsync(Player player, MarketCurrency currency, int price, Guid attemptId, string paymentReference)
    {
        if (currency == MarketCurrency.Zen)
        {
            if (player.SavesDisabled || !player.TryRemoveMoney(price))
            {
                return false;
            }

            var accountId = player.Account is { } acc ? HNMO.Persistence.ObjectExtensions.GetId(acc) : Guid.Empty;
            var payload = $"market-buy-zen|{attemptId:N}|{price}";
            var request = new HNMO.Persistence.AssetOperationRequest(
                attemptId,
                accountId,
                "market-buy-zen",
                AssetOperationCommitter.PayloadHash(payload),
                "game",
                payload,
                []);
            var status = this.CommitForTests is not null
                ? await this.CommitForTests(player, request).ConfigureAwait(false)
                : await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
            if (status is HNMO.Persistence.AssetCommitStatus.Committed or HNMO.Persistence.AssetCommitStatus.AlreadyCommitted)
            {
                return true;
            }

            if (status is null)
            {
                if (this.CommitForTests is not null)
                {
                    AssetOperationCommitter.MarkOutcomeLost(player, request);
                }

                return null;
            }

            player.TryAddMoney(price);
            return false;
        }

        var account = player.Account;
        if (account is null || player.SavesDisabled)
        {
            return false;
        }

        await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
        var coinType = currency switch
        {
            MarketCurrency.WCoinC => CashShopCoinType.WCoinC,
            MarketCurrency.WCoinP => CashShopCoinType.WCoinP,
            _ => CashShopCoinType.GoblinPoints,
        };
        if (!account.TrySubtractCashShopCoins(coinType, price))
        {
            return false;
        }

        var receipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, coinType, -price, CashShopBalanceReason.MarketPurchase);
        if (receipt is not null && !string.IsNullOrWhiteSpace(paymentReference))
        {
            receipt.Reference = paymentReference;
        }

        bool saved;
        try
        {
            saved = await player.SaveProgressAsync().ConfigureAwait(false);
        }
        catch (PersistenceConflictException ex)
        {
            player.Logger.LogWarning(ex, "Market: persistence conflict saving coin payment for {Login}.", account.LoginName);
            saved = false;
        }

        if (!saved)
        {
            if (player.SavesDisabled)
            {
                // Uncertain coordinated coin commit: leave PendingPurchase for DB-proof reconciliation.
                return null;
            }

            // Roll back ONLY the exact debited price (or queue as a pending grant if full).
            if (!CashShopCoinExtensions.TryRestoreOrQueueCashShopCoins(
                    player.PersistenceContext,
                    account,
                    coinType,
                    price,
                    CashShopBalanceReason.MarketPurchase,
                    "HNMO Item Market",
                    "market-purchase-refund",
                    logger: player.Logger))
            {
                player.Logger.LogError("Market: couldn't restore {Amount} {CoinType} directly to {Player}; queued as a pending grant.", price, coinType, player);
            }
            await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
            return false;
        }

        return true;
    }

    private async ValueTask<bool> EnsureAccessAsync(Player player, MarketEngine engine, string login, bool seller = true)
    {
        if (seller ? engine.HasAccess(login) : engine.HasBuyerAccess(login))
        {
            return true;
        }

        var cfg = engine.Configuration;
        var (en, vi) = seller
            ? ($"Unlock selling first: a one-off {cfg.AccessFee:N0} {cfg.AccessFeeCoinType} for your account on this season's market.", $"Hãy mở quyền bán trước: phí một lần {cfg.AccessFee:N0} {cfg.AccessFeeCoinType} cho tài khoản ở chợ season này.")
            : ($"Unlock buying first: a one-off {cfg.BuyerAccessFee:N0} {cfg.AccessFeeCoinType} for your account on this season's market.", $"Hãy mở quyền mua trước: phí một lần {cfg.BuyerAccessFee:N0} {cfg.AccessFeeCoinType} cho tài khoản ở chợ season này.");
        await this.NotifyAsync(player, "AccessRequired", en, vi).ConfigureAwait(false);
        return false;
    }

    private async ValueTask<bool> EnsureSafeZoneAsync(Player player, MarketEngine engine)
    {
        if (!engine.Configuration.SafeZoneOnly || player.CurrentMap is null)
        {
            return true;
        }

        if (player.CurrentMap.Terrain.SafezoneMap[player.Position.X, player.Position.Y])
        {
            return true;
        }

        await this.NotifyAsync(player, "NotInSafeZone", "Enter a town safe zone to list or buy market items.", "Hãy vào vùng an toàn trong thành để đăng/mua đồ trên chợ.").ConfigureAwait(false);
        return false;
    }

    private async ValueTask NotifyAsync(Player player, string code, string en, string vi)
    {
        var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(isVi ? vi : en, MessageType.BlueNormal)).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: true, actionResult: code, messageEn: en, messageVi: vi).ConfigureAwait(false);
    }
}
