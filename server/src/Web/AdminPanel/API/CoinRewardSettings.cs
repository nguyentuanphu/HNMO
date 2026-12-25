// <copyright file="CoinRewardSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.Persistence;

/// <summary>Whether this season gives coins, for the pages and the website; the game asks <c>MissionCoinGranter.CoinRewardsAllowed</c>.</summary>
internal static class CoinRewardSettings
{
    /// <summary>Reads whether the season's cash shop is on.</summary>
    /// <param name="persistence">The persistence context provider.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c>, when the host turned it off or may not use it; it's on without a saved row, like every plug-in.</returns>
    public static async Task<bool> AreCoinsGivenAsync(IPersistenceContextProvider persistence, CancellationToken cancellationToken = default)
    {
        if (!HubFeatureGate.Default.IsFeatureAllowed("payments-vip:cashshop"))
        {
            return false;
        }

        var (exists, isActive, _) = await PlugInSettings.ReadStoredAsync<CashShopSettings>(persistence, typeof(CashShopFeaturePlugIn), cancellationToken).ConfigureAwait(false);
        return !exists || isActive;
    }
}
