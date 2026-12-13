// <copyright file="ExitGateExtensionsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.Pathfinding;
using HNMO.Persistence;

/// <summary>
/// Tests the placement-specific landing-point contract of exit gates.
/// </summary>
[TestFixture]
public class ExitGateExtensionsTest
{
    /// <summary>
    /// The possible points must preserve the existing random-placement bounds without defining how other
    /// consumers interpret the gate rectangle.
    /// </summary>
    [Test]
    public void PossibleLandingPointsMatchRandomPlacementBounds()
    {
        var gate = CreateGate(10, 20, 12, 22);
        var expected = new[]
        {
            new Point(10, 20),
            new Point(10, 21),
            new Point(11, 20),
            new Point(11, 21),
        };

        Assert.That(gate.GetPossibleLandingPoints(), Is.EquivalentTo(expected));
    }

    /// <summary>
    /// Equal bounds describe one landing coordinate, including at the edge of the byte coordinate range.
    /// </summary>
    [Test]
    public void PossibleLandingPointsSupportSinglePointGateAtMapEdge()
    {
        var gate = CreateGate(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue);

        Assert.That(gate.GetPossibleLandingPoints(), Is.EqualTo(new[] { new Point(byte.MaxValue, byte.MaxValue) }));
        Assert.That(gate.GetRandomPoint(), Is.EqualTo(new Point(byte.MaxValue, byte.MaxValue)));
    }

