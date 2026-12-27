// <copyright file="SeasonPanels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>Computes direct Admin Panel URLs and availability across realms (§5.6).</summary>
public static class SeasonPanels
{
    /// <summary>Determines whether a realm panel link is enabled.</summary>
    /// <param name="isSeasonEnabled">Whether <c>HnmoSeasonInstance.IsEnabled</c> is true.</param>
    /// <param name="isCurrent">Whether the realm is the current instance.</param>
    /// <returns><c>true</c> if enabled.</returns>
    public static bool IsPanelEnabled(bool isSeasonEnabled, bool isCurrent)
        => isSeasonEnabled || isCurrent;

    /// <summary>Computes the direct loopback Admin Panel port for a realm offset.</summary>
    /// <param name="baseAdminPort">The base Admin Panel port.</param>
    /// <param name="offset">The realm port offset.</param>
    /// <returns>The realm Admin Panel port.</returns>
    public static int GetDirectPort(int baseAdminPort, int offset)
        => baseAdminPort + offset;
}
