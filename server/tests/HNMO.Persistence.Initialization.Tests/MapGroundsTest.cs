// <copyright file="MapGroundsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;

/// <summary>
/// Tests that the server walks on the ground which the client of its season shows, in new and in existing databases.
/// </summary>
[TestFixture]
internal class MapGroundsTest
{
    private const int HeaderSize = 3;

    /// <summary>The cells which the replaced ground files had: file name, then (offset, count, value) of each run.</summary>
    private static readonly Dictionary<string, int[][]> OldCells = ReadOldCells();

    private static readonly (string FileName, short[] Maps)[] SeasonSixFiles =
    [
        ("Terrain1.att", [0]), ("Terrain3.att", [2]), ("Terrain5.att", [4]), ("Terrain8.att", [7]), ("Terrain9.att", [8]),
        ("Terrain11.att", [10]), ("Terrain25.att", [24, 25, 26, 27, 28, 29, 36]), ("Terrain32.att", [31]),
        ("Terrain39.att", [38]), ("Terrain41.att", [40]), ("Terrain42.att", [41]), ("Terrain43.att", [42]),
        ("Terrain52.att", [51]), ("Terrain59.att", [58]),
    ];

    private static readonly (string FileName, short[] Maps)[] SeasonNineOnlyFiles =
    [
        ("Terrain92.att", [91, 92]), ("Terrain96.att", [95, 96]), ("Terrain99.att", [98, 99]), ("Terrain103.att", [102]),
    ];

    private static readonly short[] MapsWithSeasonNineGround =
        [0, 1, 2, 3, 4, 6, 7, 8, 10, 24, 25, 26, 27, 28, 29, 31, 33, 36, 37, 38, 40, 41, 42, 51, 56, 57, 58, 63];

    /// <summary>New databases have the ground of the client.</summary>
    /// <param name="season">The season.</param>
    /// <param name="mapNumber">The map.</param>
    /// <param name="openX">The x coordinate of a cell which only the client had open.</param>
    /// <param name="openY">The y coordinate of a cell which only the client had open.</param>
    /// <returns>The task.</returns>
    [TestCase(6, 51, 210, 112)]
    [TestCase(9, 6, 62, 125)]
    public async Task NewDatabaseHasTheGroundOfTheClientAsync(int season, short mapNumber, int openX, int openY)
    {
        var (context, configuration) = season == 9 ? await CreateSeasonNineAsync().ConfigureAwait(false) : await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;

        Assert.That(new GameMapTerrain(GetMap(configuration, mapNumber)).WalkMap[openX, openY], Is.True);
    }

