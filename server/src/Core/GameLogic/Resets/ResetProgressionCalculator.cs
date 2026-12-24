// <copyright file="ResetProgressionCalculator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

/// <summary>Calculates what a reset costs and what it gives.</summary>
public static class ResetProgressionCalculator
{
    /// <summary>Gets the number of the next reset.</summary>
    /// <param name="currentResets">How many there were.</param>
    /// <returns>The number.</returns>
    public static int GetNextResetCount(int currentResets) => currentResets == int.MaxValue ? int.MaxValue : currentResets + 1;

    /// <summary>Gets the price of a reset.</summary>
    /// <param name="configuration">The settings.</param>
    /// <param name="resetCount">The number of the reset.</param>
    /// <param name="maximumInventoryMoney">How much a character can carry; no more is needed.</param>
    /// <returns>The price.</returns>
    public static int GetRequiredMoney(ResetConfiguration configuration, int resetCount, int maximumInventoryMoney = int.MaxValue)
    {
        var factor = configuration.MultiplyRequiredMoneyByResetCount ? Math.Max(0, resetCount) : 1;
        return (int)Math.Min((long)Math.Max(0, configuration.RequiredMoney) * factor, maximumInventoryMoney > 0 ? maximumInventoryMoney : int.MaxValue);
    }

    /// <summary>Gets how many items a reset costs.</summary>
    /// <param name="configuration">The settings.</param>
    /// <param name="resetCount">The number of the reset.</param>
    /// <returns>The number of items.</returns>
    /// <remarks>Without tiers, and before the first one, it's none.</remarks>
    public static int GetRequiredItems(ResetConfiguration configuration, int resetCount)
        => configuration.RequiredResetItem is null ? 0
            : Math.Max(0, configuration.ItemCostTiers.Where(x => x.MinimumResetCount <= resetCount).MaxBy(x => x.MinimumResetCount)?.RequiredItemAmount ?? 0);

    /// <summary>Gets the points which a reset gives.</summary>
    /// <param name="configuration">The settings.</param>
    /// <param name="resetCount">The number of the reset.</param>
    /// <param name="characterPoints">The points per reset of the character, if the settings leave it to that.</param>
    /// <returns>The points.</returns>
    /// <remarks>
    /// With tiers, points which replace the free ones are those of all resets so far. Unconfirmed: these sums have no multiplier, but the
    /// points of a single reset have it, also with tiers.
    /// </remarks>
    public static int GetGrantedPoints(ResetConfiguration configuration, int resetCount, int characterPoints)
        => configuration is { ReplacePointsPerReset: true, PointsTiers.Count: > 0 }
            ? GetTotalPointsAfterReset(configuration, resetCount, characterPoints)
            : (int)Math.Min((long)GetPointsOf(configuration, resetCount, characterPoints) * (configuration.MultiplyPointsByResetCount ? Math.Max(0, resetCount) : 1), int.MaxValue);

    /// <summary>Gets the sum of the points of all resets up to one, each without a multiplier.</summary>
    /// <param name="configuration">The settings.</param>
    /// <param name="resetCount">The number of the reset.</param>
    /// <param name="characterPoints">The points per reset of the character, if the settings leave it to that.</param>
    /// <returns>The points.</returns>
    public static int GetTotalPointsAfterReset(ResetConfiguration configuration, int resetCount, int characterPoints)
    {
        // All resets from one tier to the next give the same.
        var starts = configuration.PointsTiers.Select(x => x.MinimumResetCount).Where(x => x > 1 && x <= resetCount).Append(1).Distinct().Order().ToList();
        var total = 0L;
        for (var i = 0; i < starts.Count && total < int.MaxValue; i++)
        {
            var end = i + 1 < starts.Count ? starts[i + 1] : resetCount + 1L;
            total += Math.Max(0, end - starts[i]) * GetPointsOf(configuration, starts[i], characterPoints);
        }

        return (int)Math.Min(total, int.MaxValue);
    }

    /// <remarks>Before the first tier, the usual points count: those of the character, or else those of the settings.</remarks>
    private static int GetPointsOf(ResetConfiguration configuration, int resetCount, int characterPoints)
    {
        var tier = configuration.PointsTiers.Where(x => x.MinimumResetCount <= resetCount).MaxBy(x => x.MinimumResetCount);
        var usual = characterPoints == 0 ? configuration.PointsPerReset : characterPoints;
        return Math.Max(0, tier?.PointsGranted ?? usual);
    }
}
