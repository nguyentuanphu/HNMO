// <copyright file="SharedCoinBalanceMath.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using HNMO.DataModel.Configuration;

/// <summary>Shared clamping, overflow-safe addition, and daily-grant reference helpers for <see cref="ISharedAccountStore"/> implementations.</summary>
public static class SharedCoinBalanceMath
{
    /// <summary>Applies <paramref name="change"/> to <paramref name="current"/>, clamping each balance into <c>[0, int.MaxValue]</c>.</summary>
    /// <param name="current">Current balances.</param>
    /// <param name="change">Signed delta to apply.</param>
    /// <returns>The clamped resulting balances.</returns>
    public static CoinBalances ApplyClamped(CoinBalances current, CoinBalances change)
        => new(
            ClampAdd(current.WCoinC, change.WCoinC),
            ClampAdd(current.WCoinP, change.WCoinP),
            ClampAdd(current.GoblinPoints, change.GoblinPoints));

    /// <summary>Attempts to add a single grant <paramref name="amount"/> of <paramref name="coinType"/> without overflowing <see cref="int.MaxValue"/> or going negative.</summary>
    /// <param name="current">Current balances.</param>
    /// <param name="coinType">Coin currency type.</param>
    /// <param name="amount">Grant amount.</param>
    /// <param name="updated">Resulting balances when accepted.</param>
    /// <param name="delta">Applied delta when accepted.</param>
    /// <returns><c>true</c> if the grant fits; <c>false</c> if the balance would overflow <see cref="int.MaxValue"/>.</returns>
    public static bool TryApplyGrant(CoinBalances current, CashShopCoinType coinType, int amount, out CoinBalances updated, out CoinBalances delta)
    {
        updated = current;
        delta = default;
        if (amount < 0)
        {
            return false;
        }

        switch (coinType)
        {
            case CashShopCoinType.WCoinC:
                if ((long)current.WCoinC + amount > int.MaxValue)
                {
                    return false;
                }

                updated = current with { WCoinC = current.WCoinC + amount };
                delta = new CoinBalances(amount, 0, 0);
                return true;
            case CashShopCoinType.WCoinP:
                if ((long)current.WCoinP + amount > int.MaxValue)
                {
                    return false;
                }

                updated = current with { WCoinP = current.WCoinP + amount };
                delta = new CoinBalances(0, amount, 0);
                return true;
            case CashShopCoinType.GoblinPoints:
                if ((long)current.GoblinPoints + amount > int.MaxValue)
                {
                    return false;
                }

                updated = current with { GoblinPoints = current.GoblinPoints + amount };
                delta = new CoinBalances(0, 0, amount);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Builds the canonical idempotency reference for a daily grant.</summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="hostDay">The host day identifier.</param>
    /// <param name="loginName">The account login name.</param>
    /// <param name="coinType">The coin currency type.</param>
    /// <returns>The normalized unique grant reference string.</returns>
    public static string BuildDailyGrantReference(string? realm, string hostDay, string loginName, CashShopCoinType coinType)
    {
        var resolvedRealm = SharedCoinRealm.Resolve(realm);
        return $"daily:{resolvedRealm}:{hostDay.Trim()}:{loginName.Trim().ToLowerInvariant()}:{coinType}";
    }

    /// <summary>Builds the canonical idempotency reference for an account-wide grant shared across all seasons.</summary>
    /// <param name="hostKey">The account-wide grant key (for example, a date or event key).</param>
    /// <param name="loginName">The account login name.</param>
    /// <param name="coinType">The coin currency type.</param>
    /// <returns>The normalized unique grant reference string.</returns>
    public static string BuildAccountGrantReference(string hostKey, string loginName, CashShopCoinType coinType)
        => $"account:{hostKey.Trim()}:{loginName.Trim().ToLowerInvariant()}:{coinType}";

    private static int ClampAdd(int current, int delta)
    {
        var sum = (long)current + delta;
        if (sum < 0)
        {
            return 0;
        }

        return sum > int.MaxValue ? int.MaxValue : (int)sum;
    }
}
