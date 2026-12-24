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
    private static readonly ConcurrentBag<PathFinder> UnusedForLongWays = [];

    /// <summary>Finds the first step of the shortest way.</summary>
    /// <param name="terrain">The terrain.</param>
    /// <param name="from">The start.</param>
    /// <param name="to">The target.</param>
    /// <param name="includeSafezone">Whether the way may lead through a safezone.</param>
    /// <returns>The step; <c>null</c> without a way.</returns>
    public static WalkingStep? FindFirstStep(GameMapTerrain terrain, Point from, Point to, bool includeSafezone)
        => FindWay(terrain, from, to, includeSafezone, false) is [var first, ..] ? first : null;

    /// <summary>Finds the shortest way.</summary>
    /// <param name="terrain">The terrain.</param>
    /// <param name="from">The start.</param>
    /// <param name="to">The target.</param>
    /// <param name="includeSafezone">Whether the way may lead through a safezone.</param>
    /// <param name="isLong">Whether the target can be further away than the view of a usual monster.</param>
    /// <returns>All steps; nothing without a way.</returns>
    public static IReadOnlyList<WalkingStep> FindWay(GameMapTerrain terrain, Point from, Point to, bool includeSafezone, bool isLong)
    {
        var unused = isLong ? UnusedForLongWays : Unused;
        if (!unused.TryTake(out var finder))
        {
            finder = isLong ? new(new ScopedGridNetwork(true, 64, 32)) { SearchLimit = 64 * 64 } : new(new ScopedGridNetwork());
        }

        try
        {
            finder.MaximumDistance = Math.Max(ShortestLimit, (int)Math.Ceiling(2 * from.EuclideanDistanceTo(to)));
            var steps = new List<WalkingStep>();
            var last = from;
            foreach (var node in finder.FindPath(from, to, terrain.AIgrid, includeSafezone) ?? [])
            {
                steps.Add(new(last, node.Point, last.GetDirectionTo(node.Point)));
                last = node.Point;
            }

            return steps;
        }
        finally
        {
            unused.Add(finder);
        }
    }
}
