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

    /// <summary>GL-LIFE-026.</summary>
    [Test]
    public void NoDataOpensTheFirstHalfOfTheMap()
    {
        var terrain = new GameMapTerrain(null);

        AssertTiles(terrain, Covered(new byte[32_767]));
        Assert.That(terrain.WalkMap[254, 127], Is.True);
        Assert.That(terrain.WalkMap[255, 127], Is.False);
        Assert.That(terrain.WalkMap[0, 128], Is.False);
        Assert.That(terrain.AnyWalkableCoordinate(), Is.EqualTo(new Point(0, 0)));
        Assert.That(CountOpenTiles(terrain), Is.EqualTo(32_767));
        Assert.That(terrain.HasLineOfSight(new(3, 200), new(90, 255)), Is.True, "Uncovered tiles don't block sight");
    }

    /// <summary>GL-LIFE-027, with <see cref="LoadingAgainReplacesEverything"/>.</summary>
    /// <param name="length">The length of the data.</param>
    /// <param name="expected">The expected number of walkable tiles.</param>
    [TestCase(3, 0)]
    [TestCase(10, 7)]
    public void OnlyCoveredTilesAreWalkable(int length, int expected)
    {
        var terrain = new GameMapTerrain(new byte[length]);

        AssertTiles(terrain, Covered(new byte[expected]));
        Assert.That(CountOpenTiles(terrain), Is.EqualTo(expected));
        Assert.That(terrain.AnyWalkableCoordinate(), Is.EqualTo(expected == 0 ? (Point?)null : new Point(0, 0)));
        Assert.That(terrain.HasLineOfSight(new(0, 0), new(255, 255)), Is.True);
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
        Assert.That(terrain.HasLineOfSight(new(10, 10), new(50, 90)), Is.True);

        terrain.LoadTerrainData(null);
        AssertTiles(terrain, Covered(new byte[32_767]));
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
        Assert.That(terrain.AnyWalkableCoordinate(), Is.EqualTo(new Point(7, 9)));
        Assert.That(terrain.RandomWalkableCoordinate(), Is.EqualTo(new Point(8, 9)));
        Assert.That(terrain.HasLineOfSight(new(10, 10), new(50, 90)), Is.False);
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

    [Test]
    public void FlagsOfEachTileAreKept()
    {
        var terrain = new GameMapTerrain([9, 9, 9, 0, 1, 4, 8, 16, 255]);

        Assert.That(Enumerable.Range(0, 7).Select(x => terrain.AttributeMap[x, 0]), Is.EqualTo(new byte[] { 0, 1, 4, 8, 16, 255, 0 }));

        terrain.LoadTerrainData([0, 0, 0]);
        Assert.That(terrain.AttributeMap.Cast<byte>().Any(flags => flags != 0), Is.False);
    }

    [Test]
    public void ChangingOneTileChangesWalkingAndSightButNotTheSafezone()
    {
        var terrain = TerrainBuilder.Filled(0).Set(20, 20, 1).Build();

        terrain.ApplyTerrainAttribute(20, 20, 4, true);
        terrain.ApplyTerrainAttribute(21, 20, 8, true);
        Assert.That((terrain.AttributeMap[20, 20], terrain.AttributeMap[21, 20], terrain.AttributeMap[22, 20]), Is.EqualTo(((byte)5, (byte)8, (byte)0)));
        Assert.That((terrain.WalkMap[20, 20], terrain.WalkMap[21, 20], terrain.WalkMap[22, 20]), Is.EqualTo((false, false, true)));
        Assert.That((terrain.AIgrid[20, 20], terrain.AIgrid[21, 20], terrain.AIgrid[22, 20]), Is.EqualTo(((byte)128, (byte)0, (byte)1)));
        Assert.That((terrain.SafezoneMap[20, 20], terrain.SafezoneMap[21, 20]), Is.EqualTo((true, false)));
        Assert.That(terrain.HasLineOfSight(new(18, 20), new(24, 20)), Is.False);

        terrain.ApplyTerrainAttribute(20, 20, 4, false);
        Assert.That((terrain.AttributeMap[20, 20], terrain.AIgrid[20, 20]), Is.EqualTo(((byte)1, (byte)129)));
        Assert.That(terrain.HasLineOfSight(new(18, 20), new(24, 20)), Is.True, "Missing ground doesn't block sight");

        terrain.LoadTerrainData(new byte[HeaderLength + TileCount]);
        AssertTiles(terrain, new byte[TileCount]);
    }

    [Test]
    public void SafeFlagOfOneTileIsKeptButMakesNoSafezone()
    {
        var terrain = TerrainBuilder.Filled(0).Set(5, 6, 1).Build();

        terrain.ApplyTerrainAttribute(4, 6, 1, true);
        terrain.ApplyTerrainAttribute(5, 6, 1, false);

        Assert.That((terrain.AttributeMap[4, 6], terrain.SafezoneMap[4, 6], terrain.AIgrid[4, 6]), Is.EqualTo(((byte)1, false, (byte)1)));
        Assert.That((terrain.AttributeMap[5, 6], terrain.SafezoneMap[5, 6], terrain.AIgrid[5, 6]), Is.EqualTo(((byte)0, true, (byte)129)));
        Assert.That((terrain.IsSafe(new(4, 6)), terrain.IsSafe(new(5, 6))), Is.EqualTo((false, false)));
    }

    /// <summary>Whoever takes the flag away opens a safezone. With the flag, or after a reload, it protects again.</summary>
    [Test]
    public void OpenSafezone()
    {
        var terrain = TerrainBuilder.Filled(1).Build();
        var tile = new Point(5, 6);
        terrain.ApplyTerrainAttribute(5, 6, 4, true);
        terrain.ApplyTerrainAttribute(5, 6, 4, false);
        Assert.That(terrain.IsSafe(tile), Is.True);
        terrain.ApplyTerrainAttribute(5, 6, 1, false);
        terrain.ApplyTerrainAttribute(5, 6, 1, false);
        Assert.That((terrain.IsSafe(tile), terrain.IsSafe(new(6, 6))), Is.EqualTo((false, true)));
        terrain.ApplyTerrainAttribute(5, 6, 1, true);
        Assert.That(terrain.IsSafe(tile), Is.True);
        terrain.ApplyTerrainAttribute(5, 6, 1, false);
        terrain.LoadTerrainData([.. new byte[HeaderLength], .. Enumerable.Repeat((byte)1, TileCount)]);
        Assert.That(terrain.IsSafe(tile), Is.True);
    }

    [TestCase(29, 8, false, 21, false)]
    [TestCase(29, 8, true, 1, true)]
    [TestCase(28, 8, true, 0, true)]
    [TestCase(8, 8, false, 0, true)]
    [TestCase(9, 8, false, 1, true)]
    [TestCase(5, 8, false, 5, false)]
    public void RemovingClearsOneFlagOrAllExceptTheSafeOne(byte flags, byte removed, bool openArea, byte expected, bool isWalkable)
    {
        var terrain = TerrainBuilder.Filled(4).Set(255, 0, flags).Build();

        terrain.ApplyTerrainAttribute(255, 0, removed, false, openArea);

        Assert.That((terrain.AttributeMap[255, 0], terrain.WalkMap[255, 0]), Is.EqualTo((expected, isWalkable)));
        Assert.That(terrain.WalkMap[0, 255], Is.False, "Only this tile changes");
    }

    [Test]
    public void FirstTileOfAnAreaIsSearchedByColumn()
    {
        var terrain = TerrainBuilder.Filled(4).Set(9, 9, 0).Set(12, 30, 1).Set(12, 40, 0).Set(13, 10, 0).Set(255, 255, 0).Build();

        Assert.That(terrain.GetWalkableCoordinate(new TileArea(10, 10, 20, 40)), Is.EqualTo(new Point(12, 30)));
        Assert.That(terrain.GetWalkableCoordinate(new TileArea(12, 31, 13, 40)), Is.EqualTo(new Point(12, 40)));
        Assert.That(terrain.GetWalkableCoordinate(new TileArea(9, 9, 9, 9)), Is.EqualTo(new Point(9, 9)));
        Assert.That(terrain.GetWalkableCoordinate(new TileArea(250, 250, 255, 255)), Is.EqualTo(new Point(255, 255)));
        Assert.That(terrain.GetWalkableCoordinate(new TileArea(250, 250, 255, 254)), Is.Null);
        Assert.That(terrain.GetWalkableCoordinate(new TileArea(13, 10, 12, 40)), Is.Null, "An area with swapped corners has no tiles");
        Assert.That(terrain.GetWalkableCoordinate(null), Is.Null);
    }

    [TestCase(100, 50, 3, "int 97..104", "int 47..54", 97, 53)]
    [TestCase(1, 0, 3, "int 0..5", "int 0..4", 4, 0)]
    [TestCase(254, 255, 3, "int 251..255", "int 252..255", 254, 252)]
    [TestCase(8, 9, 0, "int 8..9", "int 9..10", 8, 9)]
    [TestCase(0, 200, 255, "int 0..255", "int 0..255", 0, 254)]
    public void TileNearAPointDrawsBothCoordinatesFromTheMap(byte x, byte y, byte radius, string firstDraw, string secondDraw, int drawnX, int drawnY)
    {
        var random = new ScriptedRandomSource(drawnX, drawnY);

        Assert.That(TerrainBuilder.Filled(1).Build().GetRandomCoordinate(new Point(x, y), radius, random), Is.EqualTo(new Point((byte)drawnX, (byte)drawnY)));
        Assert.That(random.Draws, Is.EqualTo(new[] { firstDraw, secondDraw }));
    }

    [TestCase(21, 42, true)]
    [TestCase(22, 42, false)]
    public void TileNearAPointIsTriedTwentyOneTimes(int walkableAttempt, int expectedDraws, bool isFound)
    {
        var terrain = TerrainBuilder.Filled(4).Set(11, 12, 0).Build();
        var script = Enumerable.Range(1, 21).SelectMany(attempt => attempt == walkableAttempt ? new double[] { 11, 12 } : [12, 11]);
        var random = new ScriptedRandomSource(script.ToArray());

        Assert.That(terrain.GetRandomCoordinate(new Point(10, 10), 2, random), Is.EqualTo(isFound ? new Point(11, 12) : new Point(10, 10)));
        Assert.That(random.Draws, Has.Count.EqualTo(expectedDraws));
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

    [Test]
    public void LoadingAgainReplacesTheSelectableTiles()
    {
        var terrain = TerrainBuilder.Filled(4).Set(7, 9, 1).Set(8, 9, 0).Build();
        terrain.LoadTerrainData([0, 0, 0, 4, 0]);
        Assert.That(terrain.AnyWalkableCoordinate(), Is.EqualTo(new Point(1, 0)));
        Assert.That(terrain.RandomWalkableCoordinate(), Is.EqualTo(new Point(1, 0)));

        terrain.LoadTerrainData(new byte[3]);
        Assert.That(terrain.AnyWalkableCoordinate(), Is.Null);
        Assert.That(terrain.RandomWalkableCoordinate(), Is.Null);
    }
}
