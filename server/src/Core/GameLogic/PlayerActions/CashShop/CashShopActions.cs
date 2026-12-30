// <copyright file="CashShopActions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.CashShop;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;
using Microsoft.Extensions.Logging;

/// <summary>What a player can do in the cash shop.</summary>
/// <remarks>
/// Only opening and closing are possible without the open shop. Everything else gets no answer then, or while the shop couldn't be opened now.
/// </remarks>
public class CashShopActions
{
    private static readonly ConditionalWeakTable<Player, Visit> Visits = [];

    /// <summary>Gets the packages visible to clients in exact catalog order, excluding off-sale, duplicate-sequence, empty, negative-price, or undeliverable entries.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The visible packages in catalog order.</returns>
    public static IReadOnlyList<CashShopPackage> GetVisiblePackages(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Configuration.CashShopConfiguration is not { } config || config.Packages.Count == 0)
        {
            return [];
        }

        var sequenceCounts = new Dictionary<int, int>();
        foreach (var package in config.Packages)
        {
            sequenceCounts[package.PackageSequence] = sequenceCounts.GetValueOrDefault(package.PackageSequence) + 1;
        }

        var visible = new List<CashShopPackage>();
        foreach (var package in config.Packages)
        {
            if (!package.IsForSale
                || sequenceCounts[package.PackageSequence] != 1
                || package.Products.Count == 0)
            {
                continue;
            }

            if (package.IsBundle)
            {
                if (package.Price >= 0 && package.Products.All(p => CashShopProductDelivery.CanDeliver(context, p)))
                {
                    visible.Add(package);
                }
            }
            else if (package.Products.Any(p => p.Price >= 0 && CashShopProductDelivery.CanDeliver(context, p)))
            {
                visible.Add(package);
            }
        }

