// <copyright file="AccountValuables.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;

/// <summary>Coins, VIP time, unlocks and Zen may have been bought or earned, so an account which has any is never cleaned up.</summary>
internal static class AccountValuables
{
    /// <summary>
    /// Whether the account has Zen, VIP time, coins, a bought unlock, or coins which wait for its next sign-in. The welcome coins of an account which
    /// never signed in don't count: every new account gets them.
    /// </summary>
    public static async ValueTask<bool> HasAnyAsync(IPlayerContext context, Account account, CancellationToken cancellationToken)
        => account.Vault?.Money > 0
            || account.AttributeGrants.Any(grant => grant.IsValidAt(DateTime.UtcNow))
            || account.IsVaultExtended || account.UnlockedCharacterClasses?.Count > 0
            || account.WCoinC > 0 || account.WCoinP > 0 || account.GoblinPoints > 0
            || (await context.GetPendingCashShopCoinGrantsAsync(account.GetId(), cancellationToken).ConfigureAwait(false))
                .Any(grant => grant.Reference?.StartsWith(WelcomeCoins.ReferencePrefix, StringComparison.Ordinal) != true);
}
