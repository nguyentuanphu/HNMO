// <copyright file="IHeuristic.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Estimates remaining travel cost between two grid points for informed search.
/// </summary>
public interface IHeuristic
{
    /// <summary>
    /// Gets or sets the scaling multiplier applied to the heuristic estimate.
    /// </summary>
    int HeuristicEstimateMultiplier { get; set; }

    /// <summary>
    /// Calculates the estimated travel cost from <paramref name="location"/> to <paramref name="target"/>.
    /// </summary>
    /// <param name="location">The current coordinate.</param>
    /// <param name="target">The destination coordinate.</param>
    /// <returns>The estimated remaining cost.</returns>
    int CalculateHeuristicDistance(Point location, Point target);
}