        return visible;
    }

    /// <summary>Gets the catalog price recorded when <paramref name="player"/> opened the cash shop, if any.</summary>
    /// <param name="player">The player.</param>
    /// <param name="packageSequence">The package sequence.</param>
    /// <param name="priceSequence">The price sequence.</param>
    /// <returns>The recorded price, or <c>null</c> when unavailable.</returns>
    public static int? GetShownPrice(Player player, int packageSequence, int priceSequence)
        => Visits.TryGetValue(player, out var visit)
            && visit.IsOpen
            && visit.ShownPrices.TryGetValue((packageSequence, priceSequence), out var shownPrice)
            ? shownPrice
            : null;

    /// <summary>Opens the shop.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>In the Arena, there is a message instead of an answer.</remarks>
    public async ValueTask OpenAsync(Player player)
    {
        if (!await IsRefusedAsync(player).ConfigureAwait(false))
        {
            var isAllowed = CanVisit(player);
            var visit = Visits.GetOrCreateValue(player);
            visit.IsOpen = isAllowed;
            visit.ShownPrices.Clear();
            if (isAllowed)
            {
                CaptureShownPrices(player, visit.ShownPrices);
            }

            player.Show<ICashShopViewPlugIn>(x => x.ShowOpenResultAsync(isAllowed));
        }
    }

    /// <summary>Closes the shop.</summary>
    /// <param name="player">The player.</param>
    public void Close(Player player) => Leave(player);

    /// <summary>Confirms client-reported displayed prices strictly against the live server catalog without ever accepting client-lowered prices.</summary>
    /// <param name="player">The player.</param>
    /// <param name="reportedPrices">Client-reported (packageSequence, priceSequence, price) tuples.</param>
    /// <returns>The number of reported entries that matched the server catalog and were recorded in the active visit.</returns>
    public int ConfirmShownPrices(Player player, IReadOnlyList<(int PackageSequence, int PriceSequence, int Price)> reportedPrices)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(reportedPrices);
        if (!Visits.TryGetValue(player, out var visit) || !visit.IsOpen || player.GameContext.Configuration.CashShopConfiguration is null || reportedPrices.Count == 0)
        {
            return 0;
        }

        var serverPrices = new Dictionary<(int PackageSequence, int PriceSequence), int>();
        CaptureShownPrices(player, serverPrices);
        var matched = 0;
        foreach (var (pkgSeq, priceSeq, clientPrice) in reportedPrices)
        {
            if (clientPrice >= 0
                && serverPrices.TryGetValue((pkgSeq, priceSeq), out var serverPrice)
                && serverPrice == clientPrice)
            {
                visit.ShownPrices[(pkgSeq, priceSeq)] = serverPrice;
                matched++;
            }
        }

        return matched;
    }

    /// <summary>Shows the coins.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask ShowPointsAsync(Player player)
    {
        if (IsVisiting(player))
        {
            await player.ApplyCoinGrantsAsync().ConfigureAwait(false);
            ShowPoints(player);
        }
    }

    /// <summary>Buys a package. It comes into the storage of the shop.</summary>
    /// <param name="player">The player.</param>
    /// <param name="packageSequence">The sequence of the package.</param>
    /// <param name="priceSequence">The sequence of the price.</param>
    /// <param name="coinType">The type of the coins; <c>null</c> if the client wants an unknown one.</param>
    /// <returns>The task.</returns>
    public async ValueTask BuyAsync(Player player, int packageSequence, int priceSequence, CashShopCoinType? coinType)
        => await this.BuyAsync(player, packageSequence, priceSequence, coinType, expectedPrice: null, expectedItem: null).ConfigureAwait(false);

    /// <summary>Buys a package, optionally validating the client-displayed price and item against the current server catalog.</summary>
    /// <param name="player">The player.</param>
    /// <param name="packageSequence">The sequence of the package.</param>
    /// <param name="priceSequence">The sequence of the price.</param>
    /// <param name="coinType">The type of the coins; <c>null</c> if the client wants an unknown one.</param>
    /// <param name="expectedPrice">Optional price expected by the client/catalog snapshot when the shop was opened.</param>
    /// <param name="expectedItem">Optional item identifier displayed to the client.</param>
    /// <returns>The task.</returns>
    public async ValueTask BuyAsync(Player player, int packageSequence, int priceSequence, CashShopCoinType? coinType, int? expectedPrice, ItemIdentifier? expectedItem = null)
    {
        if (!await IsRefusedAsync(player).ConfigureAwait(false))
        {
            await PurchaseAsync(player, packageSequence, priceSequence, coinType, null, result => view => view.ShowBuyResultAsync(ToBuyResult(result)), expectedPrice, expectedItem).ConfigureAwait(false);
        }
    }

    /// <summary>Buys a package for somebody else.</summary>
    /// <param name="player">The player.</param>
    /// <param name="packageSequence">The sequence of the package.</param>
    /// <param name="priceSequence">The sequence of the price.</param>
    /// <param name="coinType">The type of the coins; <c>null</c> if the client wants an unknown one.</param>
    /// <param name="recipientName">The name of the character which gets it.</param>
    /// <param name="message">What the buyer writes to it.</param>
    /// <returns>The task.</returns>
    public async ValueTask GiftAsync(Player player, int packageSequence, int priceSequence, CashShopCoinType? coinType, string recipientName, string message)
        => await this.GiftAsync(player, packageSequence, priceSequence, coinType, recipientName, message, expectedPrice: null, expectedItem: null).ConfigureAwait(false);

    /// <summary>Buys a package for somebody else, optionally validating the client-displayed price and item against the live catalog.</summary>
    /// <param name="player">The player.</param>
    /// <param name="packageSequence">The sequence of the package.</param>
    /// <param name="priceSequence">The sequence of the price.</param>
    /// <param name="coinType">The type of the coins; <c>null</c> if the client wants an unknown one.</param>
    /// <param name="recipientName">The name of the character which gets it.</param>
    /// <param name="message">What the buyer writes to it.</param>
    /// <param name="expectedPrice">Optional price shown to the client when the shop was opened.</param>
    /// <param name="expectedItem">Optional item identifier displayed to the client.</param>
    /// <returns>The task.</returns>
    public async ValueTask GiftAsync(Player player, int packageSequence, int priceSequence, CashShopCoinType? coinType, string recipientName, string message, int? expectedPrice, ItemIdentifier? expectedItem = null)
    {
        if (!await IsRefusedAsync(player).ConfigureAwait(false))
        {
            await PurchaseAsync(player, packageSequence, priceSequence, coinType, new(recipientName, message), result => view => view.ShowGiftResultAsync(result), expectedPrice, expectedItem).ConfigureAwait(false);
        }
    }

    /// <summary>Takes something out of the storage.</summary>
    /// <param name="player">The player.</param>
    /// <param name="storageIndex">The place in the whole storage, from 0 on.</param>
    /// <param name="priceSequence">The sequence of the price.</param>
    /// <returns>The task.</returns>
    public async ValueTask UseStorageItemAsync(Player player, int storageIndex, int priceSequence)
    {
        if (await IsRefusedAsync(player).ConfigureAwait(false))
        {
            return;
        }

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (IsVisiting(player) && await UseAsync(player, storageIndex, priceSequence).ConfigureAwait(false) is { } result)
            {
                player.Show<ICashShopViewPlugIn>(x => x.ShowUseResultAsync(result));
            }
        }).ConfigureAwait(false);
    }

    /// <summary>Shows a page of the storage.</summary>
    /// <param name="player">The player.</param>
    /// <param name="pageNumber">The number of the page.</param>
    /// <param name="isGiftStorage">If set to <c>true</c>, the gifts are shown.</param>
    /// <returns>The task.</returns>
    public async ValueTask ShowStorageAsync(Player player, int pageNumber, bool isGiftStorage)
    {
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (IsVisiting(player) && player.Account is { } account)
            {
                var items = await GetStorageAsync(player, account.GetAccountId()).ConfigureAwait(false);
                var displayItems = SanitizeForDisplay(items);
                player.Show<ICashShopViewPlugIn>(x => x.ShowStorageAsync(displayItems, pageNumber, isGiftStorage));
            }
        }).ConfigureAwait(false);
    }

    /// <summary>The shop is closed when a player chooses a character.</summary>
    /// <param name="player">The player.</param>
    internal static void Leave(Player player)
    {
        var visit = Visits.GetOrCreateValue(player);
        visit.IsOpen = false;
        visit.ShownPrices.Clear();
    }

    /// <summary>Gets a value indicating whether <paramref name="player"/> currently has the cash shop open.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if the cash shop is open.</returns>
    internal static bool IsShopOpen(Player player) => IsVisiting(player);

    private static ValueTask<bool> IsRefusedAsync(Player player) => player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.CashShop);

    private static bool CanVisit(Player player)
        => Seasons.SeasonRegistry.Get(player.GameContext.Realm).SupportsCashShop
            && player.GameContext.Configuration.CashShopConfiguration is not null
            && CashShopFeaturePlugIn.GetSettings(player.GameContext) is not null
            && player.PlayerState.CurrentState == PlayerState.EnteredWorld
            && player.IsAlive
            && player.IsInSafezone
            && player.BackupInventory is null;

    private static bool IsVisiting(Player player) => CanVisit(player) && Visits.GetOrCreateValue(player).IsOpen;

    private static void ShowPoints(Player player)
    {
        if (player.Account is { } account && !player.SavesDisabled)
        {
            player.Show<ICashShopViewPlugIn>(x => x.ShowPointsAsync(account));
        }
    }

    /// <remarks>Unconfirmed: the coins are shown after the result, and only if something was bought.</remarks>
    private static void Answer(Player player, bool isBought, Func<ICashShopViewPlugIn, ValueTask> show)
    {
        if (player.SavesDisabled)
        {
            return;
        }

        player.Show(show);
        if (isBought)
        {
            ShowPoints(player);
        }
    }

    private static CashShopBuyResult ToBuyResult(CashShopGiftResult result) => result switch
    {
        CashShopGiftResult.Success => CashShopBuyResult.Success,
        CashShopGiftResult.NotEnoughCoins => CashShopBuyResult.NotEnoughCoins,
        CashShopGiftResult.NotForSale => CashShopBuyResult.NotForSale,
        CashShopGiftResult.PackageNotFound => CashShopBuyResult.PackageNotFound,
        CashShopGiftResult.InvalidPriceOption => CashShopBuyResult.InvalidPriceOption,
        CashShopGiftResult.WrongCoinType => CashShopBuyResult.WrongCoinType,
        CashShopGiftResult.RecipientStorageFull => CashShopBuyResult.StorageFull,
        CashShopGiftResult.RefusedByPlugIn => CashShopBuyResult.RefusedByPlugIn,
        _ => CashShopBuyResult.SaveFailed,
    };

    /// <summary>Gets the entries of a storage, without those which were taken out, but whose removal isn't saved yet.</summary>
    private static async ValueTask<IReadOnlyList<CashShopStorageItem>> GetStorageAsync(Player player, Guid accountId)
    {
        var used = Visits.GetOrCreateValue(player).UsedItems;
        return [.. (await player.PersistenceContext.GetCashShopStorageItemsAsync(accountId).ConfigureAwait(false)).Where(x => !used.Contains(x.Id))];
    }

    /// <summary>Finds what the player wants to buy. The first check which fails gives the answer.</summary>
    private static CashShopGiftResult TryFind(
        Player player,
        int packageSequence,
        int priceSequence,
        CashShopCoinType? coinType,
        bool isGift,
        out Order? order,
        int? expectedPrice = null,
        ItemIdentifier? expectedItem = null)
    {
        order = null;
        var context = player.GameContext;
        var matchingPackages = context.Configuration.CashShopConfiguration?.Packages
            .Where(x => x.PackageSequence == packageSequence)
            .Take(2)
            .ToList() ?? [];
        if (matchingPackages.Count == 0)
        {
            return CashShopGiftResult.PackageNotFound;
        }

        if (matchingPackages.Count > 1)
        {
            return CashShopGiftResult.NotForSale;
        }

        var package = matchingPackages[0];
        if (coinType != package.CoinType)
        {
            return CashShopGiftResult.WrongCoinType;
        }

        // The client sends 0 for a package with a single product.
        List<CashShopProduct> products;
        if (package.IsBundle)
        {
            products = [.. package.Products];
        }
        else
        {
            var matched = package.Products.Where(x => x.PriceSequence == priceSequence).Take(2).ToList();
            if (matched.Count > 1)
            {
                return CashShopGiftResult.InvalidPriceOption;
            }

            products = matched;
        }

        if (products.Count == 0 && priceSequence == 0 && package.Products.Count == 1)
        {
            products = [.. package.Products];
        }

        if (products.Count == 0)
        {
            return CashShopGiftResult.InvalidPriceOption;
        }

        order = new(package, products, package.IsBundle ? package.Price : products[0].Price);
        if (order.Price < 0)
        {
            return CashShopGiftResult.InvalidPriceOption;
        }

        if (!package.IsForSale || products.Any(x => !CashShopProductDelivery.CanDeliver(context, x)))
        {
            return CashShopGiftResult.NotForSale;
        }

        if (expectedPrice is { } clientPrice && clientPrice != order.Price)
        {
            return CashShopGiftResult.NotForSale;
        }

        if (expectedItem is { } displayItem
            && !products.Any(x => x.ItemDefinition is { } def && def.Group == displayItem.Group && def.Number == displayItem.Number))
        {
            return CashShopGiftResult.NotForSale;
        }

        return isGift && !package.IsGiftable ? CashShopGiftResult.NotGiftable : CashShopGiftResult.Success;
    }

    private static async ValueTask<CashShopUseResult?> UseAsync(Player player, int storageIndex, int priceSequence)
    {
        var items = await GetStorageAsync(player, player.Account!.GetAccountId()).ConfigureAwait(false);
        if (items.ElementAtOrDefault(storageIndex) is not { } item
            || item.PriceSequence != priceSequence)
        {
            return CashShopUseResult.ItemNotFound;
        }

        var product = ResolveProduct(player, item);
        if (product is null)
        {
            return CashShopUseResult.ItemNotFound;
        }

        var (result, finish, rollback) = await CashShopProductDelivery.DeliverWithRollbackAsync(player, product).ConfigureAwait(false);
        if (result != CashShopUseResult.Success)
        {
            await player.RunLoggedAsync(finish).ConfigureAwait(false);
            return result;
        }

        Visits.GetOrCreateValue(player).UsedItems.Add(item.Id);
        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        var saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        if (saved is null)
        {
            return null;
        }

        if (saved is false && rollback is not null)
        {
            await rollback().ConfigureAwait(false);
            Visits.GetOrCreateValue(player).UsedItems.Remove(item.Id);
            player.PersistenceContext.Attach(item);
            return CashShopUseResult.SaveFailed;
        }

        await player.RunLoggedAsync(finish).ConfigureAwait(false);
        player.Logger.LogInformation(
            "Cash shop item used: account={Account}, character={Character}, storageItem={StorageItemId}, product={ProductSequence}, price={PriceSequence}.",
            player.Account?.LoginName,
            player.SelectedCharacter?.Name,
            item.Id,
            item.ProductSequence,
            item.PriceSequence);
        return CashShopUseResult.Success;
    }

    private static IReadOnlyList<CashShopStorageItem> SanitizeForDisplay(IReadOnlyList<CashShopStorageItem> items)
    {
        if (!items.Any(x => CashShopBoughtProduct.IsLegacySnapshotPayload(x.GiftMessage, x.Id)))
        {
            return items;
        }

        return
        [
            .. items.Select(item => CashShopBoughtProduct.IsLegacySnapshotPayload(item.GiftMessage, item.Id)
                ? new CashShopStorageItem
                {
                    Id = item.Id,
                    AccountId = item.AccountId,
                    ProductSequence = item.ProductSequence,
                    PriceSequence = item.PriceSequence,
                    IsGift = item.IsGift,
                    GiftSenderName = item.GiftSenderName,
                    GiftMessage = CashShopBoughtProduct.SanitizeGiftMessage(item.GiftMessage, item.Id),
                    AddedAt = item.AddedAt,
                    ItemGroup = item.ItemGroup,
                    ItemNumber = item.ItemNumber,
                    ItemLevel = item.ItemLevel,
                    Quantity = item.Quantity,
                    Duration = item.Duration,
                }
                : item),
        ];
    }

    private static CashShopProduct? ResolveProduct(Player player, CashShopStorageItem item)
    {
        if (CashShopBoughtProduct.HasSnapshot(item))
        {
            return CashShopBoughtProduct.TryReadFrom(item, player.GameContext.Configuration, out var snapshot) && snapshot is not null
                ? snapshot.ToCashShopProduct()
                : null;
        }

        if (CashShopBoughtProduct.TryReadLegacyGiftMessage(item, player.GameContext.Configuration, out var legacySnapshot, out var hasLegacySnapshot))
        {
            return legacySnapshot!.ToCashShopProduct();
        }

        if (hasLegacySnapshot)
        {
            return null;
        }

        return player.GameContext.Configuration.CashShopConfiguration?.FindProduct(item);
    }

    /// <summary>Finds who gets a gift.</summary>
    /// <remarks>Upper and lower case are the same, and bots get nothing.</remarks>
    private static async ValueTask<(CashShopGiftResult Result, Guid AccountId)> FindRecipientAsync(Player player, string name)
    {
        if (CashShopFeaturePlugIn.GetSettings(player.GameContext) is not { IsGiftingEnabled: true } settings)
        {
            return (CashShopGiftResult.NotGiftable, default);
        }

        // Another context, so that nobody else is saved together with the buyer.
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        if (string.IsNullOrEmpty(name) || await context.GetAccountByCharacterNameAsync(name).ConfigureAwait(false) is not { IsBot: false } account)
        {
            return (CashShopGiftResult.RecipientNotFound, default);
        }

        var id = account.GetAccountId();
        return (id == player.Account!.GetAccountId() && !settings.CanGiftToOwnAccount ? CashShopGiftResult.RecipientIsOwnAccount : CashShopGiftResult.Success, id);
    }

    private static async ValueTask PurchaseAsync(
        Player player,
        int packageSequence,
        int priceSequence,
        CashShopCoinType? coinType,
        GiftCard? gift,
        Func<CashShopGiftResult, Func<ICashShopViewPlugIn, ValueTask>> answer,
        int? expectedPrice = null,
        ItemIdentifier? expectedItem = null)
    {
        Order? bought = null;
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (IsVisiting(player))
            {
                var effectiveExpectedPrice = expectedPrice;
                if (effectiveExpectedPrice is null
                    && Visits.TryGetValue(player, out var visit)
                    && visit.ShownPrices.TryGetValue((packageSequence, priceSequence), out var shownPrice))
                {
                    effectiveExpectedPrice = shownPrice;
                }

                var (result, order) = await PurchaseAsync(player, packageSequence, priceSequence, coinType, gift, effectiveExpectedPrice, expectedItem).ConfigureAwait(false);
                bought = result == CashShopGiftResult.Success ? order : null;
                Answer(player, bought is not null, answer(result));
            }
        }).ConfigureAwait(false);
        if (bought is not null && player.GameContext.PlugInManager.GetPlugInPoint<ICashShopPackageBoughtPlugIn>() is { } plugIn)
        {
            await player.RunLoggedAsync(() => plugIn.PackageBoughtAsync(player, bought.Package, bought.Products, bought.Price, gift?.RecipientName)).ConfigureAwait(false);
        }
    }

    private static async ValueTask<(CashShopGiftResult Result, Order? Order)> PurchaseAsync(
        Player player,
        int packageSequence,
        int priceSequence,
        CashShopCoinType? coinType,
        GiftCard? gift,
        int? expectedPrice = null,
        ItemIdentifier? expectedItem = null)
    {
        var account = player.Account!;
        if (gift is not null
            && CashShopFeaturePlugIn.GetSettings(player.GameContext) is { BlockGiftingAfterTestSpeedUp: true }
            && CashShopTestSpeedUpTracker.HasUsed(account.GetAccountId()))
        {
            player.ShowMessage(() => PlayerMessage.CashShopGiftBlockedAfterTestSpeedUp);
            return (CashShopGiftResult.RefusedByPlugIn, null);
        }

        var (result, receiverId) = gift is null
            ? (CashShopGiftResult.Success, account.GetAccountId())
            : await FindRecipientAsync(player, gift.RecipientName).ConfigureAwait(false);
        if (result != CashShopGiftResult.Success)
        {
            return (result, null);
        }

        result = TryFind(player, packageSequence, priceSequence, coinType, gift is not null, out var order, expectedPrice, expectedItem);
        if (result != CashShopGiftResult.Success)
        {
            return (result, null);
        }

        var (package, products, price) = order!;
        if (CashShopFeaturePlugIn.GetSettings(player.GameContext) is { MaximumStorageItems: > 0 and var maximum }
            && (await GetStorageAsync(player, receiverId).ConfigureAwait(false)).Count + products.Count > maximum)
        {
            return (CashShopGiftResult.RecipientStorageFull, null);
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<ICashShopPackageBuyingPlugIn>() is { } buying)
        {
            var args = new CancelEventArgs();
            await buying.PackageBuyingAsync(player, package, products, gift?.RecipientName, args).ConfigureAwait(false);
            if (args.Cancel)
            {
                return (CashShopGiftResult.RefusedByPlugIn, null);
            }
        }

        await player.ApplyCoinGrantsAsync().ConfigureAwait(false);
        if (!account.TryPay(package.CoinType, price))
        {
            return (CashShopGiftResult.NotEnoughCoins, null);
        }

        return (await SaveAsync(player, order, receiverId, gift).ConfigureAwait(false) ? CashShopGiftResult.Success : CashShopGiftResult.SaveFailed, order);
    }

    /// <summary>Puts paid products into the storage, and saves everything as one step. If that certainly fails, the coins are given back.</summary>
    private static async ValueTask<bool> SaveAsync(Player player, Order order, Guid receiverId, GiftCard? gift)
    {
        var context = player.PersistenceContext;
        var added = new List<object>();
        foreach (var product in order.Products)
        {
            var item = context.CreateNew<CashShopStorageItem>();
            if (item.Id == Guid.Empty)
            {
                item.Id = Guid.NewGuid();
            }

            (item.AccountId, item.ProductSequence, item.PriceSequence, item.AddedAt) = (receiverId, product.ProductSequence, product.PriceSequence, player.GameContext.Clock.UtcNow);
            (item.IsGift, item.GiftSenderName, item.GiftMessage) = (gift is not null, gift is null ? null : player.SelectedCharacter?.Name, gift?.Message);
            CashShopBoughtProduct.CaptureTo(item, product);
            added.Add(item);
        }

        added.Add(CashShopPurchaseReceipt.Create(context, player.Account!, order.Package, order.Price, gift?.RecipientName, player.GameContext.Clock.UtcNow));
        var saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        if (saved is false)
        {
            foreach (var entry in added)
            {
                await context.DeleteAsync(entry).ConfigureAwait(false);
            }

            player.GiveCoinsBack(order.Package.CoinType, order.Price, CashShopBalanceReason.CashShopPurchase);
        }
        else if (saved is true)
        {
            player.Logger.LogInformation(
                "Cash shop purchase: account={Account}, character={Character}, package={PackageSequence}, price={Price}, coin={CoinType}, gift={IsGift}, recipient={Recipient}.",
                player.Account?.LoginName,
                player.SelectedCharacter?.Name,
                order.Package.PackageSequence,
                order.Price,
                order.Package.CoinType,
                gift is not null,
                gift?.RecipientName);
        }

        return saved is true;
    }

    private static void CaptureShownPrices(Player player, Dictionary<(int PackageSequence, int PriceSequence), int> shownPrices)
    {
        var context = player.GameContext;
        foreach (var package in GetVisiblePackages(context))
        {
            if (package.IsBundle)
            {
                shownPrices[(package.PackageSequence, 0)] = package.Price;
                foreach (var product in package.Products)
                {
                    shownPrices[(package.PackageSequence, product.PriceSequence)] = package.Price;
                }
            }
            else
            {
                var availableProducts = package.Products
                    .Where(p => p.Price >= 0 && CashShopProductDelivery.CanDeliver(context, p))
                    .ToList();
                if (package.Products.Count == 1 && availableProducts.Count == 1)
                {
                    shownPrices[(package.PackageSequence, 0)] = availableProducts[0].Price;
                }

                foreach (var product in availableProducts)
                {
                    shownPrices[(package.PackageSequence, product.PriceSequence)] = product.Price;
                }
            }
        }
    }

    private sealed record Order(CashShopPackage Package, IReadOnlyList<CashShopProduct> Products, int Price);

    private sealed record GiftCard(string RecipientName, string Message);

    /// <summary>What is known about a player and the shop.</summary>
    private sealed class Visit
    {
        public bool IsOpen { get; set; }

        /// <summary>Gets the entries which were already taken out, even if the database still has them.</summary>
        public HashSet<Guid> UsedItems { get; } = [];

        /// <summary>Gets the catalog prices recorded when the shop was opened, keyed by (packageSequence, priceSequence).</summary>
        public Dictionary<(int PackageSequence, int PriceSequence), int> ShownPrices { get; } = [];
    }
}
