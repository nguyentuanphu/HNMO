// <copyright file="ICastleSiegeHuntZoneResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows results at the hunting zone.
/// </summary>
public interface ICastleSiegeHuntZoneResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result of opening or closing the zone for guests.</summary>
    /// <param name="result">The result.</param>
    /// <param name="isPublic">If set to <c>true</c>, guests can enter.</param>
    /// <returns>The task.</returns>
    ValueTask ShowEntranceSettingResultAsync(CastleSiegeRequestResult result, bool isPublic);

    /// <summary>Shows whether the player gets in.</summary>
    /// <param name="success">If set to <c>true</c>, it succeeded.</param>
    /// <returns>The task.</returns>
    ValueTask ShowEnterResultAsync(bool success);
}
