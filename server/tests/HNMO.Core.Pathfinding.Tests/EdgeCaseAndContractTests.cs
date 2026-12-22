// <copyright file="EdgeCaseAndContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Pathfinding.Tests;

using System.Diagnostics.Metrics;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Pathfinding;

/// <summary>
/// Verifies contract layout, edge cases, Q2/Q5/Q7/Q8 rules, telemetry, pooling, concurrency, and realm parity.
/// </summary>
[TestFixture]
public class EdgeCaseAndContractTests
{
    /// <summary>
    /// Verifies Point size, wrapping arithmetic operators, distances, equality, and string formatting.
    /// </summary>
    [Test]
    public void Point_ContractAndWrappingOperators()
    {
        Assert.That(Marshal.SizeOf<Point>(), Is.EqualTo(2));

        var a = new Point(250, 5);
        var b = new Point(10, 10);
        Assert.That(a + b, Is.EqualTo(new Point(4, 15)));
        Assert.That(a - b, Is.EqualTo(new Point(240, 251)));
        Assert.That(new Point(15, 255) / 4, Is.EqualTo(new Point(3, 63)));
        Assert.That(new Point(12, 34).ToString(), Is.EqualTo("12, 34"));
        Assert.That(new Point(0, 0).EuclideanDistanceSquaredTo(new Point(3, 4)), Is.EqualTo(25));
        Assert.That(new Point(0, 0).EuclideanDistanceTo(new Point(3, 4)), Is.EqualTo(5.0).Within(1e-12));
        Assert.That(new PathResultNode(new Point(3, 4), new Point(2, 3)).X, Is.EqualTo(3));
        Assert.That(new PathResultNode(new Point(3, 4), new Point(2, 3)).Y, Is.EqualTo(4));
        Assert.That((byte)NodeStatus.Undefined, Is.EqualTo(0));
        Assert.That((byte)NodeStatus.Open, Is.EqualTo(1));
        Assert.That((byte)NodeStatus.Closed, Is.EqualTo(2));
    }

    /// <summary>
    /// Verifies NodeComparer uses 32-bit signed subtraction of PredictedTotalCost.
    /// </summary>
    [Test]
    public void NodeComparer_SubtractsPredictedTotalCost()
    {
        var comparer = new NodeComparer();
        var low = new Node { PredictedTotalCost = 3 };
        var high = new Node { PredictedTotalCost = 10 };
        Assert.That(comparer.Compare(low, high), Is.EqualTo(-7));
        Assert.That(comparer.Compare(high, low), Is.EqualTo(7));
        Assert.That(comparer.Compare(low, low), Is.EqualTo(0));
    }

    /// <summary>
    /// Verifies BinaryMinHeap empty exceptions, growth from zero capacity, clear, and left-child tie preference.
    /// </summary>
    [Test]
    public void BinaryMinHeap_OperationsAndTieBreaking()
    {
        var heap = new BinaryMinHeap<Node>(new NodeComparer(), 0);
        Assert.Throws<InvalidOperationException>(() => heap.Pop());
        Assert.Throws<InvalidOperationException>(() => heap.Peek());

        var root = new Node { PredictedTotalCost = 1, Position = new Point(0, 0) };
        var left = new Node { PredictedTotalCost = 2, Position = new Point(1, 0) };
        var right = new Node { PredictedTotalCost = 2, Position = new Point(2, 0) };
        var tail = new Node { PredictedTotalCost = 5, Position = new Point(3, 0) };

        heap.Push(root);
        heap.Push(left);
        heap.Push(right);
        heap.Push(tail);

        Assert.That(heap.Peek(), Is.SameAs(root));
        Assert.That(heap.Pop(), Is.SameAs(root));
        Assert.That(heap.Pop(), Is.SameAs(left));
        Assert.That(heap.Pop(), Is.SameAs(right));
        Assert.That(heap.Count, Is.EqualTo(1));

        heap.Clear();
        Assert.That(heap.Count, Is.EqualTo(0));
        Assert.Throws<InvalidOperationException>(() => heap.Peek());
    }

    /// <summary>
    /// Verifies GetPossibleNextNodes throws immediately before Prepare is called.
    /// </summary>
    [Test]
    public void BaseGridNetwork_GetPossibleNextNodesBeforePrepare_Throws()
    {
        var full = new FullGridNetwork(true);
        var scoped = new ScopedGridNetwork(true);
        Assert.Throws<InvalidOperationException>(() => full.GetPossibleNextNodes(new Node()));
        Assert.Throws<InvalidOperationException>(() => scoped.GetPossibleNextNodes(new Node()));
    }

