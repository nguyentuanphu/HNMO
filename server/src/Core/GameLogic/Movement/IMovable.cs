// <copyright file="IMovable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

/// <summary>
/// Somebody who can be put to another tile of the map at once.
/// </summary>
public interface IMovable : ILocateable
{
    /// <summary>Puts it to a tile.</summary>
    /// <param name="target">The tile.</param>
    /// <returns>The task.</returns>
    ValueTask MoveAsync(Point target);
}
