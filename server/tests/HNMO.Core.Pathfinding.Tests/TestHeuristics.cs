// <copyright file="TestHeuristics.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Pathfinding.Tests;

using HNMO.Pathfinding;

/// <summary>
/// Test <see cref="IHeuristic"/> implementations matching the formulas defined in the pathfinding spec.
/// </summary>
internal static class TestHeuristics
{
    public static IHeuristic? CreateByName(string? name) => name switch
    {
        null or "none" => null,
        "manhattan" => new ManhattanTestHeuristic(),
        "euclidean" => new EuclideanTestHeuristic(),
        "chebyshev" => new ChebyshevTestHeuristic(),
        _ => throw new ArgumentException($"Unknown heuristic '{name}'.", nameof(name)),
    };

    internal sealed class ManhattanTestHeuristic : IHeuristic
    {
        public int HeuristicEstimateMultiplier { get; set; }

        public int CalculateHeuristicDistance(Point location, Point target)
            => this.HeuristicEstimateMultiplier * (Math.Abs(location.X - target.X) + Math.Abs(location.Y - target.Y));
    }

    internal sealed class EuclideanTestHeuristic : IHeuristic
    {
        public int HeuristicEstimateMultiplier { get; set; }

        public int CalculateHeuristicDistance(Point location, Point target)
            => (int)(this.HeuristicEstimateMultiplier * location.EuclideanDistanceTo(target));
    }

    internal sealed class ChebyshevTestHeuristic : IHeuristic
    {
        public int HeuristicEstimateMultiplier { get; set; }

        public int CalculateHeuristicDistance(Point location, Point target)
            => this.HeuristicEstimateMultiplier * Math.Max(Math.Abs(location.X - target.X), Math.Abs(location.Y - target.Y));
    }
}
