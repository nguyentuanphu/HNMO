// <copyright file="MonsterAttributeScalerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.Pathfinding;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;

/// <summary>
/// Monster strength for all maps and per map (owner decision 6 Dec 2026): a map in the per-map list uses its own
/// percentage for all five stats, the other maps the global values; changes apply at once, also to monsters which are
/// already on the map.
/// </summary>
[TestFixture]
public class MonsterAttributeScalerTests
{
    /// <summary>The default (25 % on every stat) applies to every map.</summary>
    [Test]
    public void GlobalValuesApplyToEveryMap()
    {
        var scaler = new MonsterAttributeScaler { Configuration = new MonsterAttributeScalerConfiguration() };
        foreach (short map in new short[] { 0, 2, 7 })
        {
            Assert.That(scaler.MultiplierOf(map, Stats.MaximumHealth), Is.EqualTo(1.25f));
            Assert.That(scaler.MultiplierOf(map, Stats.MaximumPhysBaseDmg), Is.EqualTo(1.25f));
            Assert.That(scaler.MultiplierOf(map, Stats.DefenseRatePvm), Is.EqualTo(1.25f));
        }
    }

    /// <summary>A map of the list uses its own percentage for all five stats; the others keep the global values.</summary>
    [Test]
    public void MapOfTheListUsesItsOwnPercentage()
    {
        var configuration = new MonsterAttributeScalerConfiguration { HealthPercentage = 10, DamagePercentage = 20 };
        configuration.PerMap.Add(new() { Map = new GameMapDefinitionForTest(7), Percentage = 100 });
        var scaler = new MonsterAttributeScaler { Configuration = configuration };

        foreach (var stat in new[] { Stats.MaximumHealth, Stats.MinimumPhysBaseDmg, Stats.MaximumPhysBaseDmg, Stats.DefenseBase, Stats.DefenseRatePvm, Stats.AttackRatePvm })
        {
            Assert.That(scaler.MultiplierOf(7, stat), Is.EqualTo(2.0f), stat.Designation);
        }

        Assert.That(scaler.MultiplierOf(0, Stats.MaximumHealth), Is.EqualTo(1.10f).Within(0.0001f));
        Assert.That(scaler.MultiplierOf(0, Stats.MaximumPhysBaseDmg), Is.EqualTo(1.20f).Within(0.0001f));
    }

    /// <summary>Changing the settings changes the multipliers which monsters already hold; no settings means no change.</summary>
    [Test]
    public void ChangesApplyAtOnce()
    {
        var scaler = new MonsterAttributeScaler { Configuration = new MonsterAttributeScalerConfiguration() };
        Assert.That(scaler.MultiplierOf(7, Stats.MaximumHealth), Is.EqualTo(1.25f));

        var configuration = new MonsterAttributeScalerConfiguration();
        configuration.PerMap.Add(new() { Map = new GameMapDefinitionForTest(7), Percentage = 50 });
        scaler.Configuration = configuration;
        Assert.That(scaler.MultiplierOf(7, Stats.MaximumHealth), Is.EqualTo(1.5f));
        Assert.That(scaler.MultiplierOf(0, Stats.MaximumHealth), Is.EqualTo(1.25f));

        configuration.PerMap.Clear();
        scaler.Configuration = configuration;
        Assert.That(scaler.MultiplierOf(7, Stats.MaximumHealth), Is.EqualTo(1.25f), "back to the global values");

        scaler.Configuration = null;
        Assert.That(scaler.MultiplierOf(7, Stats.MaximumHealth), Is.EqualTo(1.0f));
    }

    /// <summary>"All stats at once" still overrides the single global values, and a per-map value of 0 keeps the base values.</summary>
    [Test]
    public void ScaleAllAndZero()
    {
        var configuration = new MonsterAttributeScalerConfiguration { ScaleAllPercentage = 40 };
        configuration.PerMap.Add(new() { Map = new GameMapDefinitionForTest(3), Percentage = 0 });
        var scaler = new MonsterAttributeScaler { Configuration = configuration };
        Assert.That(scaler.MultiplierOf(0, Stats.DefenseBase), Is.EqualTo(1.4f).Within(0.0001f));
        Assert.That(scaler.MultiplierOf(3, Stats.DefenseBase), Is.EqualTo(1.0f));
    }

