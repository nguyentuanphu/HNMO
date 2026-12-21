// <copyright file="PropertyFuzzTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Pathfinding.Tests;

using HNMO.Pathfinding;

/// <summary>
/// Deterministic property-based fuzz tests validating step validity, bounded expansions, determinism, and optimal cost.
/// </summary>
[TestFixture]
public class PropertyFuzzTests
{
    /// <summary>
    /// Fuzzes random weighted/safezone grids verifying invariants across scoped/full networks, 4/8 dirs, and heuristics.
    /// </summary>
    [Test]
    public void RandomGrids_PreserveWalkabilityBoundsDeterminismAndSearchLimit()
    {
        var rng = new Random(20261221);

        for (int trial = 0; trial < 400; trial++)
        {
            int width = rng.Next(4, 28);
            int height = rng.Next(4, 28);
            bool allowDiagonals = rng.Next(2) == 0;
            bool includeSafezone = rng.Next(2) == 0;
            bool scoped = rng.Next(2) == 0;
            int searchLimit = rng.Next(0, 600);
            int maxDistance = rng.Next(4) == 0 ? rng.Next(1, 20) : 0;

            var grid = new byte[width, height];
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    int roll = rng.Next(100);
                    grid[x, y] = roll switch
                    {
                        < 25 => 0,
                        < 32 => 0x80,
                        < 45 => (byte)(0x80 | rng.Next(1, 6)),
                        < 85 => 1,
                        _ => (byte)rng.Next(2, 16),
                    };
                }
            }

            var start = new Point((byte)rng.Next(width), (byte)rng.Next(height));
            var end = new Point((byte)rng.Next(width), (byte)rng.Next(height));
            int heuristicKind = rng.Next(4);

            var inner1 = scoped ? (BaseGridNetwork)new ScopedGridNetwork(allowDiagonals) : new FullGridNetwork(allowDiagonals);
            var counter1 = new CountingNetwork(inner1);
            var finder1 = CreateFinder(counter1, searchLimit, maxDistance, heuristicKind);
            var path1 = finder1.FindPath(start, end, grid, includeSafezone);

            Assert.That(counter1.Expansions, Is.LessThanOrEqualTo(searchLimit + 1), $"Trial {trial} exceeded SearchLimit.");

            // Determinism: repeated run on same instance yields exact same path.
            var path2 = finder1.FindPath(start, end, grid, includeSafezone);
            Assert.That(path2, Is.EqualTo(path1), $"Trial {trial} was non-deterministic.");

            if (path1 is null)
            {
                continue;
            }

            if (start == end)
            {
                Assert.That(path1, Is.Empty, $"Trial {trial} expected empty list for start == end.");
                continue;
            }

            AssertValidPath(path1, start, end, grid, allowDiagonals, includeSafezone, maxDistance, trial);

