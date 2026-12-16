// <copyright file="PreCalculatedPathFinder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding.PreCalculation;

using System.Threading;

/// <summary>
/// Path finder which uses pre calculated paths of one specific map.
/// </summary>
public class PreCalculatedPathFinder : IPathFinder
{
    private readonly IDictionary<PointCombination, Point> _nextSteps;

    /// <summary>
    /// Initializes a new instance of the <see cref="PreCalculatedPathFinder"/> class.
    /// </summary>
    /// <param name="pathInfos">The path infos.</param>
    public PreCalculatedPathFinder(IEnumerable<PathInfo> pathInfos)
    {
        this._nextSteps = pathInfos.ToDictionary(info => info.Combination, info => info.NextStep);
    }

    /// <inheritdoc/>
    public IList<PathResultNode>? FindPath(Point start, Point end, byte[,] terrain, bool includeSafezone, CancellationToken cancellationToken = default)
    {
        var result = new List<PathResultNode>();
        Point lastStep = default;
        var maxSteps = this._nextSteps.Count;
        while (!cancellationToken.IsCancellationRequested
               && result.Count < maxSteps
               && this._nextSteps.TryGetValue(new PointCombination(start, end), out var nextStep))
        {
            if (nextStep == start)
            {
                return null;
            }

            result.Add(new PathResultNode(nextStep, start));
            lastStep = nextStep;
            start = nextStep;
            if (start == end)
            {
                break;
            }
        }

        if (cancellationToken.IsCancellationRequested || result.Count == 0 || lastStep != end)
        {
            return null;
        }

        return result;
    }
}