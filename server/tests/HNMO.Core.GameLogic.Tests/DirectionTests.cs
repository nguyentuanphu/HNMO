// <copyright file="DirectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>
/// Tests the directions between tiles.
/// </summary>
[TestFixture]
internal class DirectionTests
{
    /// <summary>GL-LIFE-010.</summary>
    /// <param name="x">The change of X.</param>
    /// <param name="y">The change of Y.</param>
    /// <param name="expected">The expected direction.</param>
    [TestCase(0, 0, Direction.Undefined)]
    [TestCase(-1, -1, Direction.West)]
    [TestCase(0, -1, Direction.SouthWest)]
    [TestCase(1, -1, Direction.South)]
    [TestCase(1, 0, Direction.SouthEast)]
    [TestCase(1, 1, Direction.East)]
    [TestCase(0, 1, Direction.NorthEast)]
    [TestCase(-1, 1, Direction.North)]
    [TestCase(-1, 0, Direction.NorthWest)]
    [TestCase(5, 5, Direction.East)]
    [TestCase(100, 41, Direction.SouthEast)]
    [TestCase(100, 42, Direction.East)]
    public void DirectionFollowsTheChange(int x, int y, Direction expected)
    {
        Assert.That(new Point(120, 120).GetDirectionTo(new((byte)(120 + x), (byte)(120 + y))), Is.EqualTo(expected));
    }

    [Test]
    public void UndefinedIsZero()
    {
        Assert.That((int)Direction.Undefined, Is.Zero);
    }

    [Test]
    public void DirectionIsTheClosestOfAllEight()
    {
        var steps = new Dictionary<Direction, (int X, int Y)>();
        foreach (var (x, y) in Enumerable.Range(0, 9).Select(i => ((i % 3) - 1, (i / 3) - 1)).Where(step => step != (0, 0)))
        {
            steps.Add(new Point(50, 50).GetDirectionTo(new((byte)(50 + x), (byte)(50 + y))), (x, y));
        }

        var input = new Random(14);
        for (var i = 0; i < 20_000; i++)
        {
            var from = new Point((byte)input.Next(256), (byte)input.Next(256));
            var to = new Point((byte)input.Next(256), (byte)input.Next(256));
            if (from == to)
            {
                continue;
            }

            var closest = steps.MaxBy(step => (((to.X - from.X) * step.Value.X) + ((to.Y - from.Y) * step.Value.Y)) / Math.Sqrt((step.Value.X * step.Value.X) + (step.Value.Y * step.Value.Y)));
            Assert.That(from.GetDirectionTo(to), Is.EqualTo(closest.Key), $"{from} to {to}");
        }
    }
}
