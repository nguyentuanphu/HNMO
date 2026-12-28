// <copyright file="BotUntestedFunctionsSince108Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System;
using System.Collections.Generic;
using System.Linq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.Pathfinding;
using NUnit.Framework;
using Basic = HNMO.Persistence.BasicModel;

/// <summary>Behavioral tests for bot functions added since 1.0.8 that previously lacked direct unit tests.</summary>
[TestFixture]
public sealed class BotUntestedFunctionsSince108Tests
{
    [Test]
    public void BotChaosMachineHandler_GetHighestPrice_AddsBaseAndFullSuccessRate()
    {
        var settings = new SimpleCraftingSettings
        {
            Money = 2_000_000,
            MoneyPerFinalSuccessPercentage = 50_000,
        };

        Assert.That(BotChaosMachineHandler.GetHighestPrice(settings), Is.EqualTo(7_000_000));
    }

    [Test]
    public void BotChaosMachineHandler_IsChaosMachine_RequiresChaosWindowAndCraftings()
    {
        var valid = new Basic.MonsterDefinition { NpcWindow = NpcWindow.ChaosMachine };
        valid.ItemCraftings.Add(new Basic.ItemCrafting());
        var empty = new Basic.MonsterDefinition { NpcWindow = NpcWindow.ChaosMachine };
        var shop = new Basic.MonsterDefinition { NpcWindow = NpcWindow.Merchant };
        shop.ItemCraftings.Add(new Basic.ItemCrafting());

        Assert.That(BotChaosMachineHandler.IsChaosMachine(valid), Is.True);
        Assert.That(BotChaosMachineHandler.IsChaosMachine(empty), Is.False);
        Assert.That(BotChaosMachineHandler.IsChaosMachine(shop), Is.False);
    }

    [Test]
    public void BotChaosMachineHandler_FindStandingPoint_PicksClosestWalkableTile()
    {
        var def = new GameMapDefinition { TerrainData = new byte[256 * 256] };
        var terrain = new GameMapTerrain(def);
        Array.Clear(terrain.WalkMap, 0, terrain.WalkMap.Length);
        terrain.WalkMap[10, 12] = true;
        terrain.WalkMap[11, 10] = true; // distance 1 from (10, 10)

        var npc = new Point(10, 10);
        Assert.That(BotChaosMachineHandler.FindStandingPoint(terrain, npc, talkRange: 3), Is.EqualTo(new Point(11, 10)));
        Assert.That(BotChaosMachineHandler.FindStandingPoint(terrain, new Point(50, 50), talkRange: 3), Is.Null);
    }

