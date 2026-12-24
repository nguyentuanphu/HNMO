// <copyright file="SkillPush.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Skills;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>The rule of skills which push their target away from the attacker.</summary>
public static class SkillPush
{
    /// <summary>The distance of Earthshake.</summary>
    public const int EarthshakeDistance = 3;

    private const int MasteryDistance = 2;

    /// <summary>Gets the position of a pushed target. The direction is only drawn if both stand on the same tile.</summary>
    /// <param name="attacker">The position of the attacker.</param>
    /// <param name="target">The position of the target.</param>
    /// <param name="distance">The number of tiles.</param>
    /// <param name="terrain">The terrain.</param>
    /// <param name="random">The random source.</param>
    /// <param name="isKeptOutOfSafezone">Whether the push also ends before a tile of the safezone.</param>
    /// <returns>The new position.</returns>
    /// <remarks>Assumptions: the target moves in the direction from the attacker to it, and the push ends at the border of the map or before the first tile which can't be walked on.</remarks>
    public static Point GetPosition(Point attacker, Point target, int distance, GameMapTerrain terrain, IRandomizer random, bool isKeptOutOfSafezone = false)
    {
        var direction = attacker == target ? (Direction)random.NextInt(1, 9) : attacker.GetDirectionTo(target);
        var (stepX, stepY) = GetStep(direction);
        for (var i = 0; i < distance; i++)
        {
            var (x, y) = (target.X + stepX, target.Y + stepY);
            if (x is < byte.MinValue or > byte.MaxValue || y is < byte.MinValue or > byte.MaxValue || !terrain.WalkMap[x, y] || (isKeptOutOfSafezone && terrain.SafezoneMap[x, y]))
            {
                break;
            }

            target = new((byte)x, (byte)y);
        }

        return target;
    }

    /// <summary>Gets the position of a target after Pollution or the mastery of Twisting Slash, which push it with a chance.</summary>
    /// <param name="attacker">The position of the attacker.</param>
    /// <param name="target">The position of the target.</param>
    /// <param name="chance">The chance of the attacker to move targets.</param>
    /// <param name="terrain">The terrain.</param>
    /// <param name="random">The random source.</param>
    /// <returns>The new position, or the old one if it isn't pushed.</returns>
    /// <remarks>Assumption: on the same tile the direction is drawn, as for Earthshake.</remarks>
    public static Point GetPositionByChance(Point attacker, Point target, float chance, GameMapTerrain terrain, IRandomizer random)
        => random.NextRandomBool((double)chance) ? GetPosition(attacker, target, MasteryDistance, terrain, random) : target;

    /// <summary>Gets the next tile in a direction.</summary>
    /// <param name="direction">The direction.</param>
    /// <returns>The differences of the coordinates.</returns>
    internal static (int X, int Y) GetStep(Direction direction) => direction switch
    {
        Direction.West => (-1, -1),
        Direction.SouthWest => (0, -1),
        Direction.South => (1, -1),
        Direction.SouthEast => (1, 0),
        Direction.East => (1, 1),
        Direction.NorthEast => (0, 1),
        Direction.North => (-1, 1),
        _ => (-1, 0),
    };
}
