// <copyright file="ResetProgressionCalculatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Resets;

using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Tests.Bridge;

/// <summary>Tests what a reset costs and gives, with the vectors RST-01 to RST-05.</summary>
[TestFixture]
internal sealed class ResetProgressionCalculatorTests
{
    /// <summary>The usual settings.</summary>
    [Test]
    public void Defaults()
    {
        var reset = new ResetConfiguration();
        Assert.That(
            (reset.ResetLimit, reset.RequiredLevel, reset.LevelAfterReset, reset.RequiredMoney, reset.PointsPerReset, reset.RequiredResetItem),
            Is.EqualTo(((int?)null, 400, 10, 1, 1500, (ItemDefinition?)null)));
        Assert.That(
            (reset.MultiplyRequiredMoneyByResetCount, reset.ResetStats, reset.MultiplyPointsByResetCount, reset.ReplacePointsPerReset, reset.MoveHome, reset.LogOut),
            Is.EqualTo((true, true, true, true, true, true)));
        Assert.That((reset.PointsTiers.Count, reset.ItemCostTiers.Count), Is.EqualTo((0, 0)));
        var stats = new StatResetConfiguration();
        Assert.That(
            (stats.ChatCommandEnabled, stats.RequiredLevel, stats.RequiredMoney, stats.RequiredResetItem, stats.MoveHome, stats.LogOut),
            Is.EqualTo((true, 0, 1_000_000, (ItemDefinition?)null, true, true)));
        Assert.That((new ResetFeaturePlugIn().CreateDefaultConfig(), new StatResetFeaturePlugIn().CreateDefaultConfig()), Is.InstanceOf<(object, object)>());
        Assert.That(new ResetFeaturePlugIn().CreateDefaultConfig(), Is.TypeOf<ResetConfiguration>());
        Assert.That(new StatResetFeaturePlugIn().CreateDefaultConfig(), Is.TypeOf<StatResetConfiguration>());
    }

    /// <summary>RST-01, RST-03 and RST-05: the price is multiplied without an overflow, and isn't more than somebody can carry.</summary>
    /// <param name="resets">The resets before.</param>
    /// <param name="money">The price in the settings.</param>
    /// <param name="isMultiplied">Whether it's multiplied.</param>
    /// <param name="maximum">What a character can carry.</param>
    /// <param name="expectedCount">The number of the reset.</param>
    /// <param name="expected">The price.</param>
    [TestCase(4, 10_000_000, true, int.MaxValue, 5, 50_000_000)]
    [TestCase(4, 10_000_000, false, int.MaxValue, 5, 10_000_000)]
    [TestCase(49, 50_000_000, true, 2_000_000_000, 50, 2_000_000_000)]
    [TestCase(49, 50_000_000, true, int.MaxValue, 50, int.MaxValue)]
    [TestCase(49, 50_000_000, true, 0, 50, int.MaxValue)]
    [TestCase(int.MaxValue, 50_000_000, true, 2_000_000_000, int.MaxValue, 2_000_000_000)]
    [TestCase(0, -5, true, int.MaxValue, 1, 0)]
    [TestCase(-3, 5, true, int.MaxValue, -2, 0)]
    public void Money(int resets, int money, bool isMultiplied, int maximum, int expectedCount, int expected)
    {
        var count = ResetProgressionCalculator.GetNextResetCount(resets);
        var configuration = new ResetConfiguration { RequiredMoney = money, MultiplyRequiredMoneyByResetCount = isMultiplied };
        Assert.That((count, ResetProgressionCalculator.GetRequiredMoney(configuration, count, maximum)), Is.EqualTo((expectedCount, expected)));
    }

    /// <summary>RST-01 and RST-04: the points of the character, or else those of the settings.</summary>
    /// <param name="points">The points in the settings.</param>
    /// <param name="characterPoints">The points of the character.</param>
    /// <param name="count">The number of the reset.</param>
    /// <param name="isMultiplied">Whether they are multiplied.</param>
    /// <param name="expected">The points.</param>
    /// <param name="total">The points of all resets.</param>
    [TestCase(0, 500, 5, true, 2500, 7500)]
    [TestCase(400, 500, 5, true, 2500, 7500)]
    [TestCase(400, 0, 5, true, 2000, 6000)]
    [TestCase(400, 0, 5, false, 400, 2000)]
    [TestCase(1000, 0, 5_000_000, true, int.MaxValue, int.MaxValue)]
    [TestCase(1, 0, int.MaxValue, true, int.MaxValue, int.MaxValue)]
    [TestCase(500, -10, 5, true, 0, 0)]
    [TestCase(-10, 0, 5, true, 0, 0)]
    [TestCase(400, 0, 0, true, 0, 0)]
    public void Points(int points, int characterPoints, int count, bool isMultiplied, int expected, int total)
    {
        var configuration = new ResetConfiguration { PointsPerReset = points, MultiplyPointsByResetCount = isMultiplied };
        Assert.That(ResetProgressionCalculator.GetGrantedPoints(configuration, count, characterPoints), Is.EqualTo(expected));
        Assert.That(ResetProgressionCalculator.GetTotalPointsAfterReset(configuration, count, characterPoints), Is.EqualTo(total));
        configuration.ReplacePointsPerReset = false;
        Assert.That(ResetProgressionCalculator.GetGrantedPoints(configuration, count, characterPoints), Is.EqualTo(expected));
    }

    /// <summary>RST-02: points by the number of the reset. Those of a tier are never multiplied.</summary>
    /// <param name="count">The number of the reset.</param>
    /// <param name="points">The points of this reset.</param>
    /// <param name="total">The points of all resets.</param>
    /// <param name="isMultiplied">Whether the usual points are multiplied.</param>
    [Test]
    [Sequential]
    public void Tiers([Values(1, 5, 6, 10, 12)] int count, [Values(500, 500, 400, 400, 300)] int points, [Values(500, 2500, 2900, 4500, 5100)] int total, [Values(true, false, true, false, true)] bool isMultiplied)
    {
        var configuration = new ResetConfiguration
        {
            PointsPerReset = 77,
            ReplacePointsPerReset = false,
            MultiplyPointsByResetCount = isMultiplied,
            PointsTiers = [new() { MinimumResetCount = 11, PointsGranted = 300 }, new() { MinimumResetCount = 1, PointsGranted = 500 }, new() { MinimumResetCount = 6, PointsGranted = 400 }],
        };
        Assert.That(ResetProgressionCalculator.GetGrantedPoints(configuration, count, 0), Is.EqualTo(points));
        configuration.ReplacePointsPerReset = true;
        Assert.That(ResetProgressionCalculator.GetGrantedPoints(configuration, count, 0), Is.EqualTo(total));
    }

    /// <summary>The example of answer 192: before the first tier, the usual points are multiplied.</summary>
    /// <param name="count">The number of the reset.</param>
    /// <param name="points">The points of this reset.</param>
    /// <param name="total">The points of all resets.</param>
    [TestCase(1, 500, 500)]
    [TestCase(2, 1000, 1500)]
    [TestCase(3, 100, 1600)]
    [TestCase(4, 100, 1700)]
    public void MultiplierBeforeTier(int count, int points, int total)
    {
        var configuration = new ResetConfiguration { PointsPerReset = 500, ReplacePointsPerReset = false, PointsTiers = [new() { MinimumResetCount = 3, PointsGranted = 100 }] };
        Assert.That((ResetProgressionCalculator.GetGrantedPoints(configuration, count, 0), ResetProgressionCalculator.GetTotalPointsAfterReset(configuration, count, 0)), Is.EqualTo((points, total)));
        configuration.ReplacePointsPerReset = true;
        Assert.That(ResetProgressionCalculator.GetGrantedPoints(configuration, count, 0), Is.EqualTo(total));
    }

    /// <summary>Before the first tier the usual points count. A tier can't take points away.</summary>
    [Test]
    public void LateTier()
    {
        var second = new ResetConfiguration { PointsPerReset = 7, PointsTiers = [new() { MinimumResetCount = 2, PointsGranted = 10 }] };
        Assert.That(ResetProgressionCalculator.GetTotalPointsAfterReset(second, 3, 0), Is.EqualTo(27));
        var configuration = new ResetConfiguration { PointsPerReset = 7, PointsTiers = [new() { MinimumResetCount = 3, PointsGranted = 10 }, new() { MinimumResetCount = 5, PointsGranted = -10 }] };
        Assert.That(Enumerable.Range(1, 6).Select(x => ResetProgressionCalculator.GetTotalPointsAfterReset(configuration, x, 0)), Is.EqualTo(new[] { 7, 21, 31, 41, 41, 41 }));
    }

    /// <summary>How many items are needed.</summary>
    [Test]
    public void Items()
    {
        var configuration = new ResetConfiguration();
        Assert.That(ResetProgressionCalculator.GetRequiredItems(configuration, 5), Is.Zero);
        configuration.RequiredResetItem = ModelBuilder.Definition();
        Assert.That(ResetProgressionCalculator.GetRequiredItems(configuration, 5), Is.Zero);
        configuration.ItemCostTiers = [new() { MinimumResetCount = 4, RequiredItemAmount = 3 }, new() { MinimumResetCount = 2, RequiredItemAmount = 2 }, new() { MinimumResetCount = 6, RequiredItemAmount = -1 }];
        Assert.That(Enumerable.Range(1, 6).Select(x => ResetProgressionCalculator.GetRequiredItems(configuration, x)), Is.EqualTo(new[] { 0, 2, 2, 3, 3, 0 }));
    }
}
