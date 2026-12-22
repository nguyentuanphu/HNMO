// <copyright file="ICastleSiegeJoinSidePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

using HNMO.DataModel.Configuration;

/// <summary>
/// Shows the own side in the castle siege.
/// </summary>
public interface ICastleSiegeJoinSidePlugIn : IViewPlugIn
{
    /// <summary>Shows the side.</summary>
    /// <param name="side">The side.</param>
    /// <returns>The task.</returns>
    ValueTask ShowJoinSideAsync(CastleSiegeJoinSide side);
}
