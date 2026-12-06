// <copyright file="PlugInPages.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;

/// <summary>
/// The plug-ins which have their own page besides the switch on the Plugins list (#506 Phase 2, i047), so that the
/// Plugins list can link there.
/// </summary>
public static class PlugInPages
{
    private static readonly IReadOnlyDictionary<Guid, string> Routes = new Dictionary<Guid, string>
    {
        [typeof(GoblinPointsForPlayTimePlugIn).GUID] = "coins-currencies",
        [typeof(PlayerShopCurrenciesFeaturePlugIn).GUID] = "coins-currencies",
        [typeof(StatResetFeaturePlugIn).GUID] = "stat-reset",
        [typeof(MonsterAttributeScaler).GUID] = "monster-strength",
        [typeof(ServerAnnouncementsPlugIn).GUID] = "server-announcements",
        [typeof(MaximumConnectionsPerIpPlugIn).GUID] = "connection-limits",
        [typeof(LoginTimeoutPlugIn).GUID] = "connection-limits",
    };

    /// <summary>Gets every plug-in with its own page and the page's route.</summary>
    public static IReadOnlyDictionary<Guid, string> All => Routes;

    /// <summary>Gets the route of a plug-in's own page.</summary>
    /// <param name="plugInTypeId">The plug-in's type id.</param>
    /// <returns>The route, or <c>null</c> when it has none.</returns>
    public static string? For(Guid plugInTypeId) => Routes.TryGetValue(plugInTypeId, out var route) ? route : null;
}
