// <copyright file="ClassicOptInMigration.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.Vip;

/// <summary>
/// One-time migration for Classic 0.97d: a server that was already using Item Market, Escrow, or VIP
/// before the update keeps that function switched on (<c>ClassicOptIn = true</c>). Afterwards the
/// host's choice is never overwritten again.
/// </summary>
public static class ClassicOptInMigration
{
    private static readonly ConcurrentDictionary<Guid, bool> UncertainPlugIns = new();

    /// <summary>Records whether the startup migration for <paramref name="plugInTypeId"/> failed or was uncertain.</summary>
    /// <param name="plugInTypeId">The plug-in type GUID.</param>
    /// <param name="uncertain"><see langword="true"/> when startup check failed/could not persist; <see langword="false"/> to clear.</param>
    public static void SetUncertain(Guid plugInTypeId, bool uncertain)
    {
        if (uncertain)
        {
            UncertainPlugIns[plugInTypeId] = true;
        }
        else
        {
            UncertainPlugIns.TryRemove(plugInTypeId, out _);
        }
    }

    /// <summary>Gets whether the startup migration for <paramref name="plugInTypeId"/> failed or was uncertain.</summary>
    /// <param name="plugInTypeId">The plug-in type GUID.</param>
    /// <returns><see langword="true"/> if uncertain (fail-open: keep feature ON for this server).</returns>
    public static bool IsUncertain(Guid plugInTypeId) => UncertainPlugIns.ContainsKey(plugInTypeId);

    /// <summary>Clears all recorded migration uncertainty flags (for tests).</summary>
    public static void ClearUncertain() => UncertainPlugIns.Clear();

    /// <summary>
    /// Single source of truth for whether a host-toggleable feature is allowed on the given realm.
    /// Once <paramref name="classicOptInMigrated"/> is <see langword="true"/>, the host's explicit
    /// <paramref name="classicOptIn"/> choice always wins immediately even if a later startup check fails.
    /// </summary>
    /// <param name="plugInTypeId">The plug-in type GUID.</param>
    /// <param name="isClassic">Whether the realm runs Classic 0.97d.</param>
    /// <param name="classicOptIn">The stored Classic opt-in flag.</param>
    /// <param name="classicOptInMigrated">Whether the host explicitly chose or migration completed.</param>
    /// <returns><see langword="true"/> if allowed on this realm.</returns>
    public static bool IsAllowedForRealm(Guid plugInTypeId, bool isClassic, bool classicOptIn, bool classicOptInMigrated)
        => !isClassic || classicOptIn || (!classicOptInMigrated && IsUncertain(plugInTypeId));

    /// <summary>Single source of truth for Item Market on the given realm.</summary>
    /// <param name="config">The market configuration.</param>
    /// <param name="isClassic">Whether the realm runs Classic 0.97d.</param>
    /// <returns><see langword="true"/> if Market is allowed on this realm.</returns>
    public static bool IsAllowedForRealm(MarketConfiguration? config, bool isClassic)
        => IsAllowedForRealm(typeof(MarketPlugIn).GUID, isClassic, config?.ClassicOptIn ?? false, config?.ClassicOptInMigrated ?? false);

    /// <summary>Single source of truth for Escrow on the given realm.</summary>
    /// <param name="config">The escrow configuration.</param>
    /// <param name="isClassic">Whether the realm runs Classic 0.97d.</param>
    /// <returns><see langword="true"/> if Escrow is allowed on this realm.</returns>
    public static bool IsAllowedForRealm(EscrowConfiguration? config, bool isClassic)
        => IsAllowedForRealm(typeof(EscrowContractsPlugIn).GUID, isClassic, config?.ClassicOptIn ?? false, config?.ClassicOptInMigrated ?? false);

    /// <summary>Single source of truth for VIP on the given realm.</summary>
    /// <param name="config">The VIP configuration.</param>
    /// <param name="isClassic">Whether the realm runs Classic 0.97d.</param>
    /// <returns><see langword="true"/> if VIP is allowed on this realm.</returns>
    public static bool IsAllowedForRealm(VipConfiguration? config, bool isClassic)
        => IsAllowedForRealm(typeof(VipPlugIn).GUID, isClassic, config?.ClassicOptIn ?? false, config?.ClassicOptInMigrated ?? false);

