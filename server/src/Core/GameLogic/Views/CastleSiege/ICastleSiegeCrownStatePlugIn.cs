// <copyright file="ICastleSiegeCrownStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows whether the crown can be taken.
/// </summary>
public interface ICastleSiegeCrownStatePlugIn : IViewPlugIn
{
    /// <summary>Shows the state.</summary>
    /// <param name="isAvailable">If set to <c>true</c>, the crown can be taken.</param>
    /// <returns>The task.</returns>
    ValueTask ShowCrownStateAsync(bool isAvailable);
}
