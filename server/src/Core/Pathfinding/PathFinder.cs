// <copyright file="PathFinder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

using System.Diagnostics;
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

    private static readonly Meter TelemetryMeter = new(MeterName);
    private static readonly Counter<long> CurrentSearches = TelemetryMeter.CreateCounter<long>("CurrentSearches");
    private static readonly Counter<long> CompletedSearches = TelemetryMeter.CreateCounter<long>("CompletedSearches");
    private static readonly Counter<long> FailedSearches = TelemetryMeter.CreateCounter<long>("FailedSearches");
    private static readonly Histogram<double> DurationCompletedMs = TelemetryMeter.CreateHistogram<double>("DurationCompletedMs");
    private static readonly Histogram<double> DurationFailedMs = TelemetryMeter.CreateHistogram<double>("DurationFailedMs");

    private readonly INetwork _network;
    private readonly IPriorityQueue<Node> _openList;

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

        this._network = network;
        this._openList = openList;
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
    /// Gets or sets the heuristic used during search (defaults to an internal zero heuristic).
    /// </summary>
    public IHeuristic Heuristic { get; set; } = new ZeroHeuristic();

    /// <summary>
    /// Clears the open list priority queue.
    /// </summary>
    public void ResetPathFinder()
        => this._openList.Clear();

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
        CurrentSearches.Add(1);
        long startTimestamp = Stopwatch.GetTimestamp();

        try
        {
            int maxDistance = this.MaximumDistance;
            int maxDistanceSquared = maxDistance * maxDistance;
            if (maxDistance != 0 && start.EuclideanDistanceSquaredTo(end) > maxDistanceSquared)
            {
                RecordFailure(startTimestamp);
                return null;
            }

            this._openList.Clear();
            if (!this._network.Prepare(start, end, terrain, includeSafezone))
            {
                RecordFailure(startTimestamp);
                return null;
            }

            IHeuristic heuristic = this.Heuristic;
            heuristic.HeuristicEstimateMultiplier = this.HeuristicEstimate;

            int closedCount = 0;
            Node? startNode = this._network.GetNodeAt(start);
            if (startNode is null)
            {
                RecordFailure(startTimestamp);
                return null;
            }

            startNode.CostUntilNow = 0;
            startNode.PredictedTotalCost = 2;
            startNode.PreviousNode = startNode;
            startNode.Status = NodeStatus.Open;
            this._openList.Push(startNode);

            bool pathFound = false;
            int searchLimit = this.SearchLimit;

            while (this._openList.Count > 0 && !cancellationToken.IsCancellationRequested)
            {
                Node current = this._openList.Pop();
                if (current.Status == NodeStatus.Closed)
                {
                    continue;
                }

                if (current.X == end.X && current.Y == end.Y)
                {
                    current.Status = NodeStatus.Closed;
                    pathFound = true;
                    break;
                }

                if (closedCount > searchLimit)
                {
                    RecordFailure(startTimestamp);
                    return null;
                }

                foreach (Node neighbor in this._network.GetPossibleNextNodes(current))
                {
                    if (maxDistance != 0 && ExceedsMaximumDistance(neighbor.Position, start, end, maxDistance, maxDistanceSquared))
                    {
                        continue;
                    }

                    neighbor.PredictedTotalCost = neighbor.CostUntilNow + heuristic.CalculateHeuristicDistance(neighbor.Position, end);
                    neighbor.Status = NodeStatus.Open;
                    neighbor.PreviousNode = current;
                    this._openList.Push(neighbor);
                }

                current.Status = NodeStatus.Closed;
                closedCount++;
            }

            if (!pathFound)
            {
                RecordFailure(startTimestamp);
                return null;
            }

            List<PathResultNode> path = ReconstructPath(this._network.GetNodeAt(end));
            CompletedSearches.Add(1);
            DurationCompletedMs.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds);
            return path;
        }
        finally
        {
            CurrentSearches.Add(-1);
        }
    }

    private static bool ExceedsMaximumDistance(Point candidate, Point start, Point end, int maxDistance, int maxDistanceSquared)
    {
        int distStartSq = start.EuclideanDistanceSquaredTo(candidate);
        if (distStartSq > maxDistanceSquared)
        {
            return true;
        }

        int distEndSq = candidate.EuclideanDistanceSquaredTo(end);
        if (distEndSq > maxDistanceSquared)
        {
            return true;
        }

        return Math.Sqrt(distStartSq) + Math.Sqrt(distEndSq) > maxDistance;
    }

    private static List<PathResultNode> ReconstructPath(Node? endNode)
    {
        List<PathResultNode> path = [];
        Node? cursor = endNode;

        while (cursor is not null && cursor.PreviousNode is not null && cursor.PreviousNode != cursor)
        {
            path.Add(new PathResultNode(cursor.Position, cursor.PreviousNode.Position));
            cursor = cursor.PreviousNode;
        }

        path.Reverse();
        return path;
    }

    private static void RecordFailure(long startTimestamp)
    {
        FailedSearches.Add(1);
        DurationFailedMs.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds);
    }
}
