// <copyright file="CashShopActions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.CashShop;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// The actions of a player in the cash shop.
/// </summary>
public class CashShopActions
{
    /// <summary>
    /// The storage items which a player used, by player. Their removal may not be saved yet, so they
    /// would still be loaded from the database.
    /// </summary>
    private static readonly ConditionalWeakTable<Player, HashSet<Guid>> UsedStorageItems = new();

    /// <summary>
    /// The prices which the game of a player shows, by player. The message handlers have separate instances of
    /// this class, so it's shared by all of them.
    /// </summary>
    private static readonly ConditionalWeakTable<Player, CashShopPriceState> PriceStates = new();

    /// <summary>
    /// Gets or sets the UTC clock used for timed sale checks. Override only in tests.
    /// </summary>
    public static Func<DateTime> UtcNow { get; set; } = static () => DateTime.UtcNow;

    /// <summary>
    /// The result of a purchase, which is either a buy or a gift.
    /// </summary>
    private enum PurchaseResult
    {
        Success,
        NotEnoughCoins,
        NotForSale,
        NotGiftable,
        PackageNotFound,
        InvalidPriceOption,
        WrongCoinType,
        StorageFull,
        RefusedByPlugIn,
        SaveFailed,
        HigherPriceThanShown,
        SaleNotStarted,
        SaleEnded,
    }

    /// <summary>
    /// Opens the cash shop, if the player is allowed to.
    /// </summary>
    /// <remarks>
    /// Like the client, which only allows to open it when standing in a safezone,
    /// the cash shop can't be opened outside of a safezone, while trading or while
    /// talking to a npc.
    /// </remarks>
    /// <param name="player">The player.</param>
    public async ValueTask OpenAsync(Player player)
    {
        if (await PlugIns.Arena.ArenaRules.RefuseAsync(player, PlugIns.Arena.ArenaRules.Action.CashShop).ConfigureAwait(false))
        {
            return;
        }

        var isAllowed = IsAllowedToUse(player);
        if (isAllowed && player.GameContext.Configuration.CashShopConfiguration is { } configuration)
        {
            PriceStates.GetValue(player, _ => new CashShopPriceState(configuration)).Open(configuration);
            await SendPricesAsync(player, configuration).ConfigureAwait(false);
        }

        player.IsCashShopOpen = isAllowed;
        await player.InvokeViewPlugInAsync<ICashShopViewPlugIn>(p => p.ShowOpenResultAsync(isAllowed)).ConfigureAwait(false);
    }

    /// <summary>
    /// Determines whether players can open the cash shop in this realm at all, wherever they stand.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><c>true</c>, if the cash shop is switched on and has a catalogue, and this isn't the Arena.</returns>
    public static bool IsAvailableInRealm(IGameContext gameContext)
        => !PlugIns.Arena.ArenaRules.Active
           && gameContext.Configuration.CashShopConfiguration is not null
           && CashShopFeaturePlugIn.GetSettings(gameContext) is not null;

    /// <summary>
    /// Forgets which prices the game shows. When a character enters the world, the game loads its script again.
    /// </summary>
    /// <param name="player">The player.</param>
    public static void ResetPrices(Player player) => PriceStates.Remove(player);

    /// <summary>
    /// The game confirms that it shows a list of prices. From now on, a purchase is made for these prices.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="listNumber">The number of the list, see <see cref="IShowCashShopPricesPlugIn.ShowPricesAsync"/>.</param>
    public void ConfirmPrices(Player player, uint listNumber)
    {
        if (PriceStates.TryGetValue(player, out var state))
        {
            state.Confirm(listNumber);
        }
    }

    /// <summary>
    /// Closes the cash shop.
    /// </summary>
    /// <param name="player">The player.</param>
    public void Close(Player player)
    {
        player.IsCashShopOpen = false;
    }

