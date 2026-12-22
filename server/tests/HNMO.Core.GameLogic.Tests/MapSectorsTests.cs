// <copyright file="MapSectorsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Pathfinding;

/// <summary>
/// Tests the sectors of a map.
/// </summary>
[TestFixture]
internal class MapSectorsTests
{
    /// <summary>GL-LIFE-003.</summary>
    /// <param name="x">The X coordinate.</param>
    /// <param name="y">The Y coordinate.</param>
    /// <param name="expected">The expected index.</param>
    [TestCase(0, 0, 0)]
    [TestCase(31, 31, 0)]
    [TestCase(32, 0, 1)]
    [TestCase(0, 32, 8)]
    [TestCase(125, 130, 35)]
    [TestCase(255, 255, 63)]
    public void IndexCountsRowByRow(byte x, byte y, int expected)
    {
        Assert.That(MapSectors.GetIndex(new(x, y)), Is.EqualTo(expected));
    }

    /// <summary>GL-LIFE-004.</summary>
    [Test]
    public void RangeTouchesNeighbouringSectors()
    {
        Assert.That(MapSectors.RangeMargin + 12, Is.EqualTo(16));
        Assert.That(MapSectors.GetIndicesInRange(new(35, 35), 16), Is.EqualTo(new[] { 0, 1, 8, 9 }));
    }

    /// <summary>GL-LIFE-005.</summary>
    [Test]
    public void MoveChangesTheObservedSectors()
    {
        var before = MapSectors.GetIndicesInRange(new(31, 40), 32);
        var after = MapSectors.GetIndicesInRange(new(64, 40), 32);
        var change = MapSectors.Compare(before, after);

        Assert.That(before, Is.EqualTo(new[] { 0, 1, 8, 9, 16, 17 }));
        Assert.That(after, Is.EqualTo(new[] { 1, 2, 3, 9, 10, 11, 17, 18, 19 }));
        Assert.That(change.Leaving, Is.EqualTo(new[] { 0, 8, 16 }));
        Assert.That(change.Staying, Is.EqualTo(new[] { 1, 9, 17 }));
        Assert.That(change.Entering, Is.EqualTo(new[] { 2, 3, 10, 11, 18, 19 }));
    }

    [Test]
    public void SectorsInRangeAreThoseOfTheTilesInRange()
    {
        var input = new Random(13);
        for (var round = 0; round < 500; round++)
        {
            var center = new Point((byte)input.Next(256), (byte)input.Next(256));
            var range = input.Next(0, 70);
            var expected = new SortedSet<int>();
            for (var x = Math.Max(center.X - range, 0); x <= Math.Min(center.X + range, 255); x++)
            {
                for (var y = Math.Max(center.Y - range, 0); y <= Math.Min(center.Y + range, 255); y++)
                {
                    expected.Add(MapSectors.GetIndex(new((byte)x, (byte)y)));
                }
            }

            Assert.That(MapSectors.GetIndicesInRange(center, range), Is.EqualTo(expected), $"{center}, range {range}");
        }
    }
}
