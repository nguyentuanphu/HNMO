// <copyright file="ClassicOptInMigration.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Concurrent;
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
