// <copyright file="SpecVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Pathfinding.Tests;

using HNMO.Pathfinding;

/// <summary>
/// Executes all 40 active spec v1.1 vectors checking exact tile-for-tile parity and expansion counts.
/// </summary>
[TestFixture]
public class SpecVectorTests
{
    private static IEnumerable<TestCaseData> ActiveVectors()
    {
        foreach (var vector in SpecVectorsData.All)
        {
            yield return new TestCaseData(vector).SetName($"SpecVector_{vector.Id}");
        }
    }

    /// <summary>
    /// Ensures the fixture contains exactly the 40 active spec v1.1 vectors.
    /// </summary>
    [Test]
    public void ActiveVectorCount_MatchesSpecV11()
    {
        Assert.That(SpecVectorsData.All.Length, Is.EqualTo(40));
    }

    /// <summary>
    /// Runs a single spec vector and verifies existence, exact path sequence, and closed-node count.
    /// </summary>
    /// <param name="vector">The vector fixture to execute.</param>
    [TestCaseSource(nameof(ActiveVectors))]
    public void ExecuteSpecVector(object vector)
    {
        var caseData = (SpecVectorsData.VectorCase)vector;
        byte[,] grid = BuildGrid(caseData.Width, caseData.Height, caseData.DefaultValue, caseData.Overrides);

        BaseGridNetwork inner = caseData.Scoped
            ? new ScopedGridNetwork(caseData.AllowDiagonals)
            : new FullGridNetwork(caseData.AllowDiagonals);
        var network = new CountingNetwork(inner);
        var finder = new PathFinder(network);

        if (caseData.SearchLimit.HasValue)
        {
            finder.SearchLimit = caseData.SearchLimit.Value;
        }

        if (caseData.HeuristicEstimate.HasValue)
        {
            finder.HeuristicEstimate = caseData.HeuristicEstimate.Value;
        }

        if (caseData.MaxDistance.HasValue)
        {
            finder.MaximumDistance = caseData.MaxDistance.Value;
        }

        var heuristic = TestHeuristics.CreateByName(caseData.HeuristicName);
        if (heuristic is not null)
        {
            finder.Heuristic = heuristic;
        }

        IList<PathResultNode>? result = finder.FindPath(
            new Point(caseData.Start.X, caseData.Start.Y),
            new Point(caseData.End.X, caseData.End.Y),
            grid,
            caseData.IncludeSafezone);

        if (!caseData.ExpectedFound)
        {
            Assert.That(result, Is.Null, $"Vector '{caseData.Id}' expected null path.");
        }
        else
        {
            Assert.That(result, Is.Not.Null, $"Vector '{caseData.Id}' expected non-null path.");
            var expected = caseData.ExpectedPath!;
            Assert.That(result!.Count, Is.EqualTo(expected.Length), $"Vector '{caseData.Id}' step count mismatch.");

            for (int i = 0; i < expected.Length; i++)
            {
                var exp = expected[i];
                var act = result[i];
                Assert.That(
                    (act.X, act.Y, act.PreviousPoint.X, act.PreviousPoint.Y),
                    Is.EqualTo((exp.X, exp.Y, exp.PrevX, exp.PrevY)),
                    $"Vector '{caseData.Id}' step {i} mismatch.");
            }
        }

        if (caseData.ExpectedClosedCount.HasValue)
        {
            Assert.That(
                network.ExpandedCount,
                Is.EqualTo(caseData.ExpectedClosedCount.Value),
                $"Vector '{caseData.Id}' closedCount mismatch.");
        }
    }

    private static byte[,] BuildGrid(int width, int height, byte defaultValue, (byte X, byte Y, byte Value)[] overrides)
    {
        var grid = new byte[width, height];
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                grid[x, y] = defaultValue;
            }
        }

        foreach (var (x, y, value) in overrides)
        {
            grid[x, y] = value;
        }

        return grid;
    }

    private sealed class CountingNetwork : INetwork
    {
        private readonly INetwork _inner;

        public CountingNetwork(INetwork inner)
        {
            _inner = inner;
        }

        public int ExpandedCount { get; private set; }

        public Node? GetNodeAt(Point point) => _inner.GetNodeAt(point);

        public IEnumerable<Node> GetPossibleNextNodes(Node node)
        {
            this.ExpandedCount++;
            return _inner.GetPossibleNextNodes(node);
        }

        public bool Prepare(Point start, Point end, byte[,] grid, bool includeSafezone)
        {
            this.ExpandedCount = 0;
            return _inner.Prepare(start, end, grid, includeSafezone);
        }
    }
}
