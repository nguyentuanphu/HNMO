// <copyright file="CoinBalances.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using HNMO.DataModel.Entities;

/// <summary>The three kinds of coins of an account, or a change of them.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
/// <param name="WCoinC">The first kind.</param>
/// <param name="WCoinP">The second kind.</param>
/// <param name="GoblinPoints">The points of the goblin.</param>
public readonly record struct CoinBalances(int WCoinC, int WCoinP, int GoblinPoints)
{
    /// <summary>Gets a value indicating whether there is nothing.</summary>
    public bool IsZero => this == default;

    /// <summary>Gets the difference of two balances.</summary>
    /// <param name="left">The later one.</param>
    /// <param name="right">The earlier one.</param>
    /// <returns>The change.</returns>
    public static CoinBalances operator -(CoinBalances left, CoinBalances right)
        => new(left.WCoinC - right.WCoinC, left.WCoinP - right.WCoinP, left.GoblinPoints - right.GoblinPoints);

    /// <summary>Gets the coins of an account.</summary>
    /// <param name="account">The account.</param>
    /// <returns>The coins.</returns>
    public static CoinBalances Of(Account account) => new(account.WCoinC, account.WCoinP, account.GoblinPoints);

    /// <summary>Gives an account exactly these coins.</summary>
    /// <param name="account">The account.</param>
    public void ApplyTo(Account account)
        => (account.WCoinC, account.WCoinP, account.GoblinPoints) = (this.WCoinC, this.WCoinP, this.GoblinPoints);
}
