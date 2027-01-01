// <copyright file="HostFeatureMap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Integrity;

/// <summary>Which pages, operations and features of the server belong to a function of <see cref="HostFeatureKeys"/>.</summary>
/// <remarks>
/// Only what stops with the function is here. A page which edits game data is closed, but what it set before stays in the
/// game, so its feature isn't in <see cref="Features"/>. Protection against cheats and duplicated items is never held back.
/// </remarks>
public static class HostFeatureMap
{
    /// <summary>Gets the function of each feature of <see cref="FeatureGateCatalog"/> which stops with it.</summary>
    public static IReadOnlyDictionary<string, string> Features => HostFeatureIds.Keys;

    /// <summary>
    /// Gets the features which hold goods or coins of players. When this host may not use them any more they are closed, not
    /// turned off: nothing new begins, but what is in them can be ended, taken back or used up, and their timers go on.
    /// </summary>
    public static IReadOnlySet<string> ClosingFeatures { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "payments-vip:bank-topups",
        "payments-vip:cashshop",
        "payments-vip:market",
        "payments-vip:escrow",
    };

    /// <summary>Gets the function of each admin page which closes with it, besides the pages of <see cref="Features"/>.</summary>
    public static IReadOnlyDictionary<string, string> Routes { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["payments"] = HostFeatureKeys.CoinTopUp,
        ["world-editor"] = HostFeatureKeys.GameDataEditing,
        ["map-editor"] = HostFeatureKeys.GameDataEditing,
        ["terrain-editor"] = HostFeatureKeys.GameDataEditing,
        ["item-definitions"] = HostFeatureKeys.GameDataEditing,
        ["edit-item-drops"] = HostFeatureKeys.GameDataEditing,
        ["edit-config-grid"] = HostFeatureKeys.GameDataEditing,
        ["edit-config"] = HostFeatureKeys.GameDataEditing,
        ["fixed-options"] = HostFeatureKeys.GameDataEditing,
        ["talismans"] = HostFeatureKeys.GameDataEditing,
        ["leftovers"] = HostFeatureKeys.GameDataEditing,
        ["vault-chaos-rewards"] = HostFeatureKeys.GameDataEditing,
        ["merchants"] = HostFeatureKeys.GameDataEditing,
        ["monster-strength"] = HostFeatureKeys.GameDataEditing,
        ["duplicate-items"] = HostFeatureKeys.DuplicateItemsPage,
        ["activity-log"] = HostFeatureKeys.ActivityHistory,
        ["economy-dashboard"] = HostFeatureKeys.Charts,
        ["auction"] = HostFeatureKeys.ItemAuction,
        ["api-keys"] = HostFeatureKeys.ApiKeys,
        ["management-devices"] = HostFeatureKeys.RemoteControl,
        ["difficulty"] = HostFeatureKeys.Rates,
        ["rate-tuning"] = HostFeatureKeys.Rates,
        ["events"] = HostFeatureKeys.OwnEvents,
        ["gift-box"] = HostFeatureKeys.Gifts,
        ["gift-codes"] = HostFeatureKeys.Gifts,
        ["castle-siege"] = HostFeatureKeys.CastleSiege,
    };

    /// <summary>Gets the function of each operation which is refused with it, besides the operations of <see cref="Features"/>.</summary>
    public static IReadOnlyDictionary<string, string> Operations { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["merchant_shop_save"] = HostFeatureKeys.GameDataEditing,
        ["drops_update"] = HostFeatureKeys.GameDataEditing,
        ["spawns_update"] = HostFeatureKeys.GameDataEditing,
        ["rates_set"] = HostFeatureKeys.Rates,
        ["events_start"] = HostFeatureKeys.OwnEvents,
        ["events_schedule"] = HostFeatureKeys.OwnEvents,
        ["gift_box_send"] = HostFeatureKeys.Gifts,
        ["gift_code_save"] = HostFeatureKeys.Gifts,
        ["gm_manager_assign"] = HostFeatureKeys.AdminTeam,
    };

    /// <summary>Gets the function a page belongs to.</summary>
    /// <param name="route">The normalized route.</param>
    /// <returns>The key; <c>null</c> when the page is open to every host.</returns>
    public static string? KeyOfRoute(string route)
    {
        ArgumentNullException.ThrowIfNull(route);
        var slash = route.IndexOf('/', StringComparison.Ordinal);
        return Routes.TryGetValue(slash < 0 ? route : route[..slash], out var key) ? key : null;
    }
}
