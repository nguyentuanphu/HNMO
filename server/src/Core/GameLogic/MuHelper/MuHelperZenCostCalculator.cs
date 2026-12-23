// <copyright file="MuHelperZenCostCalculator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using HNMO.GameLogic.Attributes;

/// <summary>Calculates what the helper costs.</summary>
public static class MuHelperZenCostCalculator
{
    /// <summary>Calculates the price of one interval.</summary>
    /// <param name="player">The player. All its levels count, also the master levels.</param>
    /// <param name="configuration">The settings.</param>
    /// <param name="startTimestamp">When the helper was started, in UTC.</param>
    /// <returns>The price; nothing without any stage.</returns>
    public static int Calculate(Player player, MuHelperConfiguration configuration, DateTime startTimestamp)
    {
        if (configuration.CostPerStage.Count == 0 || configuration.StageInterval <= TimeSpan.Zero || player.Attributes is not { } attributes)
        {
            return 0;
        }

        // The clock can have been set back meanwhile.
        var stages = (player.GameContext.Clock.UtcNow - startTimestamp) / configuration.StageInterval;
        var stage = (int)Math.Clamp(stages, 0, configuration.CostPerStage.Count - 1);
        return configuration.CostPerStage[stage] * ((int)attributes[Stats.Level] + (int)attributes[Stats.MasterLevel]);
    }
}
