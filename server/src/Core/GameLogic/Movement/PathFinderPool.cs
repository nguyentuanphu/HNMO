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
    private static readonly ConcurrentBag<PathFinder> UnusedForWholeMaps = [];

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
            return FindSteps(finder, terrain, from, to, includeSafezone);
        }
        finally
        {
            unused.Add(finder);
        }
    }

    /// <summary>Finds a way between any two tiles of a map, also through safezones. It's fast, but it doesn't have to be the shortest one.</summary>
    /// <param name="terrain">The terrain.</param>
    /// <param name="from">The start.</param>
    /// <param name="to">The target.</param>
    /// <returns>All steps; nothing without a way.</returns>
    public static IReadOnlyList<WalkingStep> FindWayAcrossMap(GameMapTerrain terrain, Point from, Point to)
    {
        if (!UnusedForWholeMaps.TryTake(out var finder))
        {
            finder = new(new FullGridNetwork(true)) { SearchLimit = GameMapTerrain.SideLength * GameMapTerrain.SideLength, Heuristic = new LongerSide() };
        }

        try
        {
            return FindSteps(finder, terrain, from, to, true);
        }
        finally
        {
            UnusedForWholeMaps.Add(finder);
        }
    }

    private static List<WalkingStep> FindSteps(PathFinder finder, GameMapTerrain terrain, Point from, Point to, bool includeSafezone)
    {
        var steps = new List<WalkingStep>();
        var last = from;
        foreach (var node in finder.FindPath(from, to, terrain.AIgrid, includeSafezone) ?? [])
        {
            steps.Add(new(last, node.Point, last.GetDirectionTo(node.Point)));
            last = node.Point;
        }

        return steps;
    }

    /// <summary>Estimates the rest of a way by the longer side.</summary>
    private sealed class LongerSide : IHeuristic
    {
        public int HeuristicEstimateMultiplier { get; set; }

        public int CalculateHeuristicDistance(Point location, Point target)
            => this.HeuristicEstimateMultiplier * Math.Max(Math.Abs(location.X - target.X), Math.Abs(location.Y - target.Y));
    }
}
