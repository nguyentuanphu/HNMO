// <copyright file="ArenaAutoPlayFeeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Verifies that Auto Play is free (0 Zen) in Arena for both start and running intervals,
/// while Season 6.3, Season 9, and Classic 0.97d continue to charge the configured Zen fee.
/// </summary>
[TestFixture]
public sealed class ArenaAutoPlayFeeTests
{
    [Test]
    public async ValueTask Arena_StartAndRunningFee_AreZeroAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 300;
        player.Attributes[Stats.MasterLevel] = 0;

        var config = new MuHelperConfiguration
        {
            CostPerStage = [20, 40, 60],
            StageInterval = TimeSpan.FromMinutes(10),
            PayInterval = TimeSpan.FromMinutes(5),
            ZenPerMinute = 100,
        };

        var prev = ArenaRules.ActiveForTests.Value;
        ArenaRules.ActiveForTests.Value = true;
        try
        {
            var startFee = MuHelperZenCostCalculator.Calculate(player, config, DateTime.UtcNow);
            var runningFee = MuHelperZenCostCalculator.Calculate(player, config, DateTime.UtcNow.AddMinutes(-25));

            Assert.Multiple(() =>
            {
                Assert.That(startFee, Is.EqualTo(0));
                Assert.That(runningFee, Is.EqualTo(0));
            });
        }
        finally
        {
            ArenaRules.ActiveForTests.Value = prev;
        }
    }

    [TestCase(HnmoSeasonInstance.SeasonSix)]
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Classic)]
    public async ValueTask NonArenaEditions_StillChargeStartAndRunningFeeAsync(string season)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 300;
        player.Attributes[Stats.MasterLevel] = 0;

        var config = new MuHelperConfiguration
        {
            CostPerStage = [20, 40],
            StageInterval = TimeSpan.FromMinutes(10),
            PayInterval = TimeSpan.FromMinutes(5),
            ZenPerMinute = 0,
        };

        var prevEnv = Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName);
        var prevOverride = ArenaRules.ActiveForTests.Value;
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, season);
        ArenaRules.ActiveForTests.Value = false;
        try
        {
            var startFee = MuHelperZenCostCalculator.Calculate(player, config, DateTime.UtcNow);
            var runningFee = MuHelperZenCostCalculator.Calculate(player, config, DateTime.UtcNow.AddMinutes(-15));

            Assert.Multiple(() =>
            {
                Assert.That(startFee, Is.EqualTo(6000));
                Assert.That(runningFee, Is.EqualTo(12000));
            });
        }
        finally
        {
            ArenaRules.ActiveForTests.Value = prevOverride;
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, prevEnv);
        }
    }
}