    /// <summary>
    /// Invalid reversed bounds must not be silently normalized into a different landing area.
    /// </summary>
    [Test]
    public void PossibleLandingPointsRejectReversedBounds()
    {
        var gate = CreateGate(12, 22, 10, 20);

        Assert.That(() => gate.GetPossibleLandingPoints().ToList(), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    /// <summary>
    /// Random gate placement and possible-point enumeration must use the same coordinate domain.
    /// </summary>
    [Test]
    public void RandomPointAlwaysBelongsToPossibleLandingPoints()
    {
        var gate = CreateGate(10, 20, 13, 23);
        var possiblePoints = gate.GetPossibleLandingPoints().ToHashSet();

        Assert.That(Enumerable.Range(0, 100).Select(_ => gate.GetRandomPoint()), Is.All.Matches<Point>(possiblePoints.Contains));
    }

    /// <summary>
    /// The walkable placement lands only on walkable landing points of the gate (the domain of
    /// <see cref="ExitGateExtensions.GetRandomPoint"/>), and reaches every one of them.
    /// </summary>
    [Test]
    public void RandomWalkablePointLandsOnEveryWalkableCellAndNoBlockedOne()
    {
        var gate = CreateGate(10, 20, 13, 23);
        var terrainData = new byte[3 + (256 * 256)];
        for (int x = 10; x <= 12; x++)
        {
            for (int y = 20; y <= 22; y++)
            {
                terrainData[3 + (y * 256) + x] = 4;
            }
        }

        var walkable = new[] { new Point(12, 22), new Point(10, 22), new Point(12, 20) };
        foreach (var point in walkable)
        {
            terrainData[3 + (point.Y * 256) + point.X] = 0;
        }

        var terrain = new GameMapTerrain(terrainData);
        var points = Enumerable.Range(0, 300).Select(_ => gate.GetRandomWalkablePoint(terrain)).ToList();

        Assert.That(points, Is.All.Matches<Point>(walkable.Contains));
        Assert.That(points.Distinct(), Is.EquivalentTo(walkable));
    }

    /// <summary>
    /// Without a known terrain, or without a walkable landing point, any landing point of the gate is used.
    /// </summary>
    [Test]
    public void RandomWalkablePointFallsBackToAnyCellOfTheGate()
    {
        var gate = CreateGate(10, 20, 12, 22);
        var all = new[] { new Point(10, 20), new Point(10, 21), new Point(11, 20), new Point(11, 21) };
        var blocked = new byte[3 + (256 * 256)];
        Array.Fill(blocked, (byte)4, 3, 256 * 256);

        Assert.That(Enumerable.Range(0, 200).Select(_ => gate.GetRandomWalkablePoint()).Distinct(), Is.EquivalentTo(all));
        Assert.That(Enumerable.Range(0, 200).Select(_ => gate.GetRandomWalkablePoint(new GameMapTerrain(blocked))).Distinct(), Is.EquivalentTo(all));
        Assert.That(CreateGate(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue).GetRandomWalkablePoint(), Is.EqualTo(new Point(byte.MaxValue, byte.MaxValue)));
        Assert.That(() => CreateGate(12, 22, 10, 20).GetRandomWalkablePoint(), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    /// <summary>
    /// Without a terrain given, the terrain of the gate's map definition is used; it is built once per terrain data,
    /// and again when the map gets new terrain data.
    /// </summary>
    [Test]
    public void RandomWalkablePointUsesTheCachedTerrainOfTheMapDefinition()
    {
        var map = new HNMO.Persistence.BasicModel.GameMapDefinition();
        var terrainData = new byte[3 + (256 * 256)];
        terrainData[3 + (20 * 256) + 10] = 4;
        map.TerrainData = terrainData;
        var gate = CreateGate(10, 20, 12, 20);
        gate.Map = map;

        Assert.That(Enumerable.Range(0, 100).Select(_ => gate.GetRandomWalkablePoint()), Is.All.EqualTo(new Point(11, 20)));
        var terrain = ExitGateExtensions.GetDefinitionTerrain(map);
        Assert.That(ExitGateExtensions.GetDefinitionTerrain(map), Is.SameAs(terrain));

        var newTerrainData = new byte[3 + (256 * 256)];
        newTerrainData[3 + (20 * 256) + 11] = 4;
        map.TerrainData = newTerrainData;
        Assert.That(ExitGateExtensions.GetDefinitionTerrain(map), Is.Not.SameAs(terrain));
        Assert.That(Enumerable.Range(0, 100).Select(_ => gate.GetRandomWalkablePoint()), Is.All.EqualTo(new Point(10, 20)));
    }

    /// <summary>
    /// Every initialized exit gate across all maps must have valid bounds and at least one walkable cell.
    /// </summary>
    [Test]
    public async Task AllInitializedExitGatesHaveAtLeastOneWalkableCellAsync()
    {
        var provider = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        var init = new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(
            provider,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        await init.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var ctx = provider.CreateNewTypedContext(typeof(HNMO.DataModel.Configuration.GameConfiguration), true);
        var cfg = (await ctx.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).First();

        var blocked = new List<string>();
        foreach (var map in cfg.Maps.OrderBy(m => m.Number))
        {
            var terrain = map.TerrainData is { Length: > 0 } ? new GameMapTerrain(map.TerrainData) : null;
            foreach (var gate in map.ExitGates)
            {
                if (terrain is null || gate.X2 < gate.X1 || gate.Y2 < gate.Y1)
                {
                    blocked.Add($"map={map.Number}({map.Name}) gate={gate.GetId()}");
                    continue;
                }

                var maxX = gate.X2 == gate.X1 ? gate.X1 + 1 : gate.X2;
                var maxY = gate.Y2 == gate.Y1 ? gate.Y1 + 1 : gate.Y2;
                var hasWalkable = false;
                for (int x = gate.X1; x < maxX && !hasWalkable; x++)
                {
                    for (int y = gate.Y1; y < maxY; y++)
                    {
                        if (terrain.WalkMap[x, y])
                        {
                            hasWalkable = true;
                            break;
                        }
                    }
                }

                if (!hasWalkable)
                {
                    blocked.Add($"map={map.Number}({map.Name}) gate={gate.GetId()} ({gate.X1},{gate.Y1})..({gate.X2},{gate.Y2})");
                }
            }
        }

        Assert.That(blocked, Is.Empty, "Found fully blocked exit gate(s): " + string.Join("; ", blocked));
    }

    private static DataModel.Configuration.ExitGate CreateGate(byte x1, byte y1, byte x2, byte y2)
    {
        return new HNMO.Persistence.BasicModel.ExitGate
        {
            X1 = x1,
            Y1 = y1,
            X2 = x2,
            Y2 = y2,
        };
    }
}
