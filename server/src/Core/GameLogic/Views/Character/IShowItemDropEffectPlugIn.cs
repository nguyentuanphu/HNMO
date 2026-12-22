// <copyright file="IShowItemDropEffectPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>
/// Shows effects of dropped items.
/// </summary>
public interface IShowItemDropEffectPlugIn : IViewPlugIn
{
    /// <summary>Shows an effect on the map.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="targetCoordinates">The place on the map.</param>
    /// <returns>The task.</returns>
    ValueTask ShowEffectAsync(ItemDropEffect effect, Point targetCoordinates);
}
