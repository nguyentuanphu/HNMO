// <copyright file="ICastleSiegeHuntZoneGuardInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows the dialog of the guard at the hunting zone.
/// </summary>
public interface ICastleSiegeHuntZoneGuardInfoPlugIn : IViewPlugIn
{
    /// <summary>Shows the rights and prices.</summary>
    /// <param name="accessType">The rights of the player.</param>
    /// <param name="isPublic">If set to <c>true</c>, guests can enter.</param>
    /// <param name="currentPrice">The current price for guests.</param>
    /// <param name="maximumPrice">The highest price.</param>
    /// <param name="priceStep">The steps in which the price changes.</param>
    /// <returns>The task.</returns>
    ValueTask ShowHuntZoneGuardInfoAsync(CastleSiegeHuntZoneAccessType accessType, bool isPublic, int currentPrice, int maximumPrice, int priceStep);
}
