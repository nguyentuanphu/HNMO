// <copyright file="ZeroHeuristic.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Default heuristic returning zero so pathfinding behaves as uniform-cost Dijkstra search.
/// </summary>
internal sealed class ZeroHeuristic : IHeuristic
{
    /// <inheritdoc />
    public int HeuristicEstimateMultiplier { get; set; }

    /// <inheritdoc />
    public int CalculateHeuristicDistance(Point location, Point target) => 0;
}
