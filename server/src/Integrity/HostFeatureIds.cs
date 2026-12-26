// <copyright file="HostFeatureIds.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System;
using System.Collections.Generic;

/// <summary>
/// Which feature of the feature catalogue belongs to which function of <see cref="HostFeatureKeys"/>. The game servers and
/// the launcher read this one table, so both refuse the same.
/// </summary>
public static class HostFeatureIds
{
    /// <summary>Gets the key of the function by the id of the feature.</summary>
    public static IReadOnlyDictionary<string, string> Keys { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["payments-vip:bank-topups"] = HostFeatureKeys.Bank,
        ["payments-vip:topup-milestones"] = HostFeatureKeys.CoinTopUp,
        ["payments-vip:stripe"] = HostFeatureKeys.CoinTopUp,
        ["payments-vip:test-topup"] = HostFeatureKeys.CoinTopUp,
        ["payments-vip:vip"] = HostFeatureKeys.Vip,
        ["payments-vip:cashshop"] = HostFeatureKeys.CashShop,
        ["payments-vip:market"] = HostFeatureKeys.WebMarket,
        ["payments-vip:escrow"] = HostFeatureKeys.Escrow,
        ["ultimate-autoplay:live-view"] = HostFeatureKeys.LiveView,
        ["ultimate-autoplay:offlevel"] = HostFeatureKeys.OfflineTraining,
        ["scale-bots:ai-bots"] = HostFeatureKeys.Bots,
        ["scale-bots:test-bots"] = HostFeatureKeys.TestBots,
        ["whitelabel-classic:whitelabel-client"] = HostFeatureKeys.OwnBrand,
        ["whitelabel-classic:auto-tunnel"] = HostFeatureKeys.PublicWebAddress,
    };
}
