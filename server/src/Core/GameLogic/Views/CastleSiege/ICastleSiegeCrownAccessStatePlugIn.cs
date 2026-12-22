// <copyright file="ICastleSiegeCrownAccessStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows how far the own attempt to take the crown is.
/// </summary>
public interface ICastleSiegeCrownAccessStatePlugIn : IViewPlugIn
{
    /// <summary>Shows the state.</summary>
    /// <param name="state">The state.</param>
    /// <param name="accumulatedTime">How long the attempt has lasted.</param>
    /// <returns>The task.</returns>
    ValueTask ShowCrownAccessStateAsync(CastleSiegeCrownAccessState state, TimeSpan accumulatedTime);
}