    /// <summary>Existing Season 6.3, Arena and Classic databases get the ground; a ground which the host edited is kept.</summary>
    /// <param name="isClassic">If set, the update of the Classic databases runs.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task UpdateCorrectsOnlyTheOriginalGroundAsync(bool isClassic)
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var expected = configuration.Maps.ToDictionary(map => map, map => map.TerrainData?.ToArray());
        RestoreOldGrounds(configuration, SeasonSixFiles);
        var edited = GetMap(configuration, 2);
        edited.TerrainData![5000] ^= 4;
        expected[edited] = edited.TerrainData.ToArray();
        UpdatePlugInBase update = isClassic ? new MapGroundsUpdatePlugIn097d() : new MapGroundsUpdatePlugIn();

        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        AssertGrounds(configuration, expected);
        Assert.That(update.DataInitializationKey, Is.EqualTo(isClassic ? Version097d.DataInitialization.Id : VersionSeasonSix.DataInitialization.Id));
    }

    /// <summary>
    /// An existing Season 9 database gets the grounds, gates and spawns of a new one, in either order of the two updates.
    /// </summary>
    /// <param name="isSeasonSixUpdateFirst">If set, the update of Season 6.3 runs before the one of Season 9.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ExistingSeasonNineDatabaseEqualsANewOneAsync(bool isSeasonSixUpdateFirst)
    {
        var (newContext, expected) = await CreateSeasonNineAsync().ConfigureAwait(false);
        var (context, configuration) = await CreateSeasonNineAsync(false).ConfigureAwait(false);
        using var a = newContext;
        using var b = context;
        RestoreOldGrounds(configuration, [.. SeasonSixFiles, .. SeasonNineOnlyFiles]);
        List<UpdatePlugInBase> updates = [new SeasonNineTerrainUpdatePlugIn(() => true), new MapGroundsUpdatePlugIn()];
        if (isSeasonSixUpdateFirst)
        {
            updates.Reverse();
        }

        foreach (var update in updates)
        {
            await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        foreach (var map in expected.Maps)
        {
            var actual = configuration.Maps.Single(m => m.Number == map.Number && m.Discriminator == map.Discriminator);
            Assert.That(actual.TerrainData, Is.EqualTo(map.TerrainData), $"map {map.Number}");
            Assert.That(Places(actual), Is.EquivalentTo(Places(map)), $"map {map.Number}");
        }
    }

    /// <summary>A Season 9 map whose ground the host edited keeps its ground, gates and spawns; so does a gate which the host moved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonNineKeepsWhatTheHostChangedAsync()
    {
        var (context, configuration) = await CreateSeasonNineAsync(false).ConfigureAwait(false);
        using var _ = context;
        var dungeon = GetMap(configuration, 1);
        dungeon.TerrainData = dungeon.TerrainData!.ToArray();
        dungeon.TerrainData[5000] ^= 4;
        var ground = dungeon.TerrainData.ToArray();
        var places = Places(dungeon);
        var movedGate = GetMap(configuration, 3).EnterGates.Single(gate => gate.Number == 25);
        (movedGate.X1, movedGate.Y1, movedGate.X2, movedGate.Y2) = (170, 100, 171, 101);

        await new SeasonNineTerrainUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That(dungeon.TerrainData, Is.EqualTo(ground));
        Assert.That(Places(dungeon), Is.EquivalentTo(places));
        Assert.That((movedGate.X1, movedGate.Y1, movedGate.X2, movedGate.Y2), Is.EqualTo(((byte)170, (byte)100, (byte)171, (byte)101)));
    }

    /// <summary>Every monster, gate and safe zone of the maps has an open cell on the new ground.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCase(6)]
    [TestCase(9)]
    public async Task MonstersAndGatesHaveOpenGroundAsync(int season)
    {
        var (context, configuration) = season == 9 ? await CreateSeasonNineAsync().ConfigureAwait(false) : await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var numbers = season == 9
            ? [.. MapsWithSeasonNineGround, .. SeasonNineOnlyFiles.SelectMany(file => file.Maps)]
            : SeasonSixFiles.SelectMany(file => file.Maps).ToArray();

        var blocked = new List<string>();
        foreach (var map in numbers.Select(number => GetMap(configuration, number)))
        {
            var terrain = new GameMapTerrain(map);
            blocked.AddRange(map.MonsterSpawns
                .Where(spawn => spawn.MonsterDefinition?.ObjectKind is NpcObjectKind.Monster or NpcObjectKind.Guard)
                .Where(spawn => !HasOpenCell(terrain, spawn.X1, spawn.Y1, spawn.X2, spawn.Y2))
                .Select(spawn => $"map {map.Number}: spawn {spawn}"));
            blocked.AddRange(map.ExitGates.Cast<Gate>().Concat(map.EnterGates)
                .Where(gate => !HasOpenCell(terrain, gate.X1, gate.Y1, gate.X2, gate.Y2))
                .Select(gate => $"map {map.Number}: gate {gate.X1}/{gate.Y1} to {gate.X2}/{gate.Y2}"));
            var target = configuration.GetActiveSpawnMap(map.SafezoneMap, map);
            var targetTerrain = target is null ? null : new GameMapTerrain(target);
            if (target?.GetSafezoneGate(targetTerrain!) is not { } safezone || targetTerrain!.GetWalkableCoordinate(safezone) is null)
            {
                blocked.Add($"map {map.Number}: no safe zone");
            }
        }

        Assert.That(blocked, Is.Empty, string.Join("\n", blocked));
    }

    private static bool HasOpenCell(GameMapTerrain terrain, byte x1, byte y1, byte x2, byte y2)
    {
        for (int x = Math.Min(x1, x2); x <= Math.Max(x1, x2); x++)
        {
            for (int y = Math.Min(y1, y2); y <= Math.Max(y1, y2); y++)
            {
                if (terrain.WalkMap[x, y])
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static List<string> Places(GameMapDefinition map)
        => [
            .. map.MonsterSpawns.Select(s => $"spawn {s.MonsterDefinition?.Number} {s.X1} {s.Y1} {s.X2} {s.Y2}"),
            .. map.EnterGates.Select(g => $"enter {g.Number} {g.X1} {g.Y1} {g.X2} {g.Y2}"),
            .. map.ExitGates.Select(g => $"exit {g.IsSpawnGate} {g.X1} {g.Y1} {g.X2} {g.Y2}"),
        ];

    private static async Task<(IContext Context, GameConfiguration GameConfiguration)> CreateSeasonNineAsync(bool withGrounds = true)
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        await new SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await new SeasonNineMapsAndGatesUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        if (withGrounds)
        {
            await new SeasonNineTerrainUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        return (context, configuration);
    }

    private static GameMapDefinition GetMap(GameConfiguration configuration, short number)
        => configuration.Maps.Single(map => map.Number == number && map.Discriminator == 0);

    private static void AssertGrounds(GameConfiguration configuration, Dictionary<GameMapDefinition, byte[]?> expected)
    {
        foreach (var map in configuration.Maps)
        {
            Assert.That(map.TerrainData, Is.EqualTo(expected[map]), $"map {map.Number}");
        }
    }

    private static void RestoreOldGrounds(GameConfiguration configuration, IEnumerable<(string FileName, short[] Maps)> files)
    {
        foreach (var (fileName, maps) in files)
        {
            foreach (var map in maps.Select(number => GetMap(configuration, number)))
            {
                var terrain = map.TerrainData!.ToArray();
                foreach (var run in OldCells[fileName])
                {
                    terrain.AsSpan(run[0], run[1]).Fill((byte)run[2]);
                }

                Assert.That(terrain, Has.Length.EqualTo(HeaderSize + (256 * 256)));
                map.TerrainData = terrain;
            }
        }
    }

    private static Dictionary<string, int[][]> ReadOldCells()
    {
        using var stream = typeof(MapGroundsTest).Assembly.GetManifestResourceStream("old-map-grounds.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, int[][]>>(stream)!;
    }
}
