// <copyright file="CashShopActions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.CashShop;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CashShop;

/// <summary>What a player can do in the cash shop.</summary>
/// <remarks>
/// Unconfirmed: without a shop, or while it isn't open or not possible, requests other than opening and using get no answer.
/// Missing: the coins which Season 6 and Season 9 share, and the special error of the database which says that nothing was saved. Each error
/// counts as unknown, so the player leaves without being saved.
/// </remarks>
public class CashShopActions
{
    /// <summary>The highest number of entries in a storage. Unconfirmed: it's as many as the client can be told.</summary>
    private const int MaximumStorageItems = ushort.MaxValue;

    private static readonly ConditionalWeakTable<Player, Visit> Visits = [];

    /// <summary>Opens the shop.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: a refusal is also shown in the Arena and without a shop.</remarks>
    public async ValueTask OpenAsync(Player player)
    {
        var isAllowed = false;
        if (!await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.CashShop).ConfigureAwait(false))
        {
            isAllowed = CashShopFeaturePlugIn.GetSettings(player.GameContext) is not null && IsFree(player);
        }

        Visits.GetOrCreateValue(player).IsOpen = isAllowed;
        player.Show<ICashShopViewPlugIn>(x => x.ShowOpenResultAsync(isAllowed));
    }

    /// <summary>Closes the shop.</summary>
    /// <param name="player">The player.</param>
    public void Close(Player player) => Visits.GetOrCreateValue(player).IsOpen = false;

    /// <summary>Shows the coins.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask ShowPointsAsync(Player player)
    {
        if (await HasShopAsync(player).ConfigureAwait(false))
        {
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
    {
        if (await HasShopAsync(player).ConfigureAwait(false))
        {
            await player.RunPersistenceExclusiveAsync(async () =>
            {
                if (IsVisiting(player))
                {
                    var result = await PurchaseAsync(player, packageSequence, priceSequence, coinType, null).ConfigureAwait(false);
                    Answer(player, result == CashShopGiftResult.Success, x => x.ShowBuyResultAsync(ToBuyResult(result)));
                }
            }).ConfigureAwait(false);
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
    {
        if (await HasShopAsync(player).ConfigureAwait(false))
        {
            await player.RunPersistenceExclusiveAsync(async () =>
            {
                if (IsVisiting(player))
                {
                    var result = await PurchaseAsync(player, packageSequence, priceSequence, coinType, new(recipientName, message)).ConfigureAwait(false);
                    Answer(player, result == CashShopGiftResult.Success, x => x.ShowGiftResultAsync(result));
                }
            }).ConfigureAwait(false);
        }
    }

    /// <summary>Takes something out of the storage.</summary>
    /// <param name="player">The player.</param>
    /// <param name="storageIndex">The place in the whole storage, from 0 on.</param>
    /// <param name="priceSequence">The sequence of the price.</param>
    /// <returns>The task.</returns>
    public async ValueTask UseStorageItemAsync(Player player, int storageIndex, int priceSequence)
    {
        if (await HasShopAsync(player).ConfigureAwait(false))
        {
            await player.RunPersistenceExclusiveAsync(async () =>
            {
                if (await UseAsync(player, storageIndex, priceSequence).ConfigureAwait(false) is { } result)
                {
                    player.Show<ICashShopViewPlugIn>(x => x.ShowUseResultAsync(result));
                }
            }).ConfigureAwait(false);
        }
    }

    /// <summary>Shows a page of the storage.</summary>
    /// <param name="player">The player.</param>
    /// <param name="pageNumber">The number of the page.</param>
    /// <param name="isGiftStorage">If set to <c>true</c>, the gifts are shown.</param>
    /// <returns>The task.</returns>
    public async ValueTask ShowStorageAsync(Player player, int pageNumber, bool isGiftStorage)
    {
        if (await HasShopAsync(player).ConfigureAwait(false))
        {
            await player.RunPersistenceExclusiveAsync(async () =>
            {
                if (player.Account is { } account)
                {
                    var items = await player.PersistenceContext.GetCashShopStorageItemsAsync(account.GetAccountId()).ConfigureAwait(false);
                    player.Show<ICashShopViewPlugIn>(x => x.ShowStorageAsync(items, pageNumber, isGiftStorage));
                }
            }).ConfigureAwait(false);
        }
    }

    private static async ValueTask<bool> HasShopAsync(Player player)
        => !await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.CashShop).ConfigureAwait(false)
            && CashShopFeaturePlugIn.GetSettings(player.GameContext) is not null;

    /// <remarks>Unconfirmed: the shop is also closed for the dead, and during the questions for a party or a guild.</remarks>
    private static bool IsFree(Player player)
        => player.PlayerState.CurrentState == PlayerState.EnteredWorld
            && player.IsAlive
            && player.BackupInventory is null
            && player.DuelRoom is null
            && player.CurrentMiniGame is not ChaosCastleGame;

    private static bool IsVisiting(Player player) => IsFree(player) && Visits.GetOrCreateValue(player).IsOpen;

    private static void ShowPoints(Player player)
    {
        if (player.Account is { } account)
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

    /// <summary>Finds what the player wants to buy.</summary>
    /// <remarks>
    /// Unconfirmed: the order of the checks.
    /// Unconfirmed: a bundle has the price of the package, and all its products are delivered. Otherwise the sequence chooses one product with its own price.
    /// Unconfirmed: a package with an item which isn't active in this realm isn't for sale.
    /// </remarks>
    private static CashShopGiftResult TryFind(Player player, int packageSequence, int priceSequence, CashShopCoinType? coinType, bool isGift, out CashShopPurchaseDetails? details)
    {
        details = null;
        var context = player.GameContext;
        if (context.Configuration.CashShopConfiguration?.Packages.FirstOrDefault(x => x.PackageSequence == packageSequence) is not { } package)
        {
            return CashShopGiftResult.PackageNotFound;
        }

        if (CashShopFeaturePlugIn.GetSettings(context) is not { ItemSalesEnabled: true } settings
            || !package.IsForSale
            || package.Products.Count == 0
            || package.Products.Any(x => x.ItemDefinition is not { IsActive: true }))
        {
            return CashShopGiftResult.NotForSale;
        }

        if (isGift && !(settings.GiftEnabled && package.IsGiftable))
        {
            return CashShopGiftResult.NotGiftable;
        }

        var products = package.Products.Where(x => package.IsBundle || x.PriceSequence == priceSequence).Take(package.IsBundle ? int.MaxValue : 1).ToList();
        if (products.Count == 0)
        {
            return CashShopGiftResult.InvalidPriceOption;
        }

        if (coinType != package.CoinType)
        {
            return CashShopGiftResult.WrongCoinType;
        }

        details = new(package, priceSequence, package.CoinType, package.IsBundle ? package.Price : products[0].Price, products);
        return details.Price < 0 ? CashShopGiftResult.NotForSale : CashShopGiftResult.Success;
    }

    private static async ValueTask<CashShopUseResult?> UseAsync(Player player, int storageIndex, int priceSequence)
    {
        if (!IsFree(player) || player.Account is not { } account)
        {
            return CashShopUseResult.CannotUse;
        }

        var context = player.PersistenceContext;
        var items = await context.GetCashShopStorageItemsAsync(account.GetAccountId()).ConfigureAwait(false);
        var used = Visits.GetOrCreateValue(player).UsedItems;
        if (items.ElementAtOrDefault(storageIndex) is not { } item
            || item.PriceSequence != priceSequence
            || used.Contains(item.Id)
            || player.GameContext.Configuration.CashShopConfiguration?.FindProduct(item) is not { } product)
        {
            return CashShopUseResult.ItemNotFound;
        }

        var delivery = new CashShopProductDelivery(player, product);
        if (player.GameContext.PlugInManager.GetPlugInPoint<ICashShopProductDeliveryPlugIn>() is { } plugIn)
        {
            await plugIn.DeliverAsync(delivery).ConfigureAwait(false);
        }

        if (delivery.Result is null)
        {
            await InventoryProductDelivery.DeliverAsync(delivery).ConfigureAwait(false);
        }

        if (delivery.Result != CashShopUseResult.Success)
        {
            return delivery.Result;
        }

        used.Add(item.Id);
        await context.DeleteAsync(item).ConfigureAwait(false);
        switch (await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false))
        {
            case null:
                return null;
            case false:
                await delivery.TakeBack!().ConfigureAwait(false);
                AddToStorage(player, item);
                return CashShopUseResult.SaveFailed;
            default:
                await player.RunLoggedAsync(delivery.Finish!).ConfigureAwait(false);
                return CashShopUseResult.Success;
        }
    }

    /// <summary>Puts a copy of an entry into the storage.</summary>
    private static CashShopStorageItem AddToStorage(Player player, CashShopStorageItem values)
    {
        var result = player.PersistenceContext.CreateNew<CashShopStorageItem>();
        (result.AccountId, result.ProductSequence, result.PriceSequence, result.AddedAt) = (values.AccountId, values.ProductSequence, values.PriceSequence, values.AddedAt);
        (result.IsGift, result.GiftSenderName, result.GiftMessage) = (values.IsGift, values.GiftSenderName, values.GiftMessage);
        return result;
    }

    /// <summary>Finds who gets a gift.</summary>
    /// <remarks>Unconfirmed: upper and lower case are the same, and bots get nothing.</remarks>
    private static async ValueTask<(CashShopGiftResult Result, Guid AccountId, string? LoginName)> FindRecipientAsync(Player player, Account buyer, string name)
    {
        // Another context, so that nobody else is saved together with the buyer.
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        return await context.GetAccountByCharacterNameAsync(name).ConfigureAwait(false) switch
        {
            not { IsBot: false } => (CashShopGiftResult.RecipientNotFound, default, null),
            var account when account.GetAccountId() == buyer.GetAccountId() => (CashShopGiftResult.RecipientIsOwnAccount, default, null),
            var account => (CashShopGiftResult.Success, account.GetAccountId(), account.LoginName),
        };
    }

    private static async ValueTask<CashShopGiftResult> PurchaseAsync(Player player, int packageSequence, int priceSequence, CashShopCoinType? coinType, GiftCard? gift)
    {
        var result = TryFind(player, packageSequence, priceSequence, coinType, gift is not null, out var details);
        if (result != CashShopGiftResult.Success || player.Account is not { } account)
        {
            return result;
        }

        var (receiverId, receiverLogin) = (account.GetAccountId(), (string?)null);
        if (gift is not null)
        {
            (result, receiverId, receiverLogin) = await FindRecipientAsync(player, account, gift.RecipientName).ConfigureAwait(false);
            if (result != CashShopGiftResult.Success)
            {
                return result;
            }
        }

        if (account.GetCoins(details!.CoinType) < details.Price)
        {
            return CashShopGiftResult.NotEnoughCoins;
        }

        var stored = await player.PersistenceContext.GetCashShopStorageItemsAsync(receiverId).ConfigureAwait(false);
        if (stored.Count + details.Products.Count > MaximumStorageItems)
        {
            return CashShopGiftResult.RecipientStorageFull;
        }

        var plugIns = player.GameContext.PlugInManager;
        if (plugIns.GetPlugInPoint<ICashShopPackageBuyingPlugIn>() is { } buying)
        {
            var args = new CashShopPackageBuyingArgs(player, details.Package, gift?.RecipientName);
            await buying.PackageBuyingAsync(args).ConfigureAwait(false);
            if (args.Cancel)
            {
                return CashShopGiftResult.RefusedByPlugIn;
            }
        }

        // A plug-in could have used the coins meanwhile.
        if (!account.TryPay(details.CoinType, details.Price))
        {
            return CashShopGiftResult.NotEnoughCoins;
        }

        if (!await SaveAsync(player, account, details, receiverId, receiverLogin, gift).ConfigureAwait(false))
        {
            return CashShopGiftResult.SaveFailed;
        }

        if (plugIns.GetPlugInPoint<ICashShopPackageBoughtPlugIn>() is { } bought)
        {
            await player.RunLoggedAsync(() => bought.PackageBoughtAsync(player, details.Package, gift?.RecipientName)).ConfigureAwait(false);
        }

        return CashShopGiftResult.Success;
    }

    /// <summary>Puts paid products into the storage, and saves everything as one step. If that fails, the coins are given back.</summary>
    private static async ValueTask<bool> SaveAsync(Player player, Account account, CashShopPurchaseDetails details, Guid receiverId, string? receiverLogin, GiftCard? gift)
    {
        var now = player.GameContext.Clock.UtcNow;
        var name = player.SelectedCharacter?.Name;
        var items = details.Products.Select(x => AddToStorage(player, new()
        {
            AccountId = receiverId,
            ProductSequence = x.ProductSequence,
            PriceSequence = x.PriceSequence,
            AddedAt = now,
            IsGift = gift is not null,
            GiftSenderName = gift is null ? null : name,
            GiftMessage = gift?.Message,
        })).ToList();
        var after = account.GetCoins(details.CoinType);
        var receipt = new CashShopPurchaseReceipt(
            account.LoginName,
            name,
            gift?.RecipientName,
            receiverLogin,
            details.Package.PackageSequence,
            details.OptionId,
            details.CoinType,
            details.Price,
            after + details.Price,
            after,
            [.. items.Select(x => x.Id)],
            now);
        var saved = await player.SaveWithReceiptAsync(gift is null ? CashShopReceipts.Purchase : CashShopReceipts.Gift, receipt).ConfigureAwait(false);
        if (saved is false)
        {
            account.TryChangeCoins(details.CoinType, details.Price, out _);
            foreach (var item in items)
            {
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            }
        }

        return saved is true;
    }

    private sealed record GiftCard(string RecipientName, string Message);

    /// <summary>What is known about a player and the shop.</summary>
    private sealed class Visit
    {
        public bool IsOpen { get; set; }

        /// <summary>Gets the entries which were already taken out, even if the database still has them.</summary>
        public HashSet<Guid> UsedItems { get; } = [];
    }
}