    /// <summary>
    /// Shows the available cash shop points of the account.
    /// </summary>
    /// <param name="player">The player.</param>
    public async ValueTask ShowPointsAsync(Player player)
    {
        if (!IsOpenAndAllowed(player) || player.Account is not { } account)
        {
            return;
        }

        // The client requests the points whenever the cash shop is opened, so new grants show up then.
        await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<ICashShopViewPlugIn>(p => p.ShowPointsAsync(account)).ConfigureAwait(false);
    }

    /// <summary>
    /// Buys a package of the cash shop and adds its products to the storage of the account.
    /// </summary>
    /// <remarks>
    /// Only packages whose products <see cref="CashShopProductDelivery.CanDeliver">can be delivered</see> can be bought.
    /// A package which was changed after the player opened the cash shop can't be bought until it's opened again.
    /// </remarks>
    /// <param name="player">The player.</param>
    /// <param name="packageSequence">The package sequence number of the script.</param>
    /// <param name="priceSequence">The price sequence number of the chosen price option; 0, if the package has only one.</param>
    /// <param name="coinType">The coin type with which the player wants to pay; <c>null</c>, if the client sent an unknown one.</param>
    /// <param name="shownItemCode">The code of the item which the client showed; <c>null</c>, if it's not known.</param>
    public async ValueTask BuyAsync(Player player, int packageSequence, int priceSequence, CashShopCoinType? coinType, int? shownItemCode = null)
    {
        if (await PlugIns.Arena.ArenaRules.RefuseAsync(player, PlugIns.Arena.ArenaRules.Action.CashShop).ConfigureAwait(false))
        {
            return;
        }

        if (!IsOpenAndAllowed(player)
            || player.Account is not { } account
            || player.GameContext.Configuration.CashShopConfiguration is not { } configuration)
        {
            if (IsAvailableInRealm(player.GameContext))
            {
                await player.InvokeViewPlugInAsync<ICashShopViewPlugIn>(p => p.ShowBuyResultAsync(CashShopBuyResult.NotForSale)).ConfigureAwait(false);
            }

            return;
        }

        var purchaseResult = await PurchaseAsync(player, account, configuration, packageSequence, priceSequence, coinType, shownItemCode, account.GetId(), null, null).ConfigureAwait(false);
        await ExplainRefusalAsync(player, configuration, packageSequence, priceSequence, purchaseResult).ConfigureAwait(false);
        var result = purchaseResult switch
        {
            PurchaseResult.Success => CashShopBuyResult.Success,
            PurchaseResult.NotEnoughCoins => CashShopBuyResult.NotEnoughCoins,
            PurchaseResult.NotForSale or PurchaseResult.HigherPriceThanShown or PurchaseResult.SaleNotStarted or PurchaseResult.SaleEnded => CashShopBuyResult.NotForSale,
            PurchaseResult.PackageNotFound => CashShopBuyResult.PackageNotFound,
            PurchaseResult.InvalidPriceOption => CashShopBuyResult.InvalidPriceOption,
            PurchaseResult.WrongCoinType => CashShopBuyResult.WrongCoinType,
            PurchaseResult.StorageFull => CashShopBuyResult.StorageFull,
            PurchaseResult.RefusedByPlugIn => CashShopBuyResult.RefusedByPlugIn,
            _ => CashShopBuyResult.SaveFailed,
        };

        if (result == CashShopBuyResult.Success)
        {
            player.Logger.LogInformation("Player {player} bought the cash shop package {packageSequence} with the price option {priceSequence}.", player, packageSequence, priceSequence);
        }

        await player.InvokeViewPlugInAsync<ICashShopViewPlugIn>(p => p.ShowBuyResultAsync(result)).ConfigureAwait(false);
    }