    [Test]
    public void BotGuildHandler_CreateEmblem_IsSymmetricAndNonEmpty()
    {
        var emblem = BotGuildHandler.CreateEmblem();
        Assert.That(emblem, Has.Length.EqualTo(32));
        Assert.That(emblem.Any(b => b != 0), Is.True);

        // Row y=3 has center nibbles (3,3) and (4,3) set, and left/right halves mirror each other.
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var leftByte = emblem[(y * 4) + (x / 2)];
                var left = (x % 2 == 0) ? (leftByte >> 4) & 0xF : leftByte & 0xF;
                var rx = 7 - x;
                var rightByte = emblem[(y * 4) + (rx / 2)];
                var right = (rx % 2 == 0) ? (rightByte >> 4) & 0xF : rightByte & 0xF;
                Assert.That(left, Is.EqualTo(right));
            }
        }
    }

    [Test]
    public void BotMapRegions_GetRegion_SplitsDisconnectedWalkableIslands()
    {
        var walk = new bool[256, 256];
        walk[10, 10] = true;
        walk[11, 11] = true; // 8-connected to (10,10)
        walk[50, 50] = true; // disconnected island

        var regions = new BotMapRegions(walk);
        Assert.That(regions.RegionCount, Is.EqualTo(2));
        Assert.That(regions.GetRegion(new Point(0, 0)), Is.EqualTo(0));
        Assert.That(regions.GetRegion(new Point(10, 10)), Is.EqualTo(regions.GetRegion(new Point(11, 11))));
        Assert.That(regions.GetRegion(new Point(50, 50)), Is.Not.EqualTo(regions.GetRegion(new Point(10, 10))));
    }

    [Test]
    public void BotMapRegions_GetAreaRegionsAndIsAreaWithin_MatchWalkableSpawnRegions()
    {
        var walk = new bool[256, 256];
        walk[20, 20] = true;
        walk[80, 80] = true;
        var regions = new BotMapRegions(walk);

        var area = new MonsterSpawnArea { X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 };
        var r20 = regions.GetRegion(new Point(20, 20));
        var r80 = regions.GetRegion(new Point(80, 80));

        Assert.That(regions.GetAreaRegions(area, scatterSpan: 2, scatterRange: 3), Is.EqualTo(new[] { r20 }));
        Assert.That(regions.IsAreaWithin(area, [r20], scatterSpan: 2, scatterRange: 3), Is.True);
        Assert.That(regions.IsAreaWithin(area, [r80], scatterSpan: 2, scatterRange: 3), Is.False);
    }

    [Test]
    public void BotMapZones_HasZoneAndGetZone_DetectUnreachableEntriesAndClosestEntry()
    {
        var walk = new bool[256, 256];
        for (var x = 10; x <= 20; x++)
        {
            walk[x, 10] = true;
        }

        var regions = new BotMapRegions(walk);
        var reachable = new ExitGate { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 };
        var unreachable = new ExitGate { X1 = 200, X2 = 200, Y1 = 200, Y2 = 200 };
        var zones = new BotMapZones(regions, [reachable, unreachable]);

        Assert.That(zones.HasZone(0), Is.True);
        Assert.That(zones.HasZone(1), Is.False);
        Assert.That(zones.GetZone(new Point(15, 10)), Is.EqualTo(0));
        Assert.That(zones.GetZone(new Point(100, 100)), Is.EqualTo(-1));
    }

    [Test]
    public void BotGearPlanner_IsPlannedGear_IncludesWeaponsArmorAndOptionalShields_ExcludesAmmo()
    {
        var weaponSlot = new Basic.ItemSlotType();
        weaponSlot.ItemSlots.Add(0);
        var weapon = new Basic.ItemDefinition { Group = 0, ItemSlot = weaponSlot, IsAmmunition = false };
        var ammo = new Basic.ItemDefinition { Group = 4, ItemSlot = weaponSlot, IsAmmunition = true };
        var shield = new Basic.ItemDefinition { Group = 6, ItemSlot = weaponSlot, IsAmmunition = false };
        var ring = new Basic.ItemDefinition { Group = 13, ItemSlot = weaponSlot, IsAmmunition = false };

        Assert.That(BotGearPlanner.IsPlannedGear(weapon, includeShields: false), Is.True);
        Assert.That(BotGearPlanner.IsPlannedGear(ammo, includeShields: true), Is.False);
        Assert.That(BotGearPlanner.IsPlannedGear(shield, includeShields: false), Is.False);
        Assert.That(BotGearPlanner.IsPlannedGear(shield, includeShields: true), Is.True);
        Assert.That(BotGearPlanner.IsPlannedGear(ring, includeShields: true), Is.False);
    }

    [Test]
    public void BotGearPlanner_ChooseGear_RespectsBudgetAndSelectsAffordableArmor()
    {
        var config = new Basic.GameConfiguration();
        config.ItemStatProfiles.Add(new Basic.ItemStatProfile { Name = ItemStatProfile.DefaultName });
        var charClass = new Basic.CharacterClass { Number = 1, Name = "Dark Knight" };
        var slotType = new Basic.ItemSlotType();
        slotType.ItemSlots.Add(2);

        var affordableHelm = new Basic.ItemDefinition
        {
            Group = 7,
            Number = 1,
            Name = "Leather Helm",
            DropLevel = 10,
            DropsFromMonsters = true,
            ItemSlot = slotType,
        };
        affordableHelm.QualifiedCharacters.Add(charClass);
        affordableHelm.Requirements.Add(new Basic.AttributeRequirement { Attribute = Stats.TotalStrengthRequirementValue, MinimumValue = 40 });

        var tooExpensiveHelm = new Basic.ItemDefinition
        {
            Group = 7,
            Number = 2,
            Name = "Dragon Helm",
            DropLevel = 50,
            DropsFromMonsters = true,
            ItemSlot = slotType,
        };
        tooExpensiveHelm.QualifiedCharacters.Add(charClass);
        tooExpensiveHelm.Requirements.Add(new Basic.AttributeRequirement { Attribute = Stats.TotalStrengthRequirementValue, MinimumValue = 900 });

        config.Items.Add(affordableHelm);
        config.Items.Add(tooExpensiveHelm);

        var character = new Basic.Character { Name = "TestKnight", CharacterClass = charClass };
        var chosen = BotGearPlanner.ChooseGear(config, character, characterLevel: 100, equippedItems: [], totalPoints: 200);
        Assert.That(chosen, Contains.Item(affordableHelm));
        Assert.That(chosen, Does.Not.Contain(tooExpensiveHelm));
    }

    [Test]
    public void BotCaution_RegisterDeathAndIsMapAvoided_EnforceThresholdsAndExpiry()
    {
        var caution = new BotCaution();
        var t0 = new DateTime(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc);

        Assert.That(caution.RegisterDeath(map: 2, new Point(10, 10), t0), Is.False);
        Assert.That(caution.RegisterDeath(map: 2, new Point(12, 10), t0.AddMinutes(1)), Is.True);
        Assert.That(caution.IsMapAvoided(2, t0.AddMinutes(2)), Is.False);

        // 3rd death on map 2 triggers map avoidance for 45 minutes.
        caution.RegisterDeath(map: 2, new Point(100, 100), t0.AddMinutes(2));
        Assert.That(caution.IsMapAvoided(2, t0.AddMinutes(10)), Is.True);
        Assert.That(caution.IsMapAvoided(2, t0.AddMinutes(48)), Is.False);
    }
}
