// <copyright file="ICastleSiegeCrownAccessStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows how far the crown is taken.
/// </summary>
public interface ICastleSiegeCrownAccessStatePlugIn : IViewPlugIn
{
    /// <summary>Shows the state.</summary>
    /// <param name="state">The state.</param>
    /// <param name="accumulatedTime">The time for which the crown has been held so far. It goes on from earlier attempts.</param>
    /// <returns>The task.</returns>
    ValueTask ShowCrownAccessStateAsync(CastleSiegeCrownAccessState state, TimeSpan accumulatedTime);
}
