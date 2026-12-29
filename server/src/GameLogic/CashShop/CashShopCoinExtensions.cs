// <copyright file="CashShopCoinExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.Persistence;

/// <summary>
/// Extensions for the cash shop coins of an account.
/// </summary>
public static class CashShopCoinExtensions
{
    /// <summary>
    /// Gets the balance of a coin type of the account.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="coinType">The coin type.</param>
    /// <returns>The balance.</returns>
    public static int GetCashShopCoins(this Account account, CashShopCoinType coinType)
    {
        return coinType switch
        {
            CashShopCoinType.WCoinC => account.WCoinC,
            CashShopCoinType.WCoinP => account.WCoinP,
            CashShopCoinType.GoblinPoints => account.GoblinPoints,
            _ => throw new ArgumentOutOfRangeException(nameof(coinType), coinType, null),
        };
    }

    /// <summary>
    /// Sets the balance of a coin type of the account.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="coinType">The coin type.</param>
    /// <param name="value">The new balance.</param>
    public static void SetCashShopCoins(this Account account, CashShopCoinType coinType, int value)
    {
        switch (coinType)
        {
            case CashShopCoinType.WCoinC:
                account.WCoinC = value;
                break;
            case CashShopCoinType.WCoinP:
                account.WCoinP = value;
                break;
            case CashShopCoinType.GoblinPoints:
                account.GoblinPoints = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(coinType), coinType, null);
        }
    }

    /// <summary>
    /// Adds <paramref name="amount"/> coins to <paramref name="account"/> using checked <see cref="long"/> bounds
    /// (<c>0..int.MaxValue</c>). Returns <c>false</c> without modifying the account when <paramref name="amount"/> is
    /// negative, <paramref name="coinType"/> is undefined, or the resulting balance would fall outside <c>0..int.MaxValue</c>.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="coinType">The coin type.</param>
    /// <param name="amount">The non-negative amount to add.</param>
    /// <returns><c>true</c> if the balance was updated; otherwise <c>false</c>.</returns>
    public static bool TryAddCashShopCoins(this Account account, CashShopCoinType coinType, int amount)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (amount < 0 || !Enum.IsDefined(coinType))
        {
            return false;
        }

        var next = (long)account.GetCashShopCoins(coinType) + amount;
        if (next is < 0 or > int.MaxValue)
        {
            return false;
        }

        account.SetCashShopCoins(coinType, (int)next);
        return true;
    }

    /// <summary>
    /// Subtracts <paramref name="amount"/> coins from <paramref name="account"/> using checked <see cref="long"/> bounds
    /// (<c>0..int.MaxValue</c>). Returns <c>false</c> without modifying the account when <paramref name="amount"/> is
    /// negative, <paramref name="coinType"/> is undefined, or the account does not hold enough coins.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="coinType">The coin type.</param>
    /// <param name="amount">The non-negative amount to subtract.</param>
    /// <returns><c>true</c> if the balance was updated; otherwise <c>false</c>.</returns>
    public static bool TrySubtractCashShopCoins(this Account account, CashShopCoinType coinType, int amount)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (amount < 0 || !Enum.IsDefined(coinType))
        {
            return false;
        }

        var next = (long)account.GetCashShopCoins(coinType) - amount;
        if (next is < 0 or > int.MaxValue)
        {
            return false;
        }

        account.SetCashShopCoins(coinType, (int)next);
        return true;
    }

    /// <summary>
    /// Creates a pending (unapplied) ledger <see cref="CashShopCoinGrant"/> for <paramref name="accountId"/>
    /// without mutating any account entity directly.
    /// </summary>
    internal static CashShopCoinGrant CreatePendingCoinGrant(
        IContext context,
        Guid accountId,
        CashShopCoinType coinType,
        int amount,
        CashShopBalanceReason reason,
        string grantedBy,
        string referencePrefix,
        string? otherCharacter = null,
        string? exactReference = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!Enum.IsDefined(coinType) || !Enum.IsDefined(reason) || amount <= 0)
        {
            throw new ArgumentException("Invalid pending coin grant currency, reason, or amount.");
        }

        var grant = context.CreateNew<CashShopCoinGrant>();
        grant.AccountId = accountId;
        grant.CoinType = coinType;
        grant.Amount = amount;
        grant.CreatedAt = DateTime.UtcNow;
        grant.AppliedAt = null;
        grant.GrantedBy = grantedBy;
        grant.Reference = string.IsNullOrWhiteSpace(exactReference) ? $"{referencePrefix}:{Guid.NewGuid():N}" : exactReference;
        grant.Reason = CashShopBalanceReceipt.Describe(reason, otherCharacter);
        return grant;
    }

    /// <summary>
    /// Restores <paramref name="amount"/> coins to <paramref name="account"/> when it fits within <c>0..int.MaxValue</c>;
    /// otherwise records a pending ledger <see cref="CashShopCoinGrant"/> so the refund is never wrapped or dropped.
    /// </summary>
    internal static bool TryRestoreOrQueueCashShopCoins(
        IContext? context,
        Account account,
        CashShopCoinType coinType,
        int amount,
        CashShopBalanceReason reason,
        string grantedBy,
        string referencePrefix,
        string? otherCharacter = null,
        ILogger? logger = null,
        string? exactReference = null)
    {
        if (amount <= 0)
        {
            return amount == 0;
        }

        if (account.TryAddCashShopCoins(coinType, amount))
        {
            return true;
        }

        if (context is null)
        {
            logger?.LogError(
                "Could not restore {Amount} {CoinType} to account {AccountId} without exceeding int.MaxValue, and no persistence context was provided to queue a pending refund grant ({ReferencePrefix}).",
                amount,
                coinType,
                account.GetId(),
                referencePrefix);
            return false;
        }

        CreatePendingCoinGrant(context, account.GetId(), coinType, amount, reason, grantedBy, referencePrefix, otherCharacter, exactReference);
        return false;
    }

    /// <summary>Applies one owned grant once in a tracked context, including a retry after an uncertain save.</summary>
    /// <param name="account">The owning account.</param>
    /// <param name="grant">The grant returned by persistence, which may already be marked in its change tracker.</param>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <returns>
    /// Whether this call applied the balance change; the caller still saves account and marker together. A grant
    /// which would take the balance above <see cref="int.MaxValue"/> isn't applied and stays waiting.
    /// </returns>
    public static bool TryApplyCashShopCoinGrant(this Account account, CashShopCoinGrant grant, DateTime nowUtc)
    {
        if (grant.AppliedAt is not null || grant.AccountId != account.GetId() || !Enum.IsDefined(grant.CoinType))
        {
            return false;
        }

        var balance = (long)account.GetCashShopCoins(grant.CoinType) + grant.Amount;
        if (balance > int.MaxValue)
        {
            // A balance holds at most int.MaxValue coins. The grant isn't cut to fit: it waits, whole, until the
            // player has spent enough for it to fit.
            return false;
        }

        account.SetCashShopCoins(grant.CoinType, (int)Math.Max(balance, 0));
        grant.AppliedAt = nowUtc;
        return true;
    }

    /// <summary>
    /// Applies the pending coin grants to the balances of the account of the player,
    /// and marks them as applied in the same save.
    /// </summary>
    /// <remarks>
    /// A negative grant takes coins, but the balance doesn't go below zero.
    /// If the save fails, the changes stay in the context of the player and are committed by its next save.
    /// </remarks>
    /// <param name="player">The player.</param>
    /// <returns>A value task which completes when the grants are applied.</returns>
    public static async ValueTask ApplyPendingCashShopCoinGrantsAsync(this Player player)
    {
        if (player.Account is not { } account)
        {
            return;
        }

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            // The grants are stored on their own, so they can wait. Applying them saves the player, too.
            if (player.OfferedItems.TryPostpone("coins", player.ApplyPendingCashShopCoinGrantsAsync))
            {
                return;
            }

            var settledShared = 0;
            if (SharedAccountStore.Current is { } sharedStore)
            {
                settledShared = await Seasons.SeasonSharedAccounts.ApplyPendingGrantsAsync(sharedStore, player, DateTime.UtcNow).ConfigureAwait(false);
                if (settledShared > 0)
                {
                    player.Logger.LogInformation("Applied {count} shared pending cash shop coin grant(s) to {player}.", settledShared, player);
                }
            }

            var grants = await player.PersistenceContext.GetPendingCashShopCoinGrantsAsync(account.GetId()).ConfigureAwait(false);
            if (grants.Count == 0 && settledShared == 0)
            {
                return;
            }

            var now = DateTime.UtcNow;
            foreach (var grant in grants)
            {
                if (!Enum.IsDefined(grant.CoinType))
                {
                    // It stays pending, so it doesn't block the other grants and can be corrected in the database.
                    player.Logger.LogWarning("The coin grant {grant} of player {player} has the unknown coin type {coinType}; it's skipped.", grant.GetId(), player, grant.CoinType);
                    continue;
                }

                if (!account.TryApplyCashShopCoinGrant(grant, now))
                {
                    continue;
                }

                player.Logger.LogInformation(
                    "Applied the grant of {amount} {coinType} to the account of player {player}, reason: {reason}.",
                    grant.Amount,
                    grant.CoinType,
                    player,
                    grant.Reason);
            }

            await player.SaveProgressAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
    }
}
