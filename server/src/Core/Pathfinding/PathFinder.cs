// <copyright file="PathFinder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

using System.Diagnostics.Metrics;
using System.Threading;

/// <summary>
/// Computes deterministic shortest grid paths using A* (or uniform-cost search by default).
/// </summary>
public class PathFinder
{
    /// <summary>
    /// The <see cref="Meter"/> name publishing pathfinding telemetry instruments.
    /// </summary>
    public const string MeterName = "HNMO.Pathfinding.PathFinder";

    private const int OriginSeedPriority = 2;

    private readonly INetwork _topology;
    private readonly IPriorityQueue<Node> _frontier;

    /// <summary>
    /// Initializes a new instance of the <see cref="PathFinder"/> class with a default <see cref="BinaryMinHeap{T}"/>.
    /// </summary>
    /// <param name="network">The grid network backing this pathfinder.</param>
    public PathFinder(INetwork network)
        : this(network, new BinaryMinHeap<Node>(new NodeComparer()))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PathFinder"/> class with a custom open list.
    /// </summary>
    /// <param name="network">The grid network backing this pathfinder.</param>
    /// <param name="openList">The priority queue holding candidate open nodes.</param>
    public PathFinder(INetwork network, IPriorityQueue<Node> openList)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(openList);

        this._topology = network;
        this._frontier = openList;
    }

    private enum FrontierStopReason
    {
        ExhaustedOrCancelled = 0,
        GoalReached = 1,
        BudgetExceeded = 2,
    }

    /// <summary>
    /// Gets or sets the maximum elliptical search distance (0 disables the bound).
    /// </summary>
    public int MaximumDistance { get; set; }

    /// <summary>
    /// Gets or sets the search expansion limit (at most <c>SearchLimit + 1</c> nodes are expanded).
    /// </summary>
    public int SearchLimit { get; set; } = 500;

    /// <summary>
    /// Gets or sets the multiplier copied into <see cref="IHeuristic.HeuristicEstimateMultiplier"/> before each search.
    /// </summary>
    public int HeuristicEstimate { get; set; } = 2;

    /// <summary>
    /// Gets or sets the heuristic used during search (defaults to an internal zero estimator).
    /// </summary>
    public IHeuristic Heuristic { get; set; } = new UniformZeroHeuristic();

    /// <summary>
    /// Clears the open list priority queue.
    /// </summary>
    public void ResetPathFinder()
        => this._frontier.Clear();

    /// <summary>
    /// Finds a path from <paramref name="start"/> to <paramref name="end"/> on <paramref name="terrain"/>.
    /// </summary>
    /// <param name="start">The starting coordinate (excluded from the returned path).</param>
    /// <param name="end">The destination coordinate (included in the returned path).</param>
    /// <param name="terrain">The terrain byte grid (bit 7 = safezone, bits 0..6 = entry cost).</param>
    /// <param name="includeSafezone">Whether tiles with the safezone flag may be traversed.</param>
    /// <param name="cancellationToken">Optional cancellation token checked once per popped node.</param>
    /// <returns>
    /// The ordered list of steps excluding <paramref name="start"/> and including <paramref name="end"/>,
    /// an empty list when <paramref name="start"/> equals <paramref name="end"/>, or <c>null</c> on failure.
    /// </returns>
    public IList<PathResultNode>? FindPath(
        Point start,
        Point end,
        byte[,] terrain,
        bool includeSafezone,
        CancellationToken cancellationToken = default)
    {
        long enteredTimestamp = PathSearchTelemetry.EnterSearchScope();

        try
        {
            var rangeBound = new EllipticalSearchBound(start, end, this.MaximumDistance);
            if (rangeBound.RejectsDirectEndpoints())
            {
                return PathSearchTelemetry.RecordRejection(enteredTimestamp);
            }

            this._frontier.Clear();
            if (!this._topology.Prepare(start, end, terrain, includeSafezone))
            {
                return PathSearchTelemetry.RecordRejection(enteredTimestamp);
            }

            IHeuristic estimator = this.Heuristic;
            estimator.HeuristicEstimateMultiplier = this.HeuristicEstimate;

            Node? originNode = this._topology.GetNodeAt(start);
            if (originNode is null)
            {
                return PathSearchTelemetry.RecordRejection(enteredTimestamp);
            }

            this.SeedOriginFrontier(originNode);

            FrontierStopReason stopReason = this.AdvanceFrontierUntilGoal(
                end,
                in rangeBound,
                estimator,
                this.SearchLimit,
                cancellationToken);

            return stopReason == FrontierStopReason.GoalReached
                ? PathSearchTelemetry.RecordSuccess(enteredTimestamp, TraceResolvedSteps(this._topology.GetNodeAt(end)))
                : PathSearchTelemetry.RecordRejection(enteredTimestamp);
        }
        finally
        {
            PathSearchTelemetry.ExitSearchScope();
        }
    }

    private static List<PathResultNode> TraceResolvedSteps(Node? terminalNode)
    {
        List<PathResultNode> reversedSteps = [];
        Node? traceCursor = terminalNode;

        while (traceCursor?.PreviousNode is { } predecessor && !ReferenceEquals(predecessor, traceCursor))
        {
            reversedSteps.Add(new PathResultNode(traceCursor.Position, predecessor.Position));
            traceCursor = predecessor;
        }

        reversedSteps.Reverse();
        return reversedSteps;
    }

    private void SeedOriginFrontier(Node originNode)
    {
        originNode.CostUntilNow = 0;
        originNode.PredictedTotalCost = OriginSeedPriority;
        originNode.PreviousNode = originNode;
        originNode.Status = NodeStatus.Open;
        this._frontier.Push(originNode);
    }

    private FrontierStopReason AdvanceFrontierUntilGoal(
        Point goalTile,
        in EllipticalSearchBound rangeBound,
        IHeuristic estimator,
        int closedNodeBudget,
        CancellationToken cancellationToken)
    {
        int closedNodeTally = 0;

        while (this._frontier.Count > 0 && !cancellationToken.IsCancellationRequested)
        {
            Node candidate = this._frontier.Pop();
            if (candidate.Status == NodeStatus.Closed)
            {
                continue;
            }

            if (candidate.Position == goalTile)
            {
                candidate.Status = NodeStatus.Closed;
                return FrontierStopReason.GoalReached;
            }

            if (closedNodeTally > closedNodeBudget)
            {
                return FrontierStopReason.BudgetExceeded;
            }

            this.ExpandCandidateNeighbors(candidate, goalTile, in rangeBound, estimator);
            candidate.Status = NodeStatus.Closed;
            closedNodeTally++;
        }

        return FrontierStopReason.ExhaustedOrCancelled;
    }

    private void ExpandCandidateNeighbors(
        Node parentNode,
        Point goalTile,
        in EllipticalSearchBound rangeBound,
        IHeuristic estimator)
    {
        foreach (Node adjacent in this._topology.GetPossibleNextNodes(parentNode))
        {
            Point adjacentPos = adjacent.Position;
            if (rangeBound.RejectsWaypoint(adjacentPos))
            {
                continue;
            }

            int remainingEstimate = estimator.CalculateHeuristicDistance(adjacentPos, goalTile);
            adjacent.PredictedTotalCost = adjacent.CostUntilNow + remainingEstimate;
            adjacent.Status = NodeStatus.Open;
            adjacent.PreviousNode = parentNode;
            this._frontier.Push(adjacent);
        }
    }
}
