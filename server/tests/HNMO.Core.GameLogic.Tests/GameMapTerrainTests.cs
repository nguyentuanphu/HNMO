// <copyright file="GameMapTerrainTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Pathfinding;

/// <summary>
/// Tests reading terrain files and the selection of walkable tiles.
/// </summary>
[TestFixture]
internal class GameMapTerrainTests
{
    private const int HeaderLength = 3;
    private const int TileCount = 256 * 256;

    /// <summary>GL-LIFE-011, except for the sight, which <see cref="LineOfSightTests"/> covers.</summary>
    [Test]
    public void TileFlagsDecideWalkingAndSafety()
    {
        var terrain = new GameMapTerrain([9, 9, 9, 0, 1, 4, 8, 16, 17]);
        var tiles = Enumerable.Range(0, 6).ToArray();

        Assert.That(tiles.Select(x => terrain.WalkMap[x, 0]), Is.EqualTo(new[] { true, true, false, false, false, false }));
        Assert.That(tiles.Select(x => terrain.SafezoneMap[x, 0]), Is.EqualTo(new[] { false, true, false, false, false, false }));
        Assert.That(tiles.Select(x => terrain.AIgrid[x, 0]), Is.EqualTo(new byte[] { 1, 129, 0, 0, 0, 0 }));
    }

    [Test]
    public void NoDataIsAnOpenMapWithoutSafezone()
    {
        AssertTiles(new GameMapTerrain(null), new byte[TileCount]);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void DataShorterThanItsHeaderIsRejected(int length)
    {
        Assert.That(() => new GameMapTerrain(new byte[length]), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    [Test]
    public void SurplusByteReplacesTheFirstTile()
    {
        var data = new byte[HeaderLength + TileCount + 1];
        data[HeaderLength] = 4;
        data[^1] = 1;
        var terrain = new GameMapTerrain(data);

        Assert.That(terrain.SafezoneMap[0, 0], Is.True);
        Assert.That(terrain.SafezoneMap[1, 0], Is.False);
    }

    [Test]
    public void AnyLengthAndContentMatchesTheTileFlags()
    {
        var input = new Random(5);
        foreach (var tileBytes in new[] { 0, 1, 255, 256, 257, 40_000, TileCount - 1, TileCount, TileCount + 1, TileCount + 700 })
        {
            var data = new byte[HeaderLength + tileBytes];
            input.NextBytes(data);
            for (var i = HeaderLength; i < data.Length; i++)
            {
                data[i] = input.Next(3) == 0 ? data[i] : (byte)(data[i] & 1);
            }

            var expected = new byte[TileCount];
            for (var i = 0; i < tileBytes; i++)
            {
                expected[i % TileCount] = data[HeaderLength + i];
            }

            AssertTiles(new GameMapTerrain(data), expected);
        }
    }

    [Test]
    public void LoadingAgainReplacesEverything()
    {
        var terrain = TerrainBuilder.Filled(4).Build();
        terrain.LoadTerrainData([0, 0, 0, 1]);
        var expected = new byte[TileCount];
        expected[0] = 1;
        AssertTiles(terrain, expected);
        Assert.That(terrain.HasLineOfSight(new(10, 10), new(50, 90)), Is.True);

        terrain.LoadTerrainData(null);
        AssertTiles(terrain, new byte[TileCount]);
    }

    [Test]
    public void RandomCoordinateIsDrawnFromWalkableTilesOutsideTheSafezoneInColumnOrder()
    {
        var terrain = TerrainBuilder.Filled(4).Set(5, 9, 0).Set(7, 1, 0).Set(5, 2, 0).Set(6, 6, 1).Build();
        var expected = new Point?[] { new(5, 2), new(5, 9), new(7, 1) };
        for (var roll = 0; roll < expected.Length; roll++)
        {
            var random = new ScriptedRandomSource(roll);

            Assert.That(terrain.RandomWalkableCoordinate(random), Is.EqualTo(expected[roll]));
            Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..3" }));
        }

        Assert.That(expected, Does.Contain(terrain.RandomWalkableCoordinate()));
    }

    [Test]
    public void RandomCoordinateOfAClosedMapCostsNoDraw()
    {
        var random = new ScriptedRandomSource();

        Assert.That(TerrainBuilder.Filled(4).Set(6, 6, 1).Build().RandomWalkableCoordinate(random), Is.Null);
        Assert.That(random.Draws, Is.Empty);
    }

    [Test]
    public void AnyCoordinatePrefersTheSafezone()
    {
        var terrain = TerrainBuilder.Filled(4);
        Assert.That(terrain.Build().AnyWalkableCoordinate(), Is.Null);

        terrain.Set(3, 200, 0).Set(4, 1, 0);
        Assert.That(terrain.Build().AnyWalkableCoordinate(), Is.EqualTo(new Point(3, 200)));

        terrain.Set(90, 7, 1).Set(90, 5, 1).Set(91, 0, 1);
        Assert.That(terrain.Build().AnyWalkableCoordinate(), Is.EqualTo(new Point(90, 5)));
    }

    private static void AssertTiles(GameMapTerrain terrain, byte[] flags)
    {
        var wrong = Enumerable.Range(0, TileCount).Count(i =>
        {
            var (x, y) = (i % 256, i / 256);
            var safe = flags[i] == 1;
            var walkable = flags[i] <= 1;
            return terrain.SafezoneMap[x, y] != safe
                || terrain.WalkMap[x, y] != walkable
                || terrain.AIgrid[x, y] != (safe ? 129 : walkable ? 1 : 0);
        });
        Assert.That(wrong, Is.Zero, "Number of wrong tiles");
    }
}
