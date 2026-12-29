// <copyright file="CashShopCoinExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using Microsoft.Extensions.Logging;

/// <summary>Counts, gives and takes the coins of an account.</summary>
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
    /// <param name="coinType">The type of the coins.</param>
    /// <param name="amount">The amount. A negative one is taken away, as far as there are coins.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="otherCharacter">The other character, if there is one.</param>
    /// <returns><c>true</c> if it's saved, or if there is nothing to change. Otherwise the player has as many coins as before, or has to leave.</returns>
    internal static ValueTask<bool> ChangeCoinsAsync(this Player player, CashShopCoinType coinType, int amount, CashShopBalanceReason reason, string? otherCharacter = null) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.SavesDisabled || player.Account is not { } account || !account.TryChangeCoins(coinType, amount, out var change))
        {
            return false;
        }

        if (change == 0)
        {
            return true;
        }

        var receipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, (coinType, change), reason, otherCharacter, player.GameContext.Clock.UtcNow);
        var saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        if (saved is false)
        {
            await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
            player.GiveCoinsBack(coinType, -change, reason);
            player.Logger.LogWarning("A change of coins ({Reason}) wasn't saved, and was taken back.", reason);
        }

        return saved is true;
    });

    /// <summary>Takes a change back which wasn't saved. Coins which don't fit any more wait as a grant.</summary>
    /// <param name="player">The player.</param>
    /// <param name="coinType">The type of the coins.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="reason">The reason of the change.</param>
    internal static void GiveCoinsBack(this Player player, CashShopCoinType coinType, int amount, CashShopBalanceReason reason)
    {
        if (!player.Account!.TryChangeCoins(coinType, amount, out _))
        {
            CashShopBalanceReceipt.Record(player.PersistenceContext, player.Account!, (coinType, amount), reason, null, player.GameContext.Clock.UtcNow, isApplied: false);
        }
    }

    /// <summary>Gives a player the coins which were granted to it, the oldest first. A grant which would be too much waits as a whole.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    internal static ValueTask ApplyCoinGrantsAsync(this Player player) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.SavesDisabled || player.Account is not { } account)
        {
            return;
        }

        await player.GameContext.SharedCoins.ApplyGrantsAsync(player).ConfigureAwait(false);
        var mintingLocked = CashShopFeaturePlugIn.GetSettings(player.GameContext)?.CoinMintingLocked is true;
        var applied = new List<(CashShopCoinGrant Grant, int Change)>();
        foreach (var grant in (await player.PersistenceContext.GetPendingCashShopCoinGrantsAsync(account.GetAccountId()).ConfigureAwait(false)).OrderBy(x => x.CreatedAt))
        {
            if (mintingLocked && grant.Amount > 0)
            {
                continue;
            }

            if (!Enum.IsDefined(grant.CoinType))
            {
                player.Logger.LogWarning("A grant ({Reference}) has an unknown type of coins.", grant.Reference);
            }
            else if (account.TryChangeCoins(grant.CoinType, grant.Amount, out var change))
            {
                grant.AppliedAt = player.GameContext.Clock.UtcNow;
                applied.Add((grant, change));
            }
        }

        if (applied.Count > 0 && await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false) is false)
        {
            applied.Reverse();
            foreach (var (grant, change) in applied)
            {
                grant.AppliedAt = null;
                account.TryChangeCoins(grant.CoinType, -change, out _);
            }
        }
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