    /// <summary>
    /// Buys a package of the cash shop as gift and adds its products to the gift storage of the account
    /// of the recipient.
    /// </summary>
    /// <remarks>
    /// The recipient may be offline or online on any game server, because the storage is loaded
    /// from the database whenever it's shown.
    /// </remarks>
    /// <param name="player">The player.</param>
    /// <param name="packageSequence">The package sequence number of the script.</param>
    /// <param name="priceSequence">The price sequence number of the chosen price option; 0, if the package has only one.</param>
    /// <param name="coinType">The coin type with which the player wants to pay; <c>null</c>, if the client sent an unknown one.</param>
    /// <param name="recipientName">The name of the character which receives the gift.</param>
    /// <param name="message">The message of the gift.</param>
    /// <param name="shownItemCode">The code of the item which the client showed; <c>null</c>, if it's not known.</param>
    public async ValueTask GiftAsync(Player player, int packageSequence, int priceSequence, CashShopCoinType? coinType, string recipientName, string message, int? shownItemCode = null)
    {
        if (await PlugIns.Arena.ArenaRules.RefuseAsync(player, PlugIns.Arena.ArenaRules.Action.CashShop).ConfigureAwait(false))
        {
            return;
        }

        if (!IsOpenAndAllowed(player)
            || player.Account is not { } account
            || player.SelectedCharacter is not { } character
            || player.GameContext.Configuration.CashShopConfiguration is not { } configuration
            || CashShopFeaturePlugIn.GetSettings(player.GameContext) is not { } settings)
        {
            if (IsAvailableInRealm(player.GameContext))
            {
                await player.InvokeViewPlugInAsync<ICashShopViewPlugIn>(p => p.ShowGiftResultAsync(CashShopGiftResult.NotForSale)).ConfigureAwait(false);
            }

            return;
        }

        var recipientAccountId = string.IsNullOrWhiteSpace(recipientName)
            ? null
            : await player.RunPersistenceExclusiveAsync(
                    () => player.PersistenceContext.GetAccountIdByCharacterNameAsync(recipientName))
                .ConfigureAwait(false);
        CashShopGiftResult result;
        if (recipientAccountId is { } receiver && receiver != account.GetId() && await IsGiftFromSpeedUpAsync(player, recipientName).ConfigureAwait(false))
        {
            await TestModeGameSpeed.ShowExchangeRefusedAsync(player).ConfigureAwait(false);
            result = CashShopGiftResult.NotGiftable;
        }
        else if (!settings.IsGiftingEnabled)
        {
            result = CashShopGiftResult.NotGiftable;
        }
        else if (recipientAccountId is not { } accountId)
        {
            result = CashShopGiftResult.RecipientNotFound;
        }
        else if (!settings.CanGiftToOwnAccount && accountId == account.GetId())
        {
            result = CashShopGiftResult.RecipientIsOwnAccount;
        }
        else
        {
            var purchaseResult = await PurchaseAsync(player, account, configuration, packageSequence, priceSequence, coinType, shownItemCode, accountId, recipientName, item =>
            {
                item.IsGift = true;
                item.GiftSenderName = character.Name;
                item.GiftMessage = message;
            }).ConfigureAwait(false);
            await ExplainRefusalAsync(player, configuration, packageSequence, priceSequence, purchaseResult).ConfigureAwait(false);
            result = purchaseResult switch
            {
                PurchaseResult.Success => CashShopGiftResult.Success,
                PurchaseResult.NotEnoughCoins => CashShopGiftResult.NotEnoughCoins,
                PurchaseResult.NotForSale or PurchaseResult.HigherPriceThanShown or PurchaseResult.SaleNotStarted or PurchaseResult.SaleEnded => CashShopGiftResult.NotForSale,
                PurchaseResult.NotGiftable => CashShopGiftResult.NotGiftable,
                PurchaseResult.PackageNotFound => CashShopGiftResult.PackageNotFound,
                PurchaseResult.InvalidPriceOption => CashShopGiftResult.InvalidPriceOption,
                PurchaseResult.WrongCoinType => CashShopGiftResult.WrongCoinType,
                PurchaseResult.StorageFull => CashShopGiftResult.RecipientStorageFull,
                PurchaseResult.RefusedByPlugIn => CashShopGiftResult.RefusedByPlugIn,
                _ => CashShopGiftResult.SaveFailed,
            };
        }

        if (result == CashShopGiftResult.Success)
        {
            player.Logger.LogInformation("Player {player} sent the cash shop package {packageSequence} with the price option {priceSequence} as gift to {recipient}.", player, packageSequence, priceSequence, recipientName);
        }

        await player.InvokeViewPlugInAsync<ICashShopViewPlugIn>(p => p.ShowGiftResultAsync(result)).ConfigureAwait(false);
    }

