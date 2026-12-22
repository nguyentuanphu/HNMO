// <copyright file="ILocateable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

/// <summary>
/// Something which has a place on a map.
/// </summary>
public interface ILocateable : IIdentifiable
{
    /// <summary>Gets the map, or <c>null</c> while it isn't on any.</summary>
    GameMap? CurrentMap { get; }

    /// <summary>Gets or sets the place on the map. Only the map and the steps of a walk change it.</summary>
    Point Position { get; set; }
}
