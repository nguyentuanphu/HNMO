// <copyright file="BotMapRegionsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;
using HNMO.Pathfinding;
using MonsterSpawnArea = HNMO.Persistence.BasicModel.MonsterSpawnArea;

/// <summary>
/// Tests how <see cref="BotMapRegions"/> and <see cref="BotMapZones"/> split the terrain of a map.
/// </summary>
[TestFixture]
public class BotMapRegionsTest
{
    /// <summary>
    /// Two walkable blocks separated by walls are two regions, and each block is the zone of the warp
    /// entry leading into it.
    /// </summary>
    [Test]
    public void FloorsWhichCannotBeWalkedBetweenAreSeparateRegions()
    {
        var (map, lowerWarp, upperWarp) = BotMapFloorTest.AddTwoFloorMap(GameContextTestHelper.CreateGameContext(), 1);
        var regions = BotMapRegions.Get(map);
        var lowerRegion = regions.GetRegion(new Point(12, 12));
        var upperRegion = regions.GetRegion(new Point(202, 202));

        Assert.That(regions.RegionCount, Is.EqualTo(2));
        Assert.That(lowerRegion, Is.Not.Zero);
        Assert.That(upperRegion, Is.Not.Zero.And.Not.EqualTo(lowerRegion));
        Assert.That(regions.GetRegion(new Point(100, 100)), Is.Zero, "a wall belongs to no region");

        var upperArea = new MonsterSpawnArea { X1 = 203, X2 = 203, Y1 = 203, Y2 = 203 };
        Assert.That(regions.IsAreaWithin(upperArea, [upperRegion], 12, 6), Is.True);
        Assert.That(regions.IsAreaWithin(upperArea, [lowerRegion], 12, 6), Is.False);

        var zones = regions.GetZones([lowerWarp.Gate!, upperWarp.Gate!]);
        Assert.That(zones.GetZone(new Point(15, 15)), Is.Zero);
        Assert.That(zones.GetZone(new Point(203, 203)), Is.EqualTo(1));
        Assert.That(zones.GetZone(new Point(100, 100)), Is.EqualTo(-1), "a wall belongs to no zone");
        Assert.That(zones.IsAreaWithin(upperArea, 1, 12, 6), Is.True);
    }

    /// <summary>
    /// A spawn area which reaches into the zones of two entries belongs to the one holding most of it.
    /// </summary>
    [Test]
    public void AreaBelongsToTheZoneWhichHoldsMostOfIt()
    {
        var (map, firstWarp, secondWarp) = BotMapFloorTest.AddCorridorMap(GameContextTestHelper.CreateGameContext(), 1);
        var zones = BotMapRegions.Get(map).GetZones([firstWarp.Gate!, secondWarp.Gate!]);

        Assert.That(zones.GetAreaZone(new MonsterSpawnArea { X1 = 60, X2 = 200, Y1 = 10, Y2 = 11 }, 12, 6), Is.EqualTo(1));
        Assert.That(zones.GetAreaZone(new MonsterSpawnArea { X1 = 10, X2 = 150, Y1 = 10, Y2 = 11 }, 12, 6), Is.Zero);
        Assert.That(zones.GetAreaZone(new MonsterSpawnArea { X1 = 100, X2 = 100, Y1 = 200, Y2 = 200 }, 12, 6), Is.EqualTo(-1));
    }

    /// <summary>
    /// The split is shared by all bots, and built again when the map gets another terrain.
    /// </summary>
    [Test]
    public void RegionsAreBuiltOncePerTerrain()
    {
        var map = BotMapFloorTest.AddTwoFloorMap(GameContextTestHelper.CreateGameContext(), 1).Map;
        var regions = BotMapRegions.Get(map);
        Assert.That(BotMapRegions.Get(map), Is.SameAs(regions));

        map.TerrainData = new byte[ushort.MaxValue + 4];

        Assert.That(BotMapRegions.Get(map).RegionCount, Is.EqualTo(1));
    }
}