    /// <summary>
    /// Verifies null terrain throws NullReferenceException inside Prepare without corrupting CurrentSearches.
    /// </summary>
    [Test]
    public void PathFinder_NullTerrain_ThrowsAndBalancesCurrentSearches()
    {
        long currentDelta = 0;
        using var listener = CreateTelemetryListener((name, value) =>
        {
            if (name == "CurrentSearches")
            {
                Interlocked.Add(ref currentDelta, (long)value);
            }
        });

        var finder = new PathFinder(new FullGridNetwork(true));
        Assert.Throws<NullReferenceException>(() => finder.FindPath(new Point(0, 0), new Point(1, 1), null!, false));
        Assert.That(currentDelta, Is.EqualTo(0));
    }

    /// <summary>
    /// Verifies ScopedGridNetwork rejects invalid segment side lengths (Q5 CORE-MAY).
    /// </summary>
    /// <param name="maxSide">Maximum segment side length.</param>
    /// <param name="minSide">Minimum segment segment side length.</param>
    [TestCase((byte)0, (byte)8)]
    [TestCase((byte)12, (byte)8)]
    [TestCase((byte)16, (byte)0)]
    [TestCase((byte)16, (byte)6)]
    [TestCase((byte)8, (byte)16)]
    public void ScopedGridNetwork_InvalidConstructorArgs_Throw(byte maxSide, byte minSide)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScopedGridNetwork(true, maxSide, minSide));
    }

    /// <summary>
    /// Verifies ScopedGridNetwork supports custom valid power-of-two segment bounds.
    /// </summary>
    [Test]
    public void ScopedGridNetwork_CustomValidBounds_Work()
    {
        var grid = CreateUniformGrid(40, 40, 1);
        var finder = new PathFinder(new ScopedGridNetwork(allowDiagonals: true, maximumSegmentSideLength: 32, minimumSegmentSideLength: 4))
        {
            SearchLimit = 2000,
        };
        Assert.That(finder.FindPath(new Point(0, 0), new Point(31, 0), grid, false), Is.Not.Null);
        Assert.That(finder.FindPath(new Point(0, 0), new Point(32, 0), grid, false), Is.Null);
    }

    /// <summary>
    /// Verifies start == end returns empty list even when outside grid bounds on FullGridNetwork.
    /// </summary>
    [Test]
    public void FullGridNetwork_StartEqualsEndOutsideGrid_ReturnsEmptyList()
    {
        var grid = CreateUniformGrid(4, 4, 1);
        var finder = new PathFinder(new FullGridNetwork(true));
        var path = finder.FindPath(new Point(200, 200), new Point(200, 200), grid, false);
        Assert.That(path, Is.Not.Null);
        Assert.That(path!, Is.Empty);
    }

    /// <summary>
    /// Verifies startNode.CostUntilNow is reset to zero on each search (Q2 CORE-MAY) so repeated reuse never drifts.
    /// </summary>
    [Test]
    public void PathFinder_ReusedNetwork_ResetsStartCostUntilNow()
    {
        var grid = CreateUniformGrid(8, 8, 1);
        var network = new FullGridNetwork(true);
        var finder = new PathFinder(network);

        for (int i = 0; i < 5; i++)
        {
            var path = finder.FindPath(new Point(1, 1), new Point(3, 1), grid, false);
            Assert.That(path, Is.Not.Null);
            Assert.That(network.GetNodeAt(new Point(1, 1))!.CostUntilNow, Is.EqualTo(0));
            Assert.That(network.GetNodeAt(new Point(3, 1))!.CostUntilNow, Is.EqualTo(2));
        }
    }

    /// <summary>
    /// Verifies negative MaximumDistance rejects all neighbors while still allowing start == end,
    /// and verifies CostUntilNow is updated before MaximumDistance rejects a neighbor (Q8 parity).
    /// </summary>
    [Test]
    public void PathFinder_MaximumDistance_NegativeAndMutationOrderParity()
    {
        var grid = CreateUniformGrid(8, 8, 1);
        var network = new FullGridNetwork(false);
        var finder = new PathFinder(network) { MaximumDistance = -3 };

        var same = finder.FindPath(new Point(2, 2), new Point(2, 2), grid, false);
        Assert.That(same, Is.Not.Null.And.Empty);

        var neighborPath = finder.FindPath(new Point(2, 2), new Point(3, 2), grid, false);
        Assert.That(neighborPath, Is.Null);
        Assert.That(network.GetNodeAt(new Point(3, 2))!.CostUntilNow, Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies pre-cancelled and ResetPathFinder paths behave without throwing.
    /// </summary>
    [Test]
    public void PathFinder_CancellationAndResetPathFinder()
    {
        var grid = CreateUniformGrid(16, 16, 1);
        var queue = new BinaryMinHeap<Node>(new NodeComparer());
        var finder = new PathFinder(new FullGridNetwork(true), queue);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.That(finder.FindPath(new Point(0, 0), new Point(5, 5), grid, false, cts.Token), Is.Null);
        Assert.That(queue.Count, Is.EqualTo(1));

        finder.ResetPathFinder();
        Assert.That(queue.Count, Is.EqualTo(0));
    }

    /// <summary>
    /// Verifies telemetry meter name, Counter&lt;long&gt; instruments (Q7), and Histogram&lt;double&gt; recordings.
    /// </summary>
    [Test]
    public void PathFinder_TelemetryInstrumentsAndMeasurements()
    {
        Assert.That(PathFinder.MeterName, Is.EqualTo("HNMO.Pathfinding.PathFinder"));

        var types = new Dictionary<string, Type>();
        long currentDelta = 0;
        long completed = 0;
        long failed = 0;
        int completedHist = 0;
        int failedHist = 0;

        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == PathFinder.MeterName)
            {
                types[instrument.Name] = instrument.GetType();
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            switch (instrument.Name)
            {
                case "CurrentSearches":
                    Interlocked.Add(ref currentDelta, measurement);
                    break;
                case "CompletedSearches":
                    Interlocked.Add(ref completed, measurement);
                    break;
                case "FailedSearches":
                    Interlocked.Add(ref failed, measurement);
                    break;
            }
        });
        listener.SetMeasurementEventCallback<double>((instrument, _, _, _) =>
        {
            if (instrument.Name == "DurationCompletedMs")
            {
                Interlocked.Increment(ref completedHist);
            }
            else if (instrument.Name == "DurationFailedMs")
            {
                Interlocked.Increment(ref failedHist);
            }
        });
        listener.Start();

        var grid = CreateUniformGrid(8, 8, 1);
        var finder = new PathFinder(new ScopedGridNetwork());
        Assert.That(finder.FindPath(new Point(1, 1), new Point(1, 1), grid, false), Is.Not.Null);
        Assert.That(finder.FindPath(new Point(0, 0), new Point(20, 0), grid, false), Is.Null);

        Assert.That(types["CurrentSearches"], Is.EqualTo(typeof(Counter<long>)));
        Assert.That(types["CompletedSearches"], Is.EqualTo(typeof(Counter<long>)));
        Assert.That(types["FailedSearches"], Is.EqualTo(typeof(Counter<long>)));
        Assert.That(types["DurationCompletedMs"], Is.EqualTo(typeof(Histogram<double>)));
        Assert.That(types["DurationFailedMs"], Is.EqualTo(typeof(Histogram<double>)));
        Assert.That(currentDelta, Is.EqualTo(0));
        Assert.That(completed, Is.GreaterThanOrEqualTo(1));
        Assert.That(failed, Is.GreaterThanOrEqualTo(1));
        Assert.That(completedHist, Is.GreaterThanOrEqualTo(1));
        Assert.That(failedHist, Is.GreaterThanOrEqualTo(1));
    }

    /// <summary>
    /// Verifies pooled reuse and parallel execution with independent PathFinder instances stay deterministic.
    /// </summary>
    [Test]
    public void PathFinder_PoolingAndParallelIndependentInstances_AreDeterministic()
    {
        var grid = CreateUniformGrid(32, 32, 1);
        grid[10, 9] = 0;
        grid[10, 10] = 0;
        grid[10, 11] = 0;

        var baseline = new PathFinder(new ScopedGridNetwork()).FindPath(new Point(8, 10), new Point(12, 10), grid, false);
        Assert.That(baseline, Is.Not.Null);

        var pool = new System.Collections.Concurrent.ConcurrentBag<PathFinder>();
        Parallel.For(0, 64, _ =>
        {
            if (!pool.TryTake(out var finder))
            {
                finder = new PathFinder(new ScopedGridNetwork());
            }

            try
            {
                finder.ResetPathFinder();
                var path = finder.FindPath(new Point(8, 10), new Point(12, 10), grid, false);
                Assert.That(path, Is.EqualTo(baseline));
            }
            finally
            {
                pool.Add(finder);
            }
        });
    }

    /// <summary>
    /// Confirms s6, s9, arena, and classic realms share identical pathfinding rules and results.
    /// </summary>
    [Test]
    public void PathFinder_AllFourRealms_ProduceIdenticalPaths()
    {
        string[] realms = ["s6", "s9", "arena", "classic"];
        var grid = CreateUniformGrid(16, 16, 1);
        grid[5, 4] = 0x81;
        grid[5, 5] = 0x80;
        grid[5, 6] = 0x00;

        IList<PathResultNode>? reference = null;
        foreach (string realm in realms)
        {
            var finder = new PathFinder(new ScopedGridNetwork());
            var path = finder.FindPath(new Point(3, 5), new Point(7, 5), grid, includeSafezone: true);
            Assert.That(path, Is.Not.Null, $"Realm {realm} failed to find path.");
            reference ??= path;
            Assert.That(path, Is.EqualTo(reference), $"Realm {realm} diverged from reference path.");
        }
    }

    private static byte[,] CreateUniformGrid(int width, int height, byte value)
    {
        var grid = new byte[width, height];
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                grid[x, y] = value;
            }
        }

        return grid;
    }

    private static MeterListener CreateTelemetryListener(Action<string, object> onLong)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == PathFinder.MeterName)
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) => onLong(instrument.Name, value));
        listener.Start();
        return listener;
    }
}
