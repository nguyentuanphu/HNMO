// <copyright file="KarutanTerrainTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Persistence.Initialization.Updates;

/// <summary>
/// Tests that the ground of Karutan 1 and 2 isn't one column off.
/// </summary>
[TestFixture]
internal class KarutanTerrainTest
{
    private const int HeaderSize = 3;

    private const int CellCount = 256 * 256;

    /// <summary>
    /// Every terrain file has the header which the server skips, and one byte for each cell.
    /// </summary>
    [Test]
    public void EveryTerrainFileHasTheHeaderAndAllCells()
    {
        var assembly = typeof(FixKarutanTerrainUpdatePlugIn).Assembly;
        var wrong = new List<string>();
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.EndsWith(".att", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var header = new byte[HeaderSize];
            stream.ReadExactly(header);
            if (stream.Length != HeaderSize + CellCount || header[1] != 0xFF || header[2] != 0xFF)
            {
                wrong.Add($"{name}: {stream.Length} bytes, header {Convert.ToHexString(header)}");
            }
        }

        Assert.That(wrong, Is.Empty);
    }

    /// <summary>
    /// The walkable cells next to a wall of each map, as the game's own map files have them.
    /// </summary>
    /// <param name="mapNumber">The number of the map.</param>
    /// <param name="blockedX">The x-coordinate of a blocked cell.</param>
    /// <param name="walkableX">The x-coordinate of a walkable cell.</param>
    /// <param name="y">The y-coordinate of both.</param>
    [TestCase(80, 207, 211, 16)]
    [TestCase(81, 160, 165, 8)]
    public async Task NewDatabaseHasTheGroundOfTheGameAsync(int mapNumber, int blockedX, int walkableX, int y)
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var terrain = new GameMapTerrain(GetMap(gameConfiguration, mapNumber));

        Assert.That(terrain.WalkMap[blockedX, y], Is.False);
        Assert.That(terrain.WalkMap[walkableX, y], Is.True);
    }

    /// <summary>
    /// The update corrects the original terrain of a running server, also when it's applied twice, and keeps an edited one.
    /// </summary>
    [Test]
    public async Task UpdateCorrectsOnlyTheOriginalTerrainAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var karutan1 = GetMap(gameConfiguration, 80);
        var karutan2 = GetMap(gameConfiguration, 81);
        var corrected1 = karutan1.TerrainData!.ToArray();
        karutan1.TerrainData = ToOldSeed(corrected1);
        var edited = ToOldSeed(karutan2.TerrainData!);
        edited[5000] ^= 4;
        karutan2.TerrainData = edited.ToArray();
        var others = gameConfiguration.Maps.Where(map => map.Number is not (80 or 81)).Select(map => map.TerrainData).ToList();

        var update = new FixKarutanTerrainUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(karutan1.TerrainData, Is.EqualTo(corrected1));
        Assert.That(karutan2.TerrainData, Is.EqualTo(edited));
        Assert.That(gameConfiguration.Maps.Where(map => map.Number is not (80 or 81)).Select(map => map.TerrainData), Is.EqualTo(others));
    }

    private static GameMapDefinition GetMap(GameConfiguration gameConfiguration, int number)
        => gameConfiguration.Maps.Single(map => map.Number == number && map.Discriminator == 0);

    private static byte[] ToOldSeed(byte[] terrain) => [0x00, 0xFF, .. terrain.AsSpan(HeaderSize), 0x00, 0x00];
}
