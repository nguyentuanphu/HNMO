// <copyright file="SeasonNineTerrainTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.Persistence.Initialization.Updates.SeasonNine;

/// <summary>
/// Tests that Season 9 has the ground of its own client on Blood Castle, Chaos Castle, Loren Market and Uruk Mountain.
/// The cell by cell comparison with the client's files is in <c>client/web/tests/season-nine-ground.test.mjs</c>.
/// </summary>
[TestFixture]
internal class SeasonNineTerrainTest
{
    private const int HeaderSize = 3;

    private static readonly short[] BloodCastles = [11, 12, 13, 14, 15, 16, 17, 52];

    private static readonly short[] ChaosCastles = [18, 19, 20, 21, 22, 23, 53];

    private static readonly short[] UrukMountains = [100, 101];

    // The other maps which both seasons have; MapGroundsTest checks their gates and spawns.
    private static readonly short[] SharedMaps =
        [0, 1, 2, 3, 4, 6, 7, 8, 24, 25, 26, 27, 28, 29, 31, 33, 36, 37, 38, 40, 41, 42, 51, 56, 57, 58, 63];

    private static readonly short[] CorrectedMaps = [.. BloodCastles, .. ChaosCastles, 79, .. UrukMountains];

    /// <summary>
    /// A cell which only the Season 9 client closes, and a cell which is walkable, for each kind of map.
    /// </summary>
    /// <param name="mapNumber">The number of the map.</param>
    /// <param name="blockedX">The x-coordinate of the blocked cell.</param>
    /// <param name="blockedY">The y-coordinate of the blocked cell.</param>
    /// <param name="walkableX">The x-coordinate of the walkable cell.</param>
    /// <param name="walkableY">The y-coordinate of the walkable cell.</param>
    [TestCase(11, 60, 50, 14, 40)]
    [TestCase(52, 60, 50, 14, 40)]
    [TestCase(18, 60, 20, 33, 91)]
    [TestCase(53, 60, 20, 33, 91)]
    [TestCase(79, 20, 20, 127, 145)]
    [TestCase(79, 140, 144, 131, 145)]
    [TestCase(100, 100, 254, 25, 88)]
    [TestCase(101, 100, 255, 25, 88)]
    public async Task NewSeasonNineDatabaseHasTheGroundOfItsClientAsync(short mapNumber, int blockedX, int blockedY, int walkableX, int walkableY)
    {
        var (context, gameConfiguration) = await CreateSeasonNineAsync().ConfigureAwait(false);
        using var _ = context;
        await new SeasonNineTerrainUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        var terrain = new GameMapTerrain(GetMap(gameConfiguration, mapNumber));

        Assert.That(terrain.WalkMap[blockedX, blockedY], Is.False);
        Assert.That(terrain.WalkMap[walkableX, walkableY], Is.True);
    }

    /// <summary>
    /// No cell of a spawn, a gate or an event's spawn which was walkable is blocked by the new ground.
    /// </summary>
    [Test]
    public async Task SpawnsAndGatesStayWalkableAsync()
    {
        var (context, gameConfiguration) = await CreateSeasonNineAsync().ConfigureAwait(false);
        using var _ = context;
        RestoreOldUruk(gameConfiguration);
        var before = CorrectedMaps.ToDictionary(number => number, number => new GameMapTerrain(GetMap(gameConfiguration, number)));
        await new SeasonNineTerrainUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        var blocked = new List<string>();
        var checkedAreas = 0;
        foreach (var number in CorrectedMaps)
        {
            var map = GetMap(gameConfiguration, number);
            var after = new GameMapTerrain(map);
            var events = gameConfiguration.MiniGameDefinitions.Where(game => game.Entrance?.Map == map).SelectMany(game => game.ChangeEvents);
            var areas = map.MonsterSpawns.Concat(events.Select(change => change.SpawnArea).OfType<MonsterSpawnArea>())
                .Select(spawn => (spawn.X1, spawn.Y1, spawn.X2, spawn.Y2, Name: $"spawn {spawn}"))
                .Concat(map.ExitGates.Select(gate => (gate.X1, gate.Y1, gate.X2, gate.Y2, Name: $"exit gate {gate}")))
                .Concat(map.EnterGates.Select(gate => (gate.X1, gate.Y1, gate.X2, gate.Y2, Name: $"enter gate {gate}")));
            foreach (var area in areas)
            {
                checkedAreas++;
                for (int x = area.X1; x <= area.X2; x++)
                {
                    for (int y = area.Y1; y <= area.Y2; y++)
                    {
                        if (before[number].WalkMap[x, y] && !after.WalkMap[x, y])
                        {
                            blocked.Add($"map {number}, {x}/{y}: {area.Name}");
                        }
                    }
                }
            }
        }

        Assert.That(checkedAreas, Is.GreaterThan(CorrectedMaps.Length));
        Assert.That(blocked, Is.Empty, string.Join("\n", blocked));
    }

