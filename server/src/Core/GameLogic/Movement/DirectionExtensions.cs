// <copyright file="DirectionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>
/// Calculates directions between tiles.
/// </summary>
public static class DirectionExtensions
{
    /// <summary>Gets the direction which comes closest to the line between two tiles at any distance.</summary>
    /// <param name="from">The first tile.</param>
    /// <param name="to">The second tile.</param>
    /// <returns>The direction; <see cref="Direction.Undefined"/> for the same tile.</returns>
    public static Direction GetDirectionTo(this Point from, Point to)
    {
        if (from == to)
        {
            return Direction.Undefined;
        }

        var angle = Math.Atan2(to.Y - from.Y, to.X - from.X) + Math.PI;
        return (Convert.ToInt32(angle / (Math.PI / 4)) % 8) switch
        {
            0 => Direction.NorthWest,
            1 => Direction.West,
            2 => Direction.SouthWest,
            3 => Direction.South,
            4 => Direction.SouthEast,
            5 => Direction.East,
            6 => Direction.NorthEast,
            _ => Direction.North,
        };
    }
}