    /// <summary>The single values are kept while "All stats at once" counts, also through a save, and count again after it.</summary>
    [Test]
    public void TheSingleValuesComeBackAfterScaleAll()
    {
        var configuration = JsonSerializer.Deserialize<MonsterAttributeScalerConfiguration>("""{"DamagePercentage":10,"HealthPercentage":60,"ScaleAllPercentage":40}""")!;
        var scaler = new MonsterAttributeScaler { Configuration = configuration };
        Assert.That(scaler.MultiplierOf(0, Stats.MaximumHealth), Is.EqualTo(1.4f).Within(0.0001f));

        configuration = JsonSerializer.Deserialize<MonsterAttributeScalerConfiguration>(JsonSerializer.Serialize(configuration))!;
        configuration.ScaleAllPercentage = 0;
        scaler.Configuration = configuration;
        Assert.That(scaler.MultiplierOf(0, Stats.MaximumHealth), Is.EqualTo(1.6f).Within(0.0001f));
        Assert.That(scaler.MultiplierOf(0, Stats.MinimumPhysBaseDmg), Is.EqualTo(1.1f).Within(0.0001f));
    }

    /// <summary>The page refuses a percentage which would do nothing or has no sense.</summary>
    /// <param name="percentage">The percentage.</param>
    /// <param name="isValid">Whether it can be saved.</param>
    [TestCase(-1, false)]
    [TestCase(0, true)]
    [TestCase(500, true)]
    [TestCase(2_000_000, false)]
    public void PercentagesHaveLimits(float percentage, bool isValid)
    {
        var configuration = new MonsterAttributeScalerConfiguration { HealthPercentage = percentage };
        var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        Assert.That(System.ComponentModel.DataAnnotations.Validator.TryValidateObject(configuration, new(configuration), results, true), Is.EqualTo(isValid));
    }

    /// <summary>A monster on a map of the list gets the map's strength, and loses it again when it leaves the map.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask MonsterOnTheMapGetsTheMapStrengthAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var map = (await gameContext.GetMapAsync(0).ConfigureAwait(false))!;
        var definition = new MonsterDefinition { ObjectKind = NpcObjectKind.Monster };
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000 });
        var spawnArea = new MonsterSpawnArea { MonsterDefinition = definition, GameMap = map.Definition, X1 = 100, Y1 = 100, X2 = 100, Y2 = 100, Quantity = 1 };
        var monster = new Monster(spawnArea, definition, map, NullDropGenerator.Instance, new Mock<INpcIntelligence>().Object, gameContext.PlugInManager, gameContext.PathFinderPool);
        monster.Initialize();

        // Measured, not 1000: in a full test run other game parts may already add their own share.
        var unscaled = monster.Attributes[Stats.MaximumHealth];

        var configuration = new MonsterAttributeScalerConfiguration();
        configuration.PerMap.Add(new() { Map = map.Definition, Percentage = 300 });
        var scaler = new MonsterAttributeScaler { Configuration = configuration };

        await scaler.ObjectAddedToMapAsync(map, monster).ConfigureAwait(false);
        Assert.That(monster.Attributes[Stats.MaximumHealth], Is.EqualTo(unscaled * 4));

        configuration.PerMap.Single().Percentage = 100;
        scaler.Configuration = configuration;
        Assert.That(monster.Attributes[Stats.MaximumHealth], Is.EqualTo(unscaled * 2), "a change applies to monsters on the map");

        await scaler.ObjectRemovedFromMapAsync(map, monster).ConfigureAwait(false);
        Assert.That(monster.Attributes[Stats.MaximumHealth], Is.EqualTo(unscaled));
        Assert.That(unscaled, Is.GreaterThanOrEqualTo(1000));
    }

    /// <summary>Old saved settings without a per-map list still load, with an empty list.</summary>
    [Test]
    public void OldSettingsLoadWithAnEmptyList()
    {
        var loaded = JsonSerializer.Deserialize<MonsterAttributeScalerConfiguration>("""{"DamagePercentage":30,"HealthPercentage":40}""")!;
        Assert.That(loaded.PerMap, Is.Empty);
        Assert.That(loaded.PercentageForMap(0), Is.Null);
        Assert.That(loaded.HealthPercentage, Is.EqualTo(40));
    }

    private sealed class GameMapDefinitionForTest : HNMO.Persistence.BasicModel.GameMapDefinition
    {
        public GameMapDefinitionForTest(short number)
        {
            this.Number = number;
        }
    }
}