            // Under default zero heuristic with no SearchLimit/MaxDistance cutoff on FullGridNetwork, cost must be optimal.
            if (!scoped && heuristicKind == 0 && maxDistance == 0 && counter1.Expansions <= searchLimit)
            {
                int actualCost = path1.Sum(step => grid[step.X, step.Y] & 0x7F);
                int optimalCost = ComputeDijkstraCost(grid, start, end, allowDiagonals, includeSafezone);
                Assert.That(actualCost, Is.EqualTo(optimalCost), $"Trial {trial} returned suboptimal cost.");
            }
        }
    }

    private static PathFinder CreateFinder(INetwork network, int searchLimit, int maxDistance, int heuristicKind)
    {
        var finder = new PathFinder(network)
        {
            SearchLimit = searchLimit,
            MaximumDistance = maxDistance,
            HeuristicEstimate = heuristicKind == 1 ? 12 : 2,
        };
        string? name = heuristicKind switch
        {
            1 => "manhattan",
            2 => "euclidean",
            3 => "chebyshev",
            _ => "none",
        };
        var heuristic = TestHeuristics.CreateByName(name);
        if (heuristic is not null)
        {
            finder.Heuristic = heuristic;
        }

        return finder;
    }

    private static void AssertValidPath(
        IList<PathResultNode> path,
        Point start,
        Point end,
        byte[,] grid,
        bool allowDiagonals,
        bool includeSafezone,
        int maxDistance,
        int trial)
    {
        Assert.That(path.Count, Is.GreaterThan(0), $"Trial {trial} returned empty path for distinct endpoints.");
        var visited = new HashSet<Point> { start };
        Point expectedPrev = start;

        foreach (var step in path)
        {
            Assert.That(step.PreviousPoint, Is.EqualTo(expectedPrev), $"Trial {trial} broke PreviousPoint chain.");
            int dx = Math.Abs(step.X - expectedPrev.X);
            int dy = Math.Abs(step.Y - expectedPrev.Y);
            Assert.That(dx <= 1 && dy <= 1 && (dx + dy > 0), Is.True, $"Trial {trial} took invalid step delta.");
            if (!allowDiagonals)
            {
                Assert.That(dx + dy, Is.EqualTo(1), $"Trial {trial} took diagonal step in 4-dir mode.");
            }

            byte cell = grid[step.X, step.Y];
            Assert.That(cell & 0x7F, Is.GreaterThan(0), $"Trial {trial} stepped onto blocked tile.");
            if (!includeSafezone)
            {
                Assert.That(cell & 0x80, Is.EqualTo(0), $"Trial {trial} entered excluded safezone.");
            }

            if (maxDistance != 0)
            {
                double detour = start.EuclideanDistanceTo(step.Point) + step.Point.EuclideanDistanceTo(end);
                Assert.That(detour, Is.LessThanOrEqualTo(maxDistance + 1e-12), $"Trial {trial} exceeded MaximumDistance ellipse.");
            }

            Assert.That(visited.Add(step.Point), Is.True, $"Trial {trial} contains a cycle.");
            expectedPrev = step.Point;
        }

        Assert.That(expectedPrev, Is.EqualTo(end), $"Trial {trial} did not terminate at end.");
    }

    private static int ComputeDijkstraCost(byte[,] grid, Point start, Point end, bool allowDiagonals, bool includeSafezone)
    {
        int width = grid.GetLength(0);
        int height = grid.GetLength(1);
        int[,] dist = new int[width, height];
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                dist[x, y] = int.MaxValue;
            }
        }

        dist[start.X, start.Y] = 0;
        var pq = new PriorityQueue<(int X, int Y), int>();
        pq.Enqueue((start.X, start.Y), 0);
        int maxDir = allowDiagonals ? 8 : 4;
        (int Dx, int Dy)[] dirs = [(0, -1), (1, 0), (0, 1), (-1, 0), (1, -1), (1, 1), (-1, 1), (-1, -1)];

        while (pq.TryDequeue(out var pos, out int cost))
        {
            if (cost > dist[pos.X, pos.Y])
            {
                continue;
            }

            if (pos.X == end.X && pos.Y == end.Y)
            {
                return cost;
            }

            for (int i = 0; i < maxDir; i++)
            {
                int nx = pos.X + dirs[i].Dx;
                int ny = pos.Y + dirs[i].Dy;
                if (nx < 0 || nx >= width || ny < 0 || ny >= height)
                {
                    continue;
                }

                byte cell = grid[nx, ny];
                if (!includeSafezone && (cell & 0x80) != 0)
                {
                    continue;
                }

                int stepCost = cell & 0x7F;
                if (stepCost == 0)
                {
                    continue;
                }

                int nextCost = cost + stepCost;
                if (nextCost < dist[nx, ny])
                {
                    dist[nx, ny] = nextCost;
                    pq.Enqueue((nx, ny), nextCost);
                }
            }
        }

        return -1;
    }

    private sealed class CountingNetwork : INetwork
    {
        private readonly INetwork _inner;

        public CountingNetwork(INetwork inner) => _inner = inner;

        public int Expansions { get; private set; }

        public Node? GetNodeAt(Point point) => _inner.GetNodeAt(point);

        public IEnumerable<Node> GetPossibleNextNodes(Node node)
        {
            this.Expansions++;
            return _inner.GetPossibleNextNodes(node);
        }

        public bool Prepare(Point start, Point end, byte[,] grid, bool includeSafezone)
        {
            this.Expansions = 0;
            return _inner.Prepare(start, end, grid, includeSafezone);
        }
    }
}
