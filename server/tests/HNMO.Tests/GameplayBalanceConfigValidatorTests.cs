// <copyright file="GameplayBalanceConfigValidatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Linq;
using HNMO.GameLogic.PlugIns.GameplayRules;
using NUnit.Framework;

/// <summary>
/// Deterministic unit tests for <see cref="GameplayBalanceConfigValidator"/>.
/// </summary>
[TestFixture]
public sealed class GameplayBalanceConfigValidatorTests
{
    /// <summary>Validates standalone Chaos Mix rate boundaries and zero-rate warning.</summary>
    /// <param name="rate">Input success rate percentage.</param>
    /// <param name="expectedValid">Whether the rate should pass without errors.</param>
    /// <param name="expectedWarnings">Whether a warning is expected.</param>
    [TestCase(0.0, true, true)]
    [TestCase(50.0, true, false)]
    [TestCase(100.0, true, false)]
    [TestCase(-0.1, false, false)]
    [TestCase(100.1, false, false)]
    [TestCase(double.NaN, false, false)]
    [TestCase(double.PositiveInfinity, false, false)]
    public void ValidateChaosMixRateEnforcesBoundsAndZeroWarning(double rate, bool expectedValid, bool expectedWarnings)
    {
        var result = GameplayBalanceConfigValidator.ValidateChaosMixRate(rate, "Wings Level 2");

        Assert.That(result.IsValid, Is.EqualTo(expectedValid));
        Assert.That(result.HasWarnings, Is.EqualTo(expectedWarnings));
    }

    /// <summary>Validates ChaosRatesConfiguration multiplier boundaries and high-multiplier warning.</summary>
    /// <param name="multiplier">World-wide Chaos multiplier.</param>
    /// <param name="expectedValid">Whether the configuration should be valid.</param>
    /// <param name="expectedWarnings">Whether a warning is expected.</param>
    [TestCase(0.1, true, false)]
    [TestCase(1.0, true, false)]
    [TestCase(3.0, true, false)]
    [TestCase(3.5, true, true)]
    [TestCase(10.0, true, true)]
    [TestCase(0.09, false, false)]
    [TestCase(10.01, false, false)]
    [TestCase(-1.0, false, false)]
    [TestCase(double.NaN, false, false)]
    public void ValidateChaosRatesEnforcesMultiplierBounds(double multiplier, bool expectedValid, bool expectedWarnings)
    {
        var config = new ChaosRatesConfiguration
        {
            Enabled = true,
            ServerWideMultiplier = multiplier,
        };

        var result = GameplayBalanceConfigValidator.ValidateChaosRates(config);

        Assert.That(result.IsValid, Is.EqualTo(expectedValid));
        Assert.That(result.HasWarnings, Is.EqualTo(expectedWarnings));
    }

    /// <summary>Rejects negative/duplicate Chaos recipe overrides and warns when effective rate exceeds 100%.</summary>
    [Test]
    public void ValidateChaosRatesDetectsRecipeErrorsAndClampingWarnings()
    {
        var config = new ChaosRatesConfiguration
        {
            Enabled = true,
            ServerWideMultiplier = 2.0,
            RecipeOverrides =
            [
                new ChaosRecipeOverride { RecipeNumber = -1, SuccessRateOverridePercent = 50, RateMultiplier = 1.0 },
                new ChaosRecipeOverride { RecipeNumber = 7, SuccessRateOverridePercent = 120, RateMultiplier = 0.05 },
                new ChaosRecipeOverride { RecipeNumber = 7, SuccessRateOverridePercent = 80, RateMultiplier = 1.0 },
            ],
        };

        var result = GameplayBalanceConfigValidator.ValidateChaosRates(config);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Issues.Select(i => i.Code), Does.Contain("CHAOS_RECIPE_NUMBER_NEGATIVE"));
        Assert.That(result.Issues.Select(i => i.Code), Does.Contain("CHAOS_DUPLICATE_RECIPE_OVERRIDE"));
        Assert.That(result.Issues.Select(i => i.Code), Does.Contain("CHAOS_RECIPE_RATE_OUT_OF_RANGE"));
        Assert.That(result.Issues.Select(i => i.Code), Does.Contain("CHAOS_RECIPE_MULTIPLIER_OUT_OF_RANGE"));
        Assert.That(result.Issues.Select(i => i.Code), Does.Contain("CHAOS_EFFECTIVE_RATE_CLAMPED_TO_100"));
    }

    /// <summary>Validates default JewelBalanceConfig and RateTuningConfiguration adapter without errors or warnings.</summary>
    [Test]
    public void ValidateJewelBoundsAcceptsCleanDefaultsAndRateTuningConfig()
    {
        var jewelResult = GameplayBalanceConfigValidator.ValidateJewelBounds(new JewelBalanceConfig());
        var rateTuningResult = GameplayBalanceConfigValidator.ValidateRateTuningJewelBounds(new RateTuningConfiguration());

        Assert.That(jewelResult.IsValid, Is.True);
        Assert.That(jewelResult.Issues, Is.Empty);
        Assert.That(rateTuningResult.IsValid, Is.True);
        Assert.That(rateTuningResult.Issues, Is.Empty);
    }

    /// <summary>Rejects out-of-bounds jewel drop chances and non-monotonic jewel > base drop ordering.</summary>
    [Test]
    public void ValidateJewelBoundsRejectsInvalidDropChancesAndOrdering()
    {
        var invalidOrder = new JewelBalanceConfig
        {
            BaseItemDropChance = 0.10,
            JewelDropChance = 0.20,
        };

        var orderResult = GameplayBalanceConfigValidator.ValidateJewelBounds(invalidOrder);
        Assert.That(orderResult.IsValid, Is.False);
        Assert.That(orderResult.Issues.Select(i => i.Code), Does.Contain("JEWEL_DROP_EXCEEDS_BASE_DROP"));

        var outOfRange = new JewelBalanceConfig
        {
            BaseItemDropChance = -0.05,
            JewelDropChance = 1.5,
        };

        var rangeResult = GameplayBalanceConfigValidator.ValidateJewelBounds(outOfRange);
        Assert.That(rangeResult.IsValid, Is.False);
        Assert.That(rangeResult.Issues.Select(i => i.Code), Does.Contain("BASE_ITEM_DROP_CHANCE_OUT_OF_RANGE"));
        Assert.That(rangeResult.Issues.Select(i => i.Code), Does.Contain("JEWEL_DROP_CHANCE_OUT_OF_RANGE"));
    }

    /// <summary>Rejects out-of-bounds jewel upgrade rates and option levels, and emits expected balance warnings.</summary>
    [Test]
    public void ValidateJewelBoundsRejectsInvalidUpgradeRatesAndEmitsWarnings()
    {
        var invalidUpgrades = new JewelBalanceConfig
        {
            SoulSuccessRatePercent = -1,
            SoulLuckBonusPercent = 101,
            LifeSuccessRatePercent = 105,
            MaxLifeOptionLevel = 8,
            BlessSuccessRatePercent = -5,
            HarmonySuccessRatePercent = 110,
        };

        var invalidResult = GameplayBalanceConfigValidator.ValidateJewelBounds(invalidUpgrades);
        Assert.That(invalidResult.IsValid, Is.False);
        Assert.That(invalidResult.Issues.Select(i => i.Code), Does.Contain("SOUL_SUCCESS_RATE_OUT_OF_RANGE"));
        Assert.That(invalidResult.Issues.Select(i => i.Code), Does.Contain("SOUL_LUCK_BONUS_OUT_OF_RANGE"));
        Assert.That(invalidResult.Issues.Select(i => i.Code), Does.Contain("LIFE_SUCCESS_RATE_OUT_OF_RANGE"));
        Assert.That(invalidResult.Issues.Select(i => i.Code), Does.Contain("MAX_LIFE_OPTION_LEVEL_OUT_OF_RANGE"));
        Assert.That(invalidResult.Issues.Select(i => i.Code), Does.Contain("BLESS_SUCCESS_RATE_OUT_OF_RANGE"));
        Assert.That(invalidResult.Issues.Select(i => i.Code), Does.Contain("HARMONY_SUCCESS_RATE_OUT_OF_RANGE"));

        var warningConfig = new JewelBalanceConfig
        {
            BaseItemDropChance = 0.50,
            JewelDropChance = 0.30,
            SoulSuccessRatePercent = 90,
            SoulLuckBonusPercent = 25,
            BlessSuccessRatePercent = 80,
        };

        var warningResult = GameplayBalanceConfigValidator.ValidateJewelBounds(warningConfig);
        Assert.That(warningResult.IsValid, Is.True);
        Assert.That(warningResult.HasWarnings, Is.True);
        Assert.That(warningResult.Issues.Select(i => i.Code), Does.Contain("JEWEL_DROP_CHANCE_HIGH_INFLATION"));
        Assert.That(warningResult.Issues.Select(i => i.Code), Does.Contain("SOUL_EFFECTIVE_RATE_EXCEEDS_CAP"));
        Assert.That(warningResult.Issues.Select(i => i.Code), Does.Contain("SOUL_RATE_EXCEEDS_BLESS_RATE"));
    }

    /// <summary>Computes deterministic CPU and RAM bot cap ceilings across low, mid, high, and max tiers.</summary>
    /// <param name="cpuCores">Host logical CPU cores.</param>
    /// <param name="ramGb">Host available RAM in GB.</param>
    /// <param name="licenseCap">Optional license cap.</param>
    /// <param name="expectedCeiling">Expected safe bot ceiling.</param>
    [TestCase(2, 1.5, null, 0)]
    [TestCase(2, 2.0, null, 15)]
    [TestCase(4, 8.0, null, 100)]
    [TestCase(8, 4.0, null, 75)]
    [TestCase(16, 32.0, null, 400)]
    [TestCase(16, 32.0, 250, 250)]
    [TestCase(128, 256.0, null, GameplayBalanceConfigValidator.AbsoluteHardMaxBotCap)]
    public void CalculateSafeBotCeilingMatchesHardwareTiers(int cpuCores, double ramGb, int? licenseCap, int expectedCeiling)
    {
        var ceiling = GameplayBalanceConfigValidator.CalculateSafeBotCeiling(
            new HostHardwareProfile(cpuCores, ramGb),
            licenseCap);

        Assert.That(ceiling, Is.EqualTo(expectedCeiling));
    }

    /// <summary>Validates bot cap rejections, near-ceiling warning, and invalid hardware profiles.</summary>
    [Test]
    public void ValidateBotCapEnforcesHardwareLicenseAndHardBounds()
    {
        var midHost = new HostHardwareProfile(CpuCores: 4, AvailableRamGb: 8.0); // Safe ceiling = 100

        var okResult = GameplayBalanceConfigValidator.ValidateBotCap(50, midHost);
        Assert.That(okResult.IsValid, Is.True);
        Assert.That(okResult.HasWarnings, Is.False);
        Assert.That(okResult.RecommendedBotCap, Is.EqualTo(100));

        var nearCeilingResult = GameplayBalanceConfigValidator.ValidateBotCap(90, midHost);
        Assert.That(nearCeilingResult.IsValid, Is.True);
        Assert.That(nearCeilingResult.HasWarnings, Is.True);
        Assert.That(nearCeilingResult.Issues.Select(i => i.Code), Does.Contain("BOT_CAP_NEAR_HARDWARE_CEILING"));

        var overHardwareResult = GameplayBalanceConfigValidator.ValidateBotCap(150, midHost);
        Assert.That(overHardwareResult.IsValid, Is.False);
        Assert.That(overHardwareResult.Issues.Select(i => i.Code), Does.Contain("BOT_CAP_EXCEEDS_HARDWARE_CEILING"));

        var overLicenseResult = GameplayBalanceConfigValidator.ValidateBotCap(80, midHost, licenseHardCap: 60);
        Assert.That(overLicenseResult.IsValid, Is.False);
        Assert.That(overLicenseResult.Issues.Select(i => i.Code), Does.Contain("BOT_CAP_EXCEEDS_LICENSE_LIMIT"));
        Assert.That(overLicenseResult.RecommendedBotCap, Is.EqualTo(60));

        var negativeAndHardMax = GameplayBalanceConfigValidator.ValidateBotCap(-5, midHost);
        Assert.That(negativeAndHardMax.IsValid, Is.False);
        Assert.That(negativeAndHardMax.Issues.Select(i => i.Code), Does.Contain("BOT_CAP_NEGATIVE"));

        var overHardMax = GameplayBalanceConfigValidator.ValidateBotCap(2500, new HostHardwareProfile(128, 256.0));
        Assert.That(overHardMax.IsValid, Is.False);
        Assert.That(overHardMax.Issues.Select(i => i.Code), Does.Contain("BOT_CAP_EXCEEDS_HARD_MAX"));

        var invalidHardware = GameplayBalanceConfigValidator.ValidateBotCap(10, new HostHardwareProfile(0, -2.0), licenseHardCap: -1);
        Assert.That(invalidHardware.IsValid, Is.False);
        Assert.That(invalidHardware.Issues.Select(i => i.Code), Does.Contain("HARDWARE_CPU_CORES_INVALID"));
        Assert.That(invalidHardware.Issues.Select(i => i.Code), Does.Contain("HARDWARE_RAM_INVALID"));
        Assert.That(invalidHardware.Issues.Select(i => i.Code), Does.Contain("BOT_LICENSE_CAP_NEGATIVE"));
    }

    /// <summary>Validates combined ValidateAll pass and ensures user-facing messages avoid retired terms.</summary>
    [Test]
    public void ValidateAllAggregatesResultsAndAvoidsRetiredTerminology()
    {
        var result = GameplayBalanceConfigValidator.ValidateAll(
            chaosRates: new ChaosRatesConfiguration { Enabled = true, ServerWideMultiplier = 5.0 },
            jewelBalance: new JewelBalanceConfig { BaseItemDropChance = 0.5, JewelDropChance = 0.3, SoulSuccessRatePercent = 90, SoulLuckBonusPercent = 20 },
            requestedBotCap: 95,
            hardware: new HostHardwareProfile(CpuCores: 4, AvailableRamGb: 8.0));

        Assert.That(result.IsValid, Is.True);
        Assert.That(result.HasWarnings, Is.True);
        Assert.That(result.RecommendedBotCap, Is.EqualTo(100));

        foreach (var issue in result.Issues)
        {
            Assert.That(issue.MessageEn, Does.Not.Contain("realm").IgnoreCase);
            Assert.That(issue.MessageEn, Does.Not.Contain("server").IgnoreCase);
            Assert.That(issue.MessageVi, Does.Not.Contain("realm").IgnoreCase);
            Assert.That(issue.MessageVi, Does.Not.Contain("server").IgnoreCase);
        }
    }
}
