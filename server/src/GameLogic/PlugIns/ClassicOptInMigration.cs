// <copyright file="ClassicOptInMigration.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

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
