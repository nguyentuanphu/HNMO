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

    /// <summary>Gets the next tile in a direction.</summary>
    /// <param name="from">The tile.</param>
    /// <param name="direction">The direction.</param>
    /// <returns>The next tile; the same one if there is no such direction.</returns>
    public static Point CalculateTargetPoint(this Point from, Direction direction)
    {
        var (x, y) = direction switch
        {
            Direction.West => (-1, -1),
            Direction.SouthWest => (0, -1),
            Direction.South => (1, -1),
            Direction.SouthEast => (1, 0),
            Direction.East => (1, 1),
            Direction.NorthEast => (0, 1),
            Direction.North => (-1, 1),
            Direction.NorthWest => (-1, 0),
            _ => (0, 0),
        };
        return new(unchecked((byte)(from.X + x)), unchecked((byte)(from.Y + y)));
    }
}
