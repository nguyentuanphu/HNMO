// <copyright file="MuHelperZenCostCalculator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.Arena;

/// <summary>
/// Calculates the Zen cost for the MU Helper and offline player based on the
/// player's total level and the elapsed stage derived from the server configuration.
/// </summary>
public static class MuHelperZenCostCalculator
{
    /// <summary>
    /// Calculates the Zen amount to charge for the current pay interval.
    /// In the Arena edition characters have 0 Zen, so Auto Play is free.
    /// </summary>
    /// <param name="player">The player being charged.</param>
    /// <param name="configuration">The MU helper server configuration.</param>
    /// <param name="startTimestamp">The timestamp when the session started, used to determine the current cost stage.</param>
    /// <returns>The Zen amount to deduct; 0 in Arena or if the configuration has no cost entries.</returns>
    public static int Calculate(Player player, MuHelperConfiguration configuration, DateTime startTimestamp)
    {
        if (ArenaRules.Active)
        {
            return 0;
        }

        long stageCost = 0;
        if (configuration.CostPerStage.Count > 0 && configuration.StageInterval > TimeSpan.Zero)
        {
            var elapsed = DateTime.UtcNow - startTimestamp;
            var currentStage = (int)(elapsed / configuration.StageInterval);
            currentStage = Math.Clamp(currentStage, 0, configuration.CostPerStage.Count - 1);

            var costMultiplier = configuration.CostPerStage[currentStage];
            var totalLevel = player.Level + (int)(player.Attributes?[Stats.MasterLevel] ?? 0);
            stageCost = (long)costMultiplier * totalLevel;
        }

        var perMinuteCost = configuration.ZenPerMinute > 0 && configuration.PayInterval > TimeSpan.Zero
            ? (long)Math.Round(configuration.ZenPerMinute * configuration.PayInterval.TotalMinutes)
            : 0;

        return (int)Math.Clamp(stageCost + perMinuteCost, 0, int.MaxValue);
    }
}