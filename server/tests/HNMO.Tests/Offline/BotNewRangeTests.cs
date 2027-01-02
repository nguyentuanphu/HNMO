// <copyright file="BotNewRangeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Resets;
using Basic = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for optional level and reset ranges for newly created bots
/// (<see cref="BotConfiguration.MinLevel"/>, <see cref="BotConfiguration.MaxLevel"/>,
/// <see cref="BotConfiguration.MinResets"/>, <see cref="BotConfiguration.MaxResets"/>).
/// </summary>
[TestFixture]
public sealed class BotNewRangeTests
{
    /// <summary>
    /// When all range fields are null/empty, configuration reports no custom range
    /// and <see cref="BotStartupProfile"/> keeps the exact default behavior.
    /// </summary>
    [Test]
    public void EmptyRanges_KeepDefaultBehavior()
    {
        var config = new BotConfiguration();

        Assert.Multiple(() =>
        {
            Assert.That(config.HasCustomStartRange(), Is.False);
            Assert.That(config.GetEffectiveLevelRange(400, 10, 250), Is.Null);
            Assert.That(config.GetEffectiveResetRange(100), Is.Null);
        });

        var fresh = BotStartupProfile.For(startAsFreshCharacters: true, config);
        var veteran = BotStartupProfile.For(startAsFreshCharacters: false, config);

        Assert.Multiple(() =>
        {
            Assert.That(fresh.UseScaledGearAndMap, Is.False);
            Assert.That(fresh.ResolveLevelRange(400), Is.EqualTo((1, 1)));
            Assert.That(fresh.GetStartLevel(1, 1), Is.EqualTo(1));
            Assert.That(fresh.GetSeededResets(50), Is.EqualTo(0));
            Assert.That(fresh.EquipStarterArmor, Is.False);

            Assert.That(veteran.UseScaledGearAndMap, Is.False);
            Assert.That(veteran.ResolveLevelRange(400), Is.EqualTo((10, 250)));
            Assert.That(veteran.GetStartLevel(10, 250), Is.InRange(10, 250));
            Assert.That(veteran.GetSeededResets(50), Is.InRange(0, 50));
            Assert.That(veteran.EquipStarterArmor, Is.True);
        });
    }

    /// <summary>
    /// Explicit level ranges respect bounds, clamp to the season maximum level,
    /// handle single-sided ranges, and swap safely when min &gt; max.
    /// </summary>
    [Test]
    public void ExplicitLevelRange_ClampsAndSwapsSafely()
    {
        var normal = new BotConfiguration { MinLevel = 120, MaxLevel = 220 };
        var swapped = new BotConfiguration { MinLevel = 300, MaxLevel = 100 };
        var overMax = new BotConfiguration { MinLevel = 500, MaxLevel = 900 };
        var underMin = new BotConfiguration { MinLevel = -10, MaxLevel = 0 };
        var onlyMinAboveDefault = new BotConfiguration { MinLevel = 320 };
        var onlyMaxBelowDefault = new BotConfiguration { MaxLevel = 5 };

        Assert.Multiple(() =>
        {
            Assert.That(normal.HasCustomStartRange(), Is.True);
            Assert.That(normal.GetEffectiveLevelRange(400, 10, 250), Is.EqualTo((120, 220)));
            Assert.That(swapped.GetEffectiveLevelRange(400, 10, 250), Is.EqualTo((100, 300)));
            Assert.That(overMax.GetEffectiveLevelRange(400, 10, 250), Is.EqualTo((400, 400)));
            Assert.That(underMin.GetEffectiveLevelRange(400, 10, 250), Is.EqualTo((1, 1)));
            Assert.That(onlyMinAboveDefault.GetEffectiveLevelRange(400, 10, 250), Is.EqualTo((320, 320)));
            Assert.That(onlyMaxBelowDefault.GetEffectiveLevelRange(400, 10, 250), Is.EqualTo((5, 5)));
        });

        var profile = BotStartupProfile.For(startAsFreshCharacters: true, normal);
        var (min, max) = profile.ResolveLevelRange(400);
        Assert.Multiple(() =>
        {
            Assert.That(profile.UseScaledGearAndMap, Is.True);
            Assert.That((min, max), Is.EqualTo((120, 220)));
        });

        for (var i = 0; i < 25; i++)
        {
            Assert.That(profile.GetStartLevel(min, max), Is.InRange(120, 220));
        }
    }

    /// <summary>
    /// Explicit reset ranges respect bounds, clamp to the season reset limit (or 0 when disabled/unlimited),
    /// handle single-sided ranges, and swap safely when min &gt; max.
    /// </summary>
    [Test]
    public void ExplicitResetRange_ClampsAndSwapsSafely()
    {
        var normal = new BotConfiguration { MinResets = 5, MaxResets = 15 };
        var swapped = new BotConfiguration { MinResets = 20, MaxResets = 10 };
        var overMax = new BotConfiguration { MinResets = 200, MaxResets = 500 };
        var onlyMin = new BotConfiguration { MinResets = 12 };
        var onlyMax = new BotConfiguration { MaxResets = 8 };

        Assert.Multiple(() =>
        {
            Assert.That(normal.GetEffectiveResetRange(50), Is.EqualTo((5, 15)));
            Assert.That(swapped.GetEffectiveResetRange(50), Is.EqualTo((10, 20)));
            Assert.That(overMax.GetEffectiveResetRange(50), Is.EqualTo((50, 50)));
            Assert.That(onlyMin.GetEffectiveResetRange(50), Is.EqualTo((12, 50)));
            Assert.That(onlyMax.GetEffectiveResetRange(50), Is.EqualTo((0, 8)));
            Assert.That(normal.GetEffectiveResetRange(0), Is.EqualTo((0, 0)));
        });

        var profile = BotStartupProfile.For(startAsFreshCharacters: true, normal);
        for (var i = 0; i < 25; i++)
        {
            Assert.That(profile.GetSeededResets(50), Is.InRange(5, 15));
        }

        // Explicitly cover the 3 server states: off / on without limit / on with limit 10.
        Assert.Multiple(() =>
        {
            // Resets OFF -> always 0.
            Assert.That(normal.GetEffectiveResetRange(null, resetsEnabled: false), Is.EqualTo((0, 0)));
            Assert.That(profile.GetSeededResets(null, resetsEnabled: false), Is.EqualTo(0));

            // Resets ON without a limit (default server config: ResetLimit == null) -> honors host numbers.
            Assert.That(normal.GetEffectiveResetRange(null, resetsEnabled: true), Is.EqualTo((5, 15)));
            Assert.That(swapped.GetEffectiveResetRange(null, resetsEnabled: true), Is.EqualTo((10, 20)));
            // Only "from" filled without a limit -> exactly that number.
            Assert.That(onlyMin.GetEffectiveResetRange(null, resetsEnabled: true), Is.EqualTo((12, 12)));
            Assert.That(onlyMax.GetEffectiveResetRange(null, resetsEnabled: true), Is.EqualTo((0, 8)));

            // Resets ON with limit 10 -> clamped to 10.
            Assert.That(normal.GetEffectiveResetRange(10, resetsEnabled: true), Is.EqualTo((5, 10)));
            Assert.That(onlyMin.GetEffectiveResetRange(10, resetsEnabled: true), Is.EqualTo((10, 10)));
        });

        for (var i = 0; i < 25; i++)
        {
            Assert.That(profile.GetSeededResets(null, resetsEnabled: true), Is.InRange(5, 15));
            Assert.That(profile.GetSeededResets(10, resetsEnabled: true), Is.InRange(5, 10));
        }

        Assert.That(profile.GetSeededResets(0), Is.EqualTo(0));
    }

    /// <summary>
    /// Level-up point calculation scales accurately with both level and reset count
    /// in both keep-stats and reset-stats modes.
    /// </summary>
    [Test]
    public void CalculateLevelUpPoints_ScalesWithLevelAndResets()
    {
        var charClass = new Basic.CharacterClass();
        charClass.StatAttributes.Add(new Basic.StatAttributeDefinition
        {
            Attribute = Stats.PointsPerLevelUp,
            BaseValue = 5,
        });

        var resetConfig = new ResetConfiguration
        {
            RequiredLevel = 400,
            LevelAfterReset = 1,
            PointsPerReset = 500,
            ResetStats = true,
            ReplacePointsPerReset = false,
            MultiplyPointsByResetCount = false,
        };

        var noResetPoints = BotGenerator.CalculateLevelUpPoints(charClass, level: 101, seededResets: 0, resetConfig);
        var withResetsResetStats = BotGenerator.CalculateLevelUpPoints(charClass, level: 51, seededResets: 3, resetConfig);

        resetConfig.MultiplyPointsByResetCount = true;
        var withMultipliedResets = BotGenerator.CalculateLevelUpPoints(charClass, level: 51, seededResets: 3, resetConfig);

        resetConfig.MultiplyPointsByResetCount = false;
        resetConfig.ResetStats = false;
        var withResetsKeepStats = BotGenerator.CalculateLevelUpPoints(charClass, level: 51, seededResets: 3, resetConfig);

        Assert.Multiple(() =>
        {
            Assert.That(noResetPoints, Is.EqualTo(500));
            Assert.That(withResetsResetStats, Is.EqualTo((3 * 500) + (50 * 5)));
            Assert.That(withMultipliedResets, Is.EqualTo((500 + 1000 + 1500) + (50 * 5)));
            Assert.That(withResetsKeepStats, Is.GreaterThan(withResetsResetStats));
        });
    }

