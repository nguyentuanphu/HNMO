// <copyright file="GameMapTerrainTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests reading terrain files and the selection of walkable tiles.
/// </summary>
[TestFixture]
internal class GameMapTerrainTests
{
    private const int HeaderLength = 3;
    private const int TileCount = 256 * 256;

    /// <summary>Stands for a tile which the data doesn't cover: not walkable, not safe, and it doesn't block sight.</summary>
    private const byte Uncovered = 2;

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
    public void NoDataOpensTheFirstHalfOfTheMap()
    {
        var terrain = new GameMapTerrain(null);

        AssertTiles(terrain, Covered(new byte[32_767]));
        Assert.That(terrain.WalkMap[254, 127], Is.True);
        Assert.That(terrain.WalkMap[255, 127], Is.False);
        Assert.That(terrain.WalkMap[0, 128], Is.False);
        Assert.That(terrain.AnyWalkableCoordinate(), Is.EqualTo(((byte)0, (byte)0)));
        Assert.That(CountOpenTiles(terrain), Is.EqualTo(32_767));
        Assert.That(terrain.HasLineOfSight((3, 200), (90, 255)), Is.True, "Uncovered tiles don't block sight");
    }

    [TestCase(3, 0)]
    [TestCase(10, 7)]
    public void OnlyCoveredTilesAreWalkable(int length, int expected)
    {
        var terrain = new GameMapTerrain(new byte[length]);

        AssertTiles(terrain, Covered(new byte[expected]));
        Assert.That(CountOpenTiles(terrain), Is.EqualTo(expected));
        Assert.That(terrain.AnyWalkableCoordinate(), Is.EqualTo(expected == 0 ? null : ((byte)0, (byte)0)));
        Assert.That(terrain.HasLineOfSight((0, 0), (255, 255)), Is.True);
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

            var expected = Covered([]);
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
        AssertTiles(terrain, Covered([1]));
        Assert.That(terrain.HasLineOfSight((10, 10), (50, 90)), Is.True);

        terrain.LoadTerrainData(null);
        AssertTiles(terrain, Covered(new byte[32_767]));
    }

    [Test]
    public void LoadingAgainReplacesTheSelectableTiles()
    {
        var terrain = TerrainBuilder.Filled(4).Set(7, 9, 1).Set(8, 9, 0).Build();
        terrain.LoadTerrainData([0, 0, 0, 4, 0]);
        Assert.That(terrain.AnyWalkableCoordinate(), Is.EqualTo(((byte)1, (byte)0)));
        Assert.That(terrain.RandomWalkableCoordinate(), Is.EqualTo(((byte)1, (byte)0)));

        terrain.LoadTerrainData(new byte[3]);
        Assert.That(terrain.AnyWalkableCoordinate(), Is.Null);
        Assert.That(terrain.RandomWalkableCoordinate(), Is.Null);
    }

    [Test]
    public void RejectedDataLeavesTheMapAsItWas()
    {
        var terrain = TerrainBuilder.Filled(4).Set(7, 9, 1).Set(8, 9, 0).Build();
        var expected = Enumerable.Repeat((byte)4, TileCount).ToArray();
        expected[(9 * 256) + 7] = 1;
        expected[(9 * 256) + 8] = 0;

        Assert.That(() => terrain.LoadTerrainData(new byte[2]), Throws.InstanceOf<ArgumentOutOfRangeException>());
        AssertTiles(terrain, expected);
        Assert.That(terrain.AnyWalkableCoordinate(), Is.EqualTo(((byte)7, (byte)9)));
        Assert.That(terrain.RandomWalkableCoordinate(), Is.EqualTo(((byte)8, (byte)9)));
        Assert.That(terrain.HasLineOfSight((10, 10), (50, 90)), Is.False);
    }

    [Test]
    public void RandomCoordinateIsDrawnFromWalkableTilesOutsideTheSafezoneInColumnOrder()
    {
        var terrain = TerrainBuilder.Filled(4).Set(5, 9, 0).Set(7, 1, 0).Set(5, 2, 0).Set(6, 6, 1).Build();
        var expected = new (byte X, byte Y)?[] { (5, 2), (5, 9), (7, 1) };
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
        Assert.That(terrain.Build().AnyWalkableCoordinate(), Is.EqualTo(((byte)3, (byte)200)));

        terrain.Set(90, 7, 1).Set(90, 5, 1).Set(91, 0, 1);
        Assert.That(terrain.Build().AnyWalkableCoordinate(), Is.EqualTo(((byte)90, (byte)5)));
    }

    private static byte[] Covered(byte[] tiles) => [.. tiles, .. Enumerable.Repeat(Uncovered, TileCount - tiles.Length)];

    /// <summary>Takes the number from the range of the draw. A list without tiles costs no draw.</summary>
    private static int CountOpenTiles(GameMapTerrain terrain)
    {
        var random = new ScriptedRandomSource(0);
        terrain.RandomWalkableCoordinate(random);
        return random.Draws.Count == 0 ? 0 : int.Parse(random.Draws[0]["int 0..".Length..], System.Globalization.CultureInfo.InvariantCulture);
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