    /// <summary>
    /// The events open and close the same ground as before: the cells which a player can reach from the entrance differ
    /// only by the one cell which the Season 9 client closes in each castle.
    /// </summary>
    /// <param name="mapNumber">The number of the map.</param>
    /// <param name="closedX">The x-coordinate of the closed cell.</param>
    /// <param name="closedY">The y-coordinate of the closed cell.</param>
    [TestCase(11, 27, 86)]
    [TestCase(18, 23, 75)]
    public async Task EventsOpenTheSameGroundAsync(short mapNumber, int closedX, int closedY)
    {
        var (context, gameConfiguration) = await CreateSeasonNineAsync().ConfigureAwait(false);
        using var _ = context;
        var map = GetMap(gameConfiguration, mapNumber);
        var game = gameConfiguration.MiniGameDefinitions.First(definition => definition.Entrance?.Map == map);
        var before = GetReachableCellsPerStage(map, game);
        await new SeasonNineTerrainUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        var after = GetReachableCellsPerStage(map, game);

        Assert.That(before[^1], Is.Not.EquivalentTo(before[0]), "The events change the ground.");
        Assert.That(after, Has.Count.EqualTo(before.Count));
        for (var i = 0; i < before.Count; i++)
        {
            Assert.That(after[i], Is.SubsetOf(before[i]));
            Assert.That(before[i].Except(after[i]), Is.SubsetOf(new[] { (closedX, closedY) }), $"Stage {i}");
        }
    }

    /// <summary>
    /// A character which was saved on a cell that is closed now is taken to the safezone when it enters the game: that
    /// place is open ground for each map a player can be saved on.
    /// </summary>
    /// <param name="mapNumber">The number of the map the character was saved on.</param>
    [TestCase(79)]
    [TestCase(100)]
    [TestCase(101)]
    public async Task SafezoneOfACharacterOnAClosedCellIsWalkableAsync(short mapNumber)
    {
        var (context, gameConfiguration) = await CreateSeasonNineAsync().ConfigureAwait(false);
        using var _ = context;
        await new SeasonNineTerrainUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        var map = GetMap(gameConfiguration, mapNumber);

        var target = gameConfiguration.GetActiveSpawnMap(map.SafezoneMap, map)!;
        var terrain = new GameMapTerrain(target);
        var gate = target.GetSafezoneGate(terrain)!;

        TestContext.Out.WriteLine($"Map {mapNumber}: map {target.Number}, {gate.X1}/{gate.Y1} to {gate.X2}/{gate.Y2}");
        Assert.That(terrain.GetWalkableCoordinate(gate), Is.Not.Null);
    }

    /// <summary>
    /// The update corrects the original ground of a running server, also when it's applied twice, and keeps an edited one.
    /// </summary>
    [Test]
    public async Task UpdateCorrectsOnlyTheOriginalTerrainAsync()
    {
        var (context, gameConfiguration) = await CreateSeasonNineAsync().ConfigureAwait(false);
        using var _ = context;
        var correctedUruk = GetMap(gameConfiguration, 100).TerrainData!.ToArray();
        RestoreOldUruk(gameConfiguration);
        var editedMaps = new short[] { 12, 19, 101 };
        foreach (var number in editedMaps)
        {
            var edited = GetMap(gameConfiguration, number).TerrainData!.ToArray();
            edited[5000] ^= 4;
            GetMap(gameConfiguration, number).TerrainData = edited;
        }

        var before = gameConfiguration.Maps.ToDictionary(map => map, map => map.TerrainData?.ToArray());

        var update = new SeasonNineTerrainUpdatePlugIn(() => true);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        var afterFirst = gameConfiguration.Maps.ToDictionary(map => map, map => map.TerrainData?.ToArray());
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        foreach (var map in gameConfiguration.Maps)
        {
            Assert.That(map.TerrainData, Is.EqualTo(afterFirst[map]), $"second run, map {map.Number}");
            var isCorrected = map.Discriminator == 0 && (CorrectedMaps.Contains(map.Number) || SharedMaps.Contains(map.Number)) && !editedMaps.Contains(map.Number);
            Assert.That(map.TerrainData, isCorrected ? Is.Not.EqualTo(before[map]) : Is.EqualTo(before[map]), $"map {map.Number}");
        }

        Assert.That(GetMap(gameConfiguration, 100).TerrainData, Is.EqualTo(correctedUruk));
    }

