// <copyright file="PathFinderPool.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using HNMO.Pathfinding;

/// <summary>
/// Finds the ways of monsters. The path finders are reused, because each one needs much memory.
/// </summary>
/// <remarks>Unconfirmed: a way may be twice as long as the straight line, but at least 8 tiles.</remarks>
internal static class PathFinderPool
{
    private const int ShortestLimit = 8;

    private static readonly ConcurrentBag<PathFinder> Unused = [];

    /// <summary>Finds the first step of the shortest way.</summary>
    /// <param name="terrain">The terrain.</param>
    /// <param name="from">The start.</param>
    /// <param name="to">The target.</param>
    /// <param name="includeSafezone">Whether the way may lead through a safezone.</param>
    /// <returns>The step; <c>null</c> without a way.</returns>
    public static WalkingStep? FindFirstStep(GameMapTerrain terrain, Point from, Point to, bool includeSafezone)
    {
        if (!Unused.TryTake(out var finder))
        {
            finder = new(new ScopedGridNetwork());
        }

        try
        {
            finder.MaximumDistance = Math.Max(ShortestLimit, (int)Math.Ceiling(2 * from.EuclideanDistanceTo(to)));
            return finder.FindPath(from, to, terrain.AIgrid, includeSafezone) is [var first, ..]
                ? new(from, first.Point, from.GetDirectionTo(first.Point))
                : null;
        }
        finally
        {
            Unused.Add(finder);
        }
    }
}
