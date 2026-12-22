// <copyright file="LineOfSightTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Pathfinding;

/// <summary>
/// Tests which tiles can see each other.
/// </summary>
[TestFixture]
internal class LineOfSightTests
{
    private const byte Wall = 4;

    /// <summary>GL-LIFE-012, first case.</summary>
    [Test]
    public void NeighboursSeeEachOtherThroughASealedCorner()
    {
        Assert.That(SealedCorner().Build().HasLineOfSight(new(10, 10), new(11, 11)), Is.True);
    }

    /// <summary>GL-LIFE-012, second case.</summary>
    [Test]
    public void SealedCornerBlocksFartherTiles()
    {
        Assert.That(SealedCorner().Build().HasLineOfSight(new(10, 10), new(12, 12)), Is.False);
        Assert.That(SealedCorner().Build().HasLineOfSight(new(9, 9), new(11, 11)), Is.False, "The corner is next to the target");
    }

    [Test]
    public void CornerWithOneWallIsOpen()
    {
        Assert.That(new TerrainBuilder().Set(11, 10, Wall).Build().HasLineOfSight(new(10, 10), new(12, 12)), Is.True);
        Assert.That(new TerrainBuilder().Set(10, 11, Wall).Build().HasLineOfSight(new(10, 10), new(12, 12)), Is.True);
    }

    /// <summary>GL-LIFE-012, third case, and the sight part of GL-LIFE-011.</summary>
    /// <param name="flags">The flags of the tile in between.</param>
    /// <param name="expected">Whether the line of sight is expected to be free.</param>
    [TestCase(0, true)]
    [TestCase(1, true)]
    [TestCase(4, false)]
    [TestCase(5, false)]
    [TestCase(8, true)]
    [TestCase(16, true)]
    [TestCase(17, true)]
    [TestCase(251, true)]
    [TestCase(255, false)]
    public void OnlyWallsBlock(byte flags, bool expected)
    {
        Assert.That(new TerrainBuilder().Set(11, 10, flags).Build().HasLineOfSight(new(10, 10), new(12, 10)), Is.EqualTo(expected));
    }

    [Test]
    public void WallsOnTheEndpointsDoNotBlock()
    {
        var terrain = new TerrainBuilder().Set(10, 10, Wall).Set(20, 13, Wall).Build();

        Assert.That(terrain.HasLineOfSight(new(10, 10), new(20, 13)), Is.True);
        Assert.That(terrain.HasLineOfSight(new(10, 10), new(10, 10)), Is.True);
    }

    [Test]
    public void StraightLinesSeeExactlyWhenNothingStandsBetween()
    {
        var input = new Random(6);
        for (var round = 0; round < 200; round++)
        {
            int start = input.Next(0, 200), length = input.Next(2, 56), across = input.Next(0, 256), wall = input.Next(0, 256);
            var expected = wall <= start || wall >= start + length;
            var horizontal = new TerrainBuilder().Set(wall, across, Wall).Build();
            var vertical = new TerrainBuilder().Set(across, wall, Wall).Build();

            Assert.That(horizontal.HasLineOfSight(new((byte)start, (byte)across), new((byte)(start + length), (byte)across)), Is.EqualTo(expected));
            Assert.That(vertical.HasLineOfSight(new((byte)across, (byte)start), new((byte)across, (byte)(start + length))), Is.EqualTo(expected));
        }
    }

    [Test]
    public void SightIsSymmetricAndNeverImprovesWithMoreWalls()
    {
        var input = new Random(7);
        var seen = 0;
        var blocked = 0;
        for (var map = 0; map < 40; map++)
        {
            var builder = new TerrainBuilder();
            AddWalls(builder, input, 1500);
            var before = builder.Build();
            AddWalls(builder, input, 1500);
            var after = builder.Build();
            for (var pair = 0; pair < 2000; pair++)
            {
                var from = new Point((byte)input.Next(256), (byte)input.Next(256));
                var to = new Point((byte)Math.Clamp(from.X + input.Next(-20, 21), 0, 255), (byte)Math.Clamp(from.Y + input.Next(-20, 21), 0, 255));
                var sight = before.HasLineOfSight(from, to);
                var sightAfter = after.HasLineOfSight(from, to);

                Assert.That(before.HasLineOfSight(to, from), Is.EqualTo(sight), $"{from} and {to}");
                Assert.That(sightAfter && !sight, Is.False, $"{from} to {to} opened");
                seen += sight ? 1 : 0;
                blocked += sight ? 0 : 1;
            }
        }

        Assert.That(seen, Is.GreaterThan(1000));
        Assert.That(blocked, Is.GreaterThan(1000));
    }

    [Test]
    public void OpenMapIsVisibleFromCornerToCorner()
    {
        var terrain = new GameMapTerrain(null);
        var input = new Random(8);

        Assert.That(terrain.HasLineOfSight(new(0, 0), new(255, 255)), Is.True);
        Assert.That(terrain.HasLineOfSight(new(0, 255), new(255, 0)), Is.True);
        for (var i = 0; i < 5000; i++)
        {
            Assert.That(terrain.HasLineOfSight(new((byte)input.Next(256), (byte)input.Next(256)), new((byte)input.Next(256), (byte)input.Next(256))), Is.True);
        }
    }

    /// <summary>
    /// Pins the tiles which a slanted line crosses: when it passes exactly between two tiles, it steps diagonally first.
    /// </summary>
    [Test]
    public void SlantedLineStepsDiagonallyOnATie()
    {
        Assert.That(FindCrossedTiles(new(14, 12)), Is.EqualTo(new[] { (11, 11), (12, 11), (13, 12) }));
        Assert.That(FindCrossedTiles(new(12, 14)), Is.EqualTo(new[] { (11, 11), (11, 12), (12, 13) }));
        Assert.That(FindCrossedTiles(new(14, 8)), Is.EqualTo(new[] { (11, 9), (12, 9), (13, 8) }));
    }

    /// <summary>GL-LIFE-021.</summary>
    [Test]
    public void WallOnTheDiagonalStepBlocksBothWays()
    {
        var terrain = new TerrainBuilder().Set(11, 11, Wall).Build();

        Assert.That(terrain.HasLineOfSight(new(10, 10), new(12, 11)), Is.False);
        Assert.That(terrain.HasLineOfSight(new(12, 11), new(10, 10)), Is.False);
    }

    private static List<(int X, int Y)> FindCrossedTiles(Point target)
    {
        var tiles = Enumerable.Range(8, 8).SelectMany(x => Enumerable.Range(8, 8).Select(y => (x, y)));
        return tiles.Where(tile => !new TerrainBuilder().Set(tile.x, tile.y, Wall).Build().HasLineOfSight(new(10, 10), target)).ToList();
    }

    private static TerrainBuilder SealedCorner() => new TerrainBuilder().Set(11, 10, Wall).Set(10, 11, Wall);

    private static void AddWalls(TerrainBuilder builder, Random input, int count)
    {
        for (var i = 0; i < count; i++)
        {
            builder.Set(input.Next(256), input.Next(256), Wall);
        }
    }
}