    /// <summary>
    /// Season 6.3 and Arena, which share the initialization, keep the ground of their own client.
    /// </summary>
    [Test]
    public async Task OtherSeasonsAreUnchangedAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var before = gameConfiguration.Maps.Select(map => map.TerrainData?.ToArray()).ToList();

        var update = new SeasonNineTerrainUpdatePlugIn(() => false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(update.RunsOnNewDatabase, Is.False);
        Assert.That(new SeasonNineTerrainUpdatePlugIn(() => true).RunsOnNewDatabase, Is.True);
        Assert.That(gameConfiguration.Maps.Select(map => map.TerrainData), Is.EqualTo(before));
        Assert.That(new GameMapTerrain(GetMap(gameConfiguration, 11)).WalkMap[60, 50], Is.True, "Season 6.3 client: open ground");
    }

    private static async Task<(IContext Context, GameConfiguration GameConfiguration)> CreateSeasonNineAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        await new SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await new SeasonNineMapsAndGatesUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        return (context, gameConfiguration);
    }

    private static GameMapDefinition GetMap(GameConfiguration gameConfiguration, short number)
        => gameConfiguration.Maps.Single(map => map.Number == number && map.Discriminator == 0);

    /// <summary>
    /// The old file of Uruk Mountain had no ground information in its last two rows, and three other cells differed.
    /// </summary>
    private static void RestoreOldUruk(GameConfiguration gameConfiguration)
    {
        foreach (var number in UrukMountains)
        {
            var map = GetMap(gameConfiguration, number);
            var terrain = map.TerrainData!.ToArray();
            terrain.AsSpan(HeaderSize + (254 * 256)).Clear();
            terrain[HeaderSize + (254 * 256)] = 12;
            terrain[HeaderSize + (31 * 256) + 132] = 4;
            terrain[HeaderSize + (34 * 256) + 129] = 12;
            map.TerrainData = terrain;
        }
    }

    private static List<HashSet<(int X, int Y)>> GetReachableCellsPerStage(GameMapDefinition map, MiniGameDefinition game)
    {
        var terrain = new GameMapTerrain(map);
        var result = new List<HashSet<(int X, int Y)>> { GetReachableCells(terrain, game.Entrance!) };
        foreach (var changeEvent in game.ChangeEvents.OrderBy(change => change.Index))
        {
            foreach (var change in changeEvent.TerrainChanges)
            {
                for (int x = change.StartX; x <= change.EndX; x++)
                {
                    for (int y = change.StartY; y <= change.EndY; y++)
                    {
                        terrain.ApplyTerrainAttribute((byte)x, (byte)y, change.TerrainAttribute, change.SetTerrainAttribute, openArea: !change.SetTerrainAttribute);
                    }
                }
            }

            result.Add(GetReachableCells(terrain, game.Entrance!));
        }

        return result;
    }

    private static HashSet<(int X, int Y)> GetReachableCells(GameMapTerrain terrain, Gate entrance)
    {
        var start = terrain.GetWalkableCoordinate(entrance)!.Value;
        var reached = new HashSet<(int X, int Y)> { (start.X, start.Y) };
        var open = new Queue<(int X, int Y)>(reached);
        while (open.TryDequeue(out var cell))
        {
            for (var x = Math.Max(0, cell.X - 1); x <= Math.Min(255, cell.X + 1); x++)
            {
                for (var y = Math.Max(0, cell.Y - 1); y <= Math.Min(255, cell.Y + 1); y++)
                {
                    if (terrain.WalkMap[x, y] && reached.Add((x, y)))
                    {
                        open.Enqueue((x, y));
                    }
                }
            }
        }

        return reached;
    }
}
