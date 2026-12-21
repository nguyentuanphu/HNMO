// <copyright file="UniformZeroHeuristic.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Default per-finder heuristic estimator evaluating every remaining distance as zero (uniform-cost search).
/// </summary>
internal sealed class UniformZeroHeuristic : IHeuristic
{
    private int _configuredScale;

    /// <inheritdoc />
    int IHeuristic.HeuristicEstimateMultiplier
    {
        get => this._configuredScale;
        set => this._configuredScale = value;
    }

    /// <inheritdoc />
    int IHeuristic.CalculateHeuristicDistance(Point origin, Point destination)
    {
        _ = origin;
        _ = destination;
        return 0;
    }
}