    /// <summary>
    /// When a Classic server reads shared VIP settings whose <c>ClassicOptInMigrated</c> mark is not set yet,
    /// preserves Classic's own local <c>ClassicOptIn</c> and <c>ClassicOptInMigrated</c> values so the game and website agree.
    /// </summary>
    /// <param name="sharedJson">The shared VIP JSON payload.</param>
    /// <param name="localJson">Classic's local VIP JSON payload.</param>
    /// <returns>The effective JSON payload for Classic.</returns>
    public static string? PreserveLocalClassicOptInIfSharedUnmigrated(string? sharedJson, string? localJson)
    {
        if (string.IsNullOrWhiteSpace(sharedJson) || string.IsNullOrWhiteSpace(localJson))
        {
            return sharedJson;
        }

        if (JsonNode.Parse(sharedJson) is not JsonObject sharedObj
            || JsonNode.Parse(localJson) is not JsonObject localObj)
        {
            return sharedJson;
        }

        var sharedMigrated = sharedObj.FirstOrDefault(p => string.Equals(p.Key, "ClassicOptInMigrated", StringComparison.OrdinalIgnoreCase)).Value?.GetValue<bool>() is true;
        if (sharedMigrated)
        {
            return sharedJson;
        }

        foreach (var propName in new[] { "ClassicOptIn", "ClassicOptInMigrated" })
        {
            var localEntry = localObj.FirstOrDefault(p => string.Equals(p.Key, propName, StringComparison.OrdinalIgnoreCase));
            if (localEntry.Key is null)
            {
                continue;
            }

            var existingKey = sharedObj.FirstOrDefault(p => string.Equals(p.Key, propName, StringComparison.OrdinalIgnoreCase)).Key ?? propName;
            sharedObj[existingKey] = localEntry.Value?.DeepClone();
        }

        return sharedObj.ToJsonString();
    }
    /// <summary>Applies the one-time migration for Item Market.</summary>
    /// <param name="config">The market configuration.</param>
    /// <param name="isClassic">Whether the realm runs Classic 0.97d.</param>
    /// <param name="hasActiveUse">Whether active listings, deliveries, or payouts exist.</param>
    /// <returns><see langword="true"/> when the configuration changed and should be saved.</returns>
    public static bool ApplyOnce(MarketConfiguration config, bool isClassic, bool hasActiveUse)
    {
        if (!isClassic || config.ClassicOptInMigrated)
        {
            return false;
        }

        config.ClassicOptInMigrated = true;
        if (hasActiveUse && !config.ClassicOptIn)
        {
            config.ClassicOptIn = true;
        }

        return true;
    }

    /// <summary>Applies the one-time migration for Escrow.</summary>
    /// <param name="config">The escrow configuration.</param>
    /// <param name="isClassic">Whether the realm runs Classic 0.97d.</param>
    /// <param name="hasActiveUse">Whether open contracts, owed deliveries, or trade credits exist.</param>
    /// <returns><see langword="true"/> when the configuration changed and should be saved.</returns>
    public static bool ApplyOnce(EscrowConfiguration config, bool isClassic, bool hasActiveUse)
    {
        if (!isClassic || config.ClassicOptInMigrated)
        {
            return false;
        }

        config.ClassicOptInMigrated = true;
        if (hasActiveUse && !config.ClassicOptIn)
        {
            config.ClassicOptIn = true;
        }

        return true;
    }

    /// <summary>Applies the one-time migration for VIP.</summary>
    /// <param name="config">The VIP configuration.</param>
    /// <param name="isClassic">Whether the realm runs Classic 0.97d.</param>
    /// <param name="hasActiveUse">Whether any account currently has active paid VIP time.</param>
    /// <returns><see langword="true"/> when the configuration changed and should be saved.</returns>
    public static bool ApplyOnce(VipConfiguration config, bool isClassic, bool hasActiveUse)
    {
        if (!isClassic || config.ClassicOptInMigrated)
        {
            return false;
        }

        config.ClassicOptInMigrated = true;
        if (hasActiveUse && !config.ClassicOptIn)
        {
            config.ClassicOptIn = true;
        }

        return true;
    }
}