    /// <summary>
    /// Uses an item of the cash shop storage, which delivers its product, see <see cref="CashShopProductDelivery"/>.
    /// Most products are items which are added to the inventory.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="storageIndex">The index of the item in the storage of the account, see <see cref="ICashShopViewPlugIn.ShowStorageAsync"/>.</param>
    /// <param name="priceSequence">The price sequence number of the item, to verify that the index still refers to it.</param>
    public async ValueTask UseStorageItemAsync(Player player, int storageIndex, int priceSequence)
    {
        if (await PlugIns.Arena.ArenaRules.RefuseAsync(player, PlugIns.Arena.ArenaRules.Action.CashShop).ConfigureAwait(false))
        {
            return;
        }

        if (!IsOpenAndAllowed(player)
            || player.Account is not { } account
            || player.GameContext.Configuration.CashShopConfiguration is null)
        {
            return;
        }

        ICashShopProductDeliveryPlugIn? delivery = null;
        CashShopProduct? deliveredProduct = null;
        var result = await player.RunPersistenceExclusiveAsync(async () =>
        {
            var storageItems = await GetStorageItemsAsync(player, account).ConfigureAwait(false);
            if (storageIndex < 0
                || storageIndex >= storageItems.Count
                || storageItems[storageIndex] is not { } storageItem
                || storageItem.PriceSequence != priceSequence)
            {
                return CashShopUseResult.ItemNotFound;
            }

            var product = CashShopBoughtProduct.GetProduct(storageItem, player.GameContext.Configuration);
            delivery = product is null ? null : CashShopProductDelivery.GetDelivery(player.GameContext, product);
            if (delivery is null)
            {
                return CashShopUseResult.CannotUse;
            }

            var deliveryResult = await delivery.DeliverAsync(player, product!).ConfigureAwait(false);
            if (deliveryResult != CashShopUseResult.Success)
            {
                return deliveryResult;
            }

            deliveredProduct = product;
            await player.PersistenceContext.DeleteAsync(storageItem).ConfigureAwait(false);
            UsedStorageItems.GetOrCreateValue(player).Add(storageItem.GetId());

            // The delivered product and the removal of the storage item are committed together. If this save fails,
            // they stay in the context of the player and are committed by the next save. Until then, the storage
            // item is still loaded from the database, so it's skipped as used.
            try
            {
                await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "Couldn't save after player {player} used a cash shop storage item; it's saved with the next save.", player);
            }

            return CashShopUseResult.Success;
        }).ConfigureAwait(false);