    /// <summary>
    /// Scaled starter item level grows gently with level and resets while always respecting
    /// <see cref="BotConfiguration.MaxWearItemLevel"/>.
    /// </summary>
    [Test]
    public void ResolveScaledStarterItemLevel_RespectsMaxWearItemLevel()
    {
        var unrestricted = new BotConfiguration { MaxWearItemLevel = 15 };
        var capped = new BotConfiguration { MaxWearItemLevel = 5 };

        Assert.Multiple(() =>
        {
            Assert.That(BotGenerator.ResolveScaledStarterItemLevel(0, level: 1, seededResets: 0, unrestricted), Is.EqualTo(0));
            Assert.That(BotGenerator.ResolveScaledStarterItemLevel(0, level: 100, seededResets: 0, unrestricted), Is.EqualTo(6));
            Assert.That(BotGenerator.ResolveScaledStarterItemLevel(0, level: 200, seededResets: 0, unrestricted), Is.EqualTo(7));
            Assert.That(BotGenerator.ResolveScaledStarterItemLevel(0, level: 50, seededResets: 6, unrestricted), Is.EqualTo(8));
            Assert.That(BotGenerator.ResolveScaledStarterItemLevel(0, level: 50, seededResets: 20, unrestricted), Is.EqualTo(9));
            Assert.That(BotGenerator.ResolveScaledStarterItemLevel(6, level: 200, seededResets: 20, capped), Is.EqualTo(5));
        });
    }

    /// <summary>
    /// Starting map selection picks a legal, non-forbidden map fitting the bot's plain level
    /// and never places a low-level reset bot onto a high-level map it cannot legally enter.
    /// </summary>
    [Test]
    public void FindLevelAppropriateSpawnGate_RespectsPlainLevelAndForbiddenMaps()
    {
        var gameConfig = new Basic.GameConfiguration();
        var devias = CreateMap(gameConfig, number: 2, name: "Devias");
        var atlans = CreateMap(gameConfig, number: 7, name: "Atlans");
        var tarkan = CreateMap(gameConfig, number: 8, name: "Tarkan");

        gameConfig.WarpList.Add(new Basic.WarpInfo { Name = "Devias", LevelRequirement = 15, Gate = devias.ExitGates.First() });
        gameConfig.WarpList.Add(new Basic.WarpInfo { Name = "Atlans", LevelRequirement = 70, Gate = atlans.ExitGates.First() });
        gameConfig.WarpList.Add(new Basic.WarpInfo { Name = "Tarkan", LevelRequirement = 140, Gate = tarkan.ExitGates.First() });

        var botConfig = new BotConfiguration();
        botConfig.MapsForbiddenForBots.Add(tarkan);

        var lowPlainWithResets = BotGenerator.FindLevelAppropriateSpawnGate(gameConfig, botConfig, level: 10, seededResets: 10);
        var midLevel = BotGenerator.FindLevelAppropriateSpawnGate(gameConfig, botConfig, level: 80, seededResets: 0);
        var highWithForbiddenTop = BotGenerator.FindLevelAppropriateSpawnGate(gameConfig, botConfig, level: 250, seededResets: 5);
        var fresh = BotGenerator.FindLevelAppropriateSpawnGate(gameConfig, botConfig, level: 1, seededResets: 0);

        Assert.Multiple(() =>
        {
            Assert.That(fresh, Is.Null);
            Assert.That(lowPlainWithResets, Is.Null, "A reset bot at plain level 10 must stay on its home map instead of a map requiring higher level.");
            Assert.That(midLevel?.Map?.Number, Is.EqualTo(atlans.Number));
            Assert.That(highWithForbiddenTop?.Map?.Number, Is.Not.EqualTo(tarkan.Number));
            Assert.That(highWithForbiddenTop?.Map?.Number, Is.EqualTo(atlans.Number));
        });
    }

    private static Basic.GameMapDefinition CreateMap(Basic.GameConfiguration config, short number, string name)
    {
        var map = new Basic.GameMapDefinition { Number = number, Name = name };
        map.ExitGates.Add(new Basic.ExitGate { IsSpawnGate = true, Map = map, X1 = 10, Y1 = 10, X2 = 12, Y2 = 12 });
        config.Maps.Add(map);
        return map;
    }
}
