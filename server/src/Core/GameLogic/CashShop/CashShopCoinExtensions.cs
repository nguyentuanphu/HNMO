// <copyright file="CashShopCoinExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using Microsoft.Extensions.Logging;

/// <summary>Counts, gives and takes the coins of an account.</summary>
/// <remarks>Missing: the coins which Season 6 and Season 9 share.</remarks>
public static class CashShopCoinExtensions
{
    /// <summary>Gets the number of coins.</summary>
    /// <param name="account">The account.</param>
    /// <param name="coinType">The type of the coins.</param>
    /// <returns>The number.</returns>
    public static int GetCoins(this Account account, CashShopCoinType coinType) => coinType switch
    {
        CashShopCoinType.WCoinC => account.WCoinC,
        CashShopCoinType.WCoinP => account.WCoinP,
        CashShopCoinType.GoblinPoints => account.GoblinPoints,
        _ => 0,
    };

    /// <summary>Changes the number of coins. There are never less than none. If there would be too many, nothing changes.</summary>
    /// <param name="account">The account.</param>
    /// <param name="coinType">The type of the coins.</param>
    /// <param name="amount">The amount. A negative one is taken away, as far as there are coins.</param>
    /// <param name="change">What has really changed.</param>
    /// <returns><c>false</c> if there would be too many, or if there is no such type.</returns>
    public static bool TryChangeCoins(this Account account, CashShopCoinType coinType, int amount, out int change)
    {
        change = 0;
        var before = account.GetCoins(coinType);
        var after = Math.Max(0, (long)before + amount);
        if (after > int.MaxValue || !Enum.IsDefined(coinType))
        {
            return false;
        }

        change = (int)(after - before);
        account.SetCoins(coinType, (int)after);
        return true;
    }

    /// <summary>Takes the price of something.</summary>
    /// <param name="account">The account.</param>
    /// <param name="coinType">The type of the coins.</param>
    /// <param name="price">The price.</param>
    /// <returns><c>false</c> if there are too few coins. Then nothing is taken.</returns>
    public static bool TryPay(this Account account, CashShopCoinType coinType, int price)
        => price >= 0 && account.GetCoins(coinType) >= price && account.TryChangeCoins(coinType, -price, out _);

    /// <summary>Changes the coins of a player, and saves it together with a receipt.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">The kind of the operation.</param>
    /// <param name="details">The change.</param>
    /// <returns><c>true</c> if it's saved. Otherwise the player has as many coins as before, or has to leave.</returns>
    internal static ValueTask<bool> ChangeCoinsAsync(this Player player, string kind, CashShopBalanceDetails details)
        => ChangeCoinsAsync(player, kind, details, null);

    /// <summary>Gives a player the coins which were granted while it was away. Those which would be too many stay for later.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: each grant is saved with a receipt of its own, whose id is the one of the grant.</remarks>
    internal static ValueTask ApplyCoinGrantsAsync(this Player player) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.Account is not { } account)
        {
            return;
        }

        foreach (var grant in await player.PersistenceContext.GetPendingCashShopCoinGrantsAsync(account.GetAccountId()).ConfigureAwait(false))
        {
            await ChangeCoinsAsync(player, CashShopReceipts.Grant, new(CashShopBalanceReason.AdminGrant, grant.CoinType, grant.Amount, grant.Reference), grant).ConfigureAwait(false);
            if (player.SavesDisabled)
            {
                return;
            }
        }
    });

    private static ValueTask<bool> ChangeCoinsAsync(Player player, string kind, CashShopBalanceDetails details, CashShopCoinGrant? grant) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.SavesDisabled || player.Account is not { } account || !account.TryChangeCoins(details.CoinType, details.Amount, out var change))
        {
            return false;
        }

        var (now, after) = (player.GameContext.Clock.UtcNow, account.GetCoins(details.CoinType));
        if (grant is not null)
        {
            grant.AppliedAt = now;
        }

        var receipt = new CashShopBalanceReceipt(account.LoginName, details.Reason, details.CoinType, change, after - change, after, details.Reference, now);
        if (await player.SaveWithReceiptAsync(kind, receipt, grant?.Id).ConfigureAwait(false) is not false)
        {
            return !player.SavesDisabled;
        }

        account.SetCoins(details.CoinType, after - change);
        if (grant is not null)
        {
            grant.AppliedAt = null;
        }

        player.Logger.LogWarning("A change of coins ({Kind}) wasn't saved, and was taken back.", kind);
        return false;
    });

    private static void SetCoins(this Account account, CashShopCoinType coinType, int value)
    {
        switch (coinType)
        {
            case CashShopCoinType.WCoinC:
                account.WCoinC = value;
                break;
            case CashShopCoinType.WCoinP:
                account.WCoinP = value;
                break;
            default:
                account.GoblinPoints = value;
                break;
        }
    }
}