        if (delivery is not null && deliveredProduct is not null)
        {
            await delivery.DeliveredAsync(player, deliveredProduct).ConfigureAwait(false);
            player.Logger.LogInformation("Player {player} used the cash shop storage item with the price option {priceSequence}.", player, priceSequence);
            ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
            {
                Id = $"cs-use-{Guid.NewGuid():N}",
                TimestampUtc = DateTime.UtcNow,
                Kind = ActivityKind.Consume,
                Account = player.Account?.LoginName ?? string.Empty,
                Character = player.SelectedCharacter?.Name ?? string.Empty,
                ItemSummary = $"CashShop storage item (product #{deliveredProduct.ProductSequence}, qty {deliveredProduct.Quantity})",
                Details = $"Used CashShop storage item (priceSequence={priceSequence}).",
            });
        }

        await player.InvokeViewPlugInAsync<ICashShopViewPlugIn>(p => p.ShowUseResultAsync(result)).ConfigureAwait(false);
    }

    /// <summary>
    /// Shows a page of the cash shop storage.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="pageNumber">The one-based number of the requested page.</param>
    /// <param name="isGiftStorage">If set to <c>true</c>, the gift storage is requested.</param>
    public async ValueTask ShowStorageAsync(Player player, int pageNumber, bool isGiftStorage)
    {
        if (!IsOpenAndAllowed(player) || player.Account is not { } account)
        {
            return;
        }

        var items = await player.RunPersistenceExclusiveAsync(
                () => GetStorageItemsAsync(player, account))
            .ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<ICashShopViewPlugIn>(p => p.ShowStorageAsync(items, pageNumber, isGiftStorage)).ConfigureAwait(false);
    }

    /// <summary>Whether a test account which used the test speed-up (i230) wants to give something to a real account.</summary>
    private static async ValueTask<bool> IsGiftFromSpeedUpAsync(Player sender, string recipientName)
    {
        if (!TestModeSpeedController.Default.HasUsedSpeedUp(sender.Account?.LoginName))
        {
            return false;
        }

        // An own context: the account of another player must not be saved with the sender's.
        using var context = sender.GameContext.PersistenceContextProvider.CreateNewPlayerContext(sender.GameContext.Configuration);
        var recipient = await context.GetAccountByCharacterNameAsync(recipientName).ConfigureAwait(false);
        return !TestModeSpeedController.Default.IsEligibleTestAccount(recipient?.LoginName);
    }

    /// <summary>
    /// Buys a package: takes its price from the coins of the account and creates the storage items of its products.
    /// </summary>
    private static async ValueTask<PurchaseResult> PurchaseAsync(Player player, Account account, CashShopConfiguration configuration, int packageSequence, int priceSequence, CashShopCoinType? coinType, int? shownItemCode, Guid storageAccountId, string? giftRecipientName, Action<CashShopStorageItem>? initializeGift)
    {
        CashShopPackage? boughtPackage = null;
        IReadOnlyCollection<CashShopProduct> boughtProducts = [];
        var paidPrice = 0;
        var result = await player.RunPersistenceExclusiveAsync(async () =>
        {
            var packages = configuration.Packages.Where(p => p.PackageSequence == packageSequence).Take(2).ToList();
            if (packages.Count == 0)
            {
                return PurchaseResult.PackageNotFound;
            }

            if (packages.Count > 1)
            {
                player.Logger.LogWarning("Cash shop: the number {packageSequence} belongs to several packages, so none of them can be bought.", packageSequence);
                return PurchaseResult.NotForSale;
            }

            var package = packages[0];
            if (coinType != package.CoinType)
            {
                return PurchaseResult.WrongCoinType;
            }

            if (!TryGetProducts(package, priceSequence, out var products, out var price) || price < 0)
            {
                return PurchaseResult.InvalidPriceOption;
            }

            if (!package.IsForSale || products.Any(product => !CashShopProductDelivery.CanDeliver(player.GameContext, product)))
            {
                return PurchaseResult.NotForSale;
            }

            if (GetSaleWindowRefusal(package, UtcNow()) is { } windowRefusal)
            {
                return windowRefusal;
            }

            if (!IsShownItem(package, products, shownItemCode))
            {
                player.Logger.LogWarning("Cash shop: the client of {player} showed another item than the package {packageSequence} contains, so it can't be bought.", player, packageSequence);
                return PurchaseResult.NotForSale;
            }

            if (initializeGift is not null && !package.IsGiftable)
            {
                return PurchaseResult.NotGiftable;
            }

            if (CashShopFeaturePlugIn.GetSettings(player.GameContext) is { MaximumStorageItems: > 0 } settings)
            {
                var storedItems = await player.PersistenceContext.GetCashShopStorageItemsAsync(storageAccountId).ConfigureAwait(false);
                if (storedItems.Count + products.Count > settings.MaximumStorageItems)
                {
                    return PurchaseResult.StorageFull;
                }
            }

            if (player.GameContext.PlugInManager.GetPlugInPoint<ICashShopPackageBuyingPlugIn>() is { } buyingPlugIns)
            {
                var eventArgs = new CancelEventArgs();
                await buyingPlugIns.PackageBuyingAsync(player, package, products, giftRecipientName, eventArgs).ConfigureAwait(false);
                if (eventArgs.Cancel)
                {
                    return PurchaseResult.RefusedByPlugIn;
                }
            }

            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);

            // The price and the products are read again, because they may have changed during the calls above.
            // Nothing is awaited between this check and the save.
            if (GetSaleWindowRefusal(package, UtcNow()) is { } lateWindowRefusal)
            {
                return lateWindowRefusal;
            }

            if (!package.IsForSale
                || (initializeGift is not null && !package.IsGiftable)
                || !configuration.Packages.Contains(package)
                || !PriceStates.TryGetValue(player, out var priceState)
                || !priceState.IsUnchanged(package)
                || !TryGetProducts(package, priceSequence, out products, out price))
            {
                player.Logger.LogInformation("Cash shop: the package {packageSequence} was changed after {player} opened the shop, so the purchase is refused.", packageSequence, player);
                return PurchaseResult.NotForSale;
            }

            if (!priceState.ShowsServerPrices
                && CashShopScriptPrices.TryGet(configuration, packageSequence, priceSequence, out var scriptPrice)
                && price > scriptPrice)
            {
                player.Logger.LogInformation("Cash shop: the game of {player} shows {scriptPrice} for the package {packageSequence}, but it costs {price}, so the purchase is refused.", player, scriptPrice, packageSequence, price);
                return PurchaseResult.HigherPriceThanShown;
            }

            var paidCoinType = package.CoinType;
            if (!account.TrySubtractCashShopCoins(paidCoinType, price))
            {
                return PurchaseResult.NotEnoughCoins;
            }

            var storageItems = new List<CashShopStorageItem>(products.Count);
            foreach (var product in products)
            {
                var storageItem = player.PersistenceContext.CreateNew<CashShopStorageItem>();
                storageItem.AccountId = storageAccountId;
                initializeGift?.Invoke(storageItem);
                storageItem.ProductSequence = product.ProductSequence;
                storageItem.PriceSequence = product.PriceSequence;
                storageItem.AddedAt = DateTime.UtcNow;
                CashShopBoughtProduct.Attach(storageItem, product);
                storageItems.Add(storageItem);
            }

            var receipt = CashShopPurchaseReceipt.Create(player.PersistenceContext, account, package, price, giftRecipientName);
            if (await TrySaveAsync(player).ConfigureAwait(false))
            {
                boughtPackage = package;
                boughtProducts = products;
                paidPrice = price;
                return PurchaseResult.Success;
            }

            if (player.SavesDisabled)
            {
                return PurchaseResult.SaveFailed;
            }

            if (!CashShopCoinExtensions.TryRestoreOrQueueCashShopCoins(
                    player.PersistenceContext,
                    account,
                    paidCoinType,
                    price,
                    CashShopBalanceReason.CashShopPurchase,
                    "Cash shop",
                    "cashshop-refund",
                    giftRecipientName,
                    player.Logger))
            {
                player.Logger.LogError("Cash shop: couldn't restore {price} {coinType} directly to {player}; queued as a pending grant.", price, paidCoinType, player);
            }
            await player.PersistenceContext.DeleteAsync(receipt).ConfigureAwait(false);
            foreach (var storageItem in storageItems)
            {
                await player.PersistenceContext.DeleteAsync(storageItem).ConfigureAwait(false);
            }

            return PurchaseResult.SaveFailed;
        }).ConfigureAwait(false);

        if (boughtPackage is not null)
        {
            ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
            {
                Id = $"cs-buy-{Guid.NewGuid():N}",
                TimestampUtc = DateTime.UtcNow,
                Kind = ActivityKind.PersonalStore,
                Account = account.LoginName,
                Character = player.SelectedCharacter?.Name ?? string.Empty,
                PartnerAccount = giftRecipientName ?? string.Empty,
                ItemSummary = $"CashShop package #{boughtPackage.PackageSequence} ({paidPrice} {boughtPackage.CoinType})",
                Details = string.IsNullOrWhiteSpace(giftRecipientName)
                    ? $"Purchased CashShop package #{boughtPackage.PackageSequence} for {paidPrice} {boughtPackage.CoinType}."
                    : $"Gifted CashShop package #{boughtPackage.PackageSequence} to {giftRecipientName} for {paidPrice} {boughtPackage.CoinType}.",
            });

            if (player.GameContext.PlugInManager.GetPlugInPoint<ICashShopPackageBoughtPlugIn>() is { } boughtPlugIns)
            {
                await boughtPlugIns.PackageBoughtAsync(player, boughtPackage, boughtProducts, paidPrice, giftRecipientName).ConfigureAwait(false);
            }
        }

        return result;
    }

    /// <summary>
    /// Sends the current prices, if the game can show them and doesn't do it yet.
    /// </summary>
    /// <returns><c>true</c>, if they were sent.</returns>
    private static async ValueTask<bool> SendPricesAsync(Player player, CashShopConfiguration configuration)
    {
        if (player.ViewPlugIns.GetPlugIn<IShowCashShopPricesPlugIn>() is null
            || !PriceStates.TryGetValue(player, out var state)
            || !state.TryBeginList(configuration, out var listNumber))
        {
            return false;
        }

        var prices = CashShopPrice.GetOffered(configuration, product => CashShopProductDelivery.CanDeliver(player.GameContext, product), UtcNow());
        await player.InvokeViewPlugInAsync<IShowCashShopPricesPlugIn>(p => p.ShowPricesAsync(listNumber, prices)).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Tells the player when a purchase was refused because the game shows another price, and sends the current prices,
    /// so that the next try works.
    /// </summary>
    private static async ValueTask ExplainRefusalAsync(Player player, CashShopConfiguration configuration, int packageSequence, int priceSequence, PurchaseResult result)
    {
        if (result == PurchaseResult.SaleNotStarted)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CashShopSaleNotStarted)).ConfigureAwait(false);
            await SendPricesAsync(player, configuration).ConfigureAwait(false);
            return;
        }

        if (result == PurchaseResult.SaleEnded)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CashShopSaleEnded)).ConfigureAwait(false);
            await SendPricesAsync(player, configuration).ConfigureAwait(false);
            return;
        }

        if (result is PurchaseResult.Success or PurchaseResult.SaveFailed
            || !PriceStates.TryGetValue(player, out var state)
            || configuration.Packages.FirstOrDefault(p => p.PackageSequence == packageSequence) is not { } package)
        {
            return;
        }

        var isChanged = !state.IsUnchanged(package);
        if (!isChanged && result != PurchaseResult.HigherPriceThanShown)
        {
            return;
        }

        if (await SendPricesAsync(player, configuration).ConfigureAwait(false))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CashShopPricesUpdated)).ConfigureAwait(false);
        }
        else if (isChanged)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CashShopOpenAgain)).ConfigureAwait(false);
        }
        else if (TryGetProducts(package, priceSequence, out _, out var price))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CashShopHigherPriceThanShown), price, GetCoinName(package.CoinType)).ConfigureAwait(false);
        }
    }

    private static PurchaseResult? GetSaleWindowRefusal(CashShopPackage package, DateTime utcNow) => package.GetSaleWindowState(utcNow) switch
    {
        CashShopSaleWindowState.NotStarted => PurchaseResult.SaleNotStarted,
        CashShopSaleWindowState.Ended => PurchaseResult.SaleEnded,
        CashShopSaleWindowState.Invalid => PurchaseResult.NotForSale,
        _ => null,
    };

    private static string GetCoinName(CashShopCoinType coinType) => coinType switch
    {
        CashShopCoinType.WCoinC => "WCoin (C)",
        CashShopCoinType.WCoinP => "WCoin (P)",
        _ => "Goblin Points",
    };

    /// <summary>
    /// Determines whether the player is allowed to open and use the cash shop: like the client, which only
    /// allows to open it when standing in a safezone, not while trading, talking to an NPC or being dead.
    /// </summary>
    private static bool IsAllowedToUse(Player player)
    {
        return IsAvailableInRealm(player.GameContext)
               && player.PlayerState.CurrentState == PlayerState.EnteredWorld
               && player.IsAlive
               && player.IsAtSafezone();
    }

    /// <summary>
    /// Determines whether the player opened the cash shop and is still allowed to use it. The conditions are
    /// checked again for every action, because the player may e.g. start trading while the shop is open, or the
    /// feature may be deactivated.
    /// </summary>
    private static bool IsOpenAndAllowed(Player player) => player.IsCashShopOpen && IsAllowedToUse(player);

    /// <summary>
    /// Gets the storage items of the account, without the ones which were used but whose removal isn't saved yet.
    /// </summary>
    private static async ValueTask<IReadOnlyList<CashShopStorageItem>> GetStorageItemsAsync(Player player, Account account)
    {
        var items = await player.PersistenceContext.GetCashShopStorageItemsAsync(account.GetId()).ConfigureAwait(false);
        return UsedStorageItems.TryGetValue(player, out var used) && used.Count > 0
            ? items.Where(item => !used.Contains(item.GetId())).ToList()
            : items;
    }

    /// <summary>
    /// Saves the progress of the player. Only a proven pre-commit <see cref="PersistenceConflictException"/> returns
    /// <c>false</c>; unknown-outcome exceptions propagate without refunding coins or deleting receipts (H2 fail-safe).
    /// </summary>
    private static async ValueTask<bool> TrySaveAsync(Player player)
    {
        try
        {
            return await player.SaveProgressAsync().ConfigureAwait(false);
        }
        catch (PersistenceConflictException ex)
        {
            player.Logger.LogWarning(ex, "Persistence conflict saving the cash shop purchase of player {player}.", player);
            return false;
        }
    }

    /// <summary>
    /// Determines whether the client showed the item which the purchase contains. The client reads the catalog
    /// from its own files, so they can differ. For a bundle, it doesn't send an item of the bundle.
    /// </summary>
    private static bool IsShownItem(CashShopPackage package, IReadOnlyCollection<CashShopProduct> products, int? shownItemCode)
    {
        const int itemsPerGroup = 512;
        return shownItemCode is null
               || package.IsBundle
               || products.All(product => product.ItemDefinition is { } item && (item.Group * itemsPerGroup) + item.Number == shownItemCode);
    }

    private static bool TryGetProducts(CashShopPackage package, int priceSequence, out IReadOnlyCollection<CashShopProduct> products, out int price)
    {
        if (package.IsBundle)
        {
            products = package.Products.ToList();
            price = package.Price;
            return products.Count > 0;
        }

        // The client sends 0, when the package has only one price option.
        // A number which belongs to several options doesn't tell which one was chosen.
        var matches = priceSequence == 0 && package.Products.Count == 1
            ? package.Products.ToList()
            : package.Products.Where(p => p.PriceSequence == priceSequence).Take(2).ToList();
        var product = matches.Count == 1 ? matches[0] : null;
        products = product is null ? [] : [product];
        price = product?.Price ?? 0;
        return product is not null;
    }
}
