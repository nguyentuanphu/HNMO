// <copyright file="AccountCoins.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;

/// <summary>Coins may have been bought, so an account with coins is never cleaned up.</summary>
internal static class AccountCoins
{
    /// <summary>
    /// Whether the account has coins, or coins which wait for its next sign-in. The welcome coins of an account which
    /// never signed in don't count: every new account gets them.
    /// </summary>
    public static async ValueTask<bool> HasAnyAsync(IPlayerContext context, Account account, CancellationToken cancellationToken)
        => account.WCoinC > 0 || account.WCoinP > 0 || account.GoblinPoints > 0
            || (await context.GetPendingCashShopCoinGrantsAsync(account.GetId(), cancellationToken).ConfigureAwait(false))
                .Any(grant => grant.Reference?.StartsWith(WelcomeCoins.ReferencePrefix, StringComparison.Ordinal) != true);
}
