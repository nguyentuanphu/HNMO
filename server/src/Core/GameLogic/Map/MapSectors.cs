// <copyright file="MapSectors.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

/// <summary>
/// Divides a map into 8 x 8 square sectors. What a player sees changes with the sectors around them.
/// </summary>
public static class MapSectors
{
    /// <summary>The number of sectors along each side of a map.</summary>
    public const int SectorsPerSide = 8;

    /// <summary>The number of tiles along each side of a sector.</summary>
    public const int SectorSideLength = GameMapTerrain.SideLength / SectorsPerSide;

    /// <summary>The number of tiles which are observed beyond the configured view range.</summary>
    public const int RangeMargin = 4;

    /// <summary>Gets the index of the sector of a tile, counted row by row.</summary>
    /// <param name="tile">The tile.</param>
    /// <returns>An index from 0 to 63.</returns>
    public static int GetIndex(Point tile) => (tile.Y / SectorSideLength * SectorsPerSide) + (tile.X / SectorSideLength);

    /// <summary>Gets the sectors which a square around a tile touches.</summary>
    /// <param name="center">The tile in the center.</param>
    /// <param name="range">The number of tiles in each direction.</param>
    /// <returns>The indices, in ascending order.</returns>
    public static IReadOnlyList<int> GetIndicesInRange(Point center, int range)
    {
        var (left, right) = GetSpan(center.X, range);
        var (top, bottom) = GetSpan(center.Y, range);
        var indices = new List<int>();
        for (var row = top; row <= bottom; row++)
        {
            for (var column = left; column <= right; column++)
            {
                indices.Add((row * SectorsPerSide) + column);
            }
        }

        return indices;
    }

    /// <summary>Compares the observed sectors before and after a move.</summary>
    /// <param name="before">The sectors before the move.</param>
    /// <param name="after">The sectors after the move.</param>
    /// <returns>The difference.</returns>
    public static SectorChange Compare(IReadOnlyCollection<int> before, IReadOnlyCollection<int> after)
    {
        return new(before.Except(after).ToArray(), before.Intersect(after).ToArray(), after.Except(before).ToArray());
    }

    private static (int First, int Last) GetSpan(int center, int range)
    {
        var first = Math.Max(center - range, 0);
        var last = Math.Min(center + range, GameMapTerrain.SideLength - 1);
        return (first / SectorSideLength, last / SectorSideLength);
    }
}
