// <copyright file="IShowMoneyDropPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

using HNMO.Pathfinding;

/// <summary>
/// Shows money on the ground.
/// </summary>
public interface IShowMoneyDropPlugIn : IViewPlugIn
{
    /// <summary>Shows an amount of money.</summary>
    /// <param name="itemId">The number of the money on the map.</param>
    /// <param name="isFreshDrop">If set to <c>true</c>, it was dropped just now.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="point">The place on the map.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMoneyAsync(ushort itemId, bool isFreshDrop, uint amount, Point point);
}
