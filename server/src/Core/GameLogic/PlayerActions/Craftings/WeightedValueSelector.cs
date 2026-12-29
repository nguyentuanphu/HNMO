// <copyright file="WeightedValueSelector.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration;

/// <summary>Selects values from a <see cref="WeightedValueTable"/> or weighted array using an <see cref="IRandomizer"/>.</summary>
internal static class WeightedValueSelector
{
    /// <summary>Selects a value from a <see cref="WeightedValueTable"/> proportional to positive finite weights.</summary>
    /// <param name="table">The table.</param>
    /// <param name="random">The randomizer.</param>
    /// <returns>The selected value, or <c>null</c> when the table has no positive finite weights.</returns>
    public static int? Select(WeightedValueTable? table, IRandomizer random)
    {
        if (table?.Values is not { Count: > 0 } values)
        {
            return null;
        }

        var valid = values.Where(x => double.IsFinite(x.Weight) && x.Weight > 0).ToList();
        if (valid.Count == 0)
        {
            return null;
        }

        var totalWeight = valid.Sum(x => x.Weight);
        if (!double.IsFinite(totalWeight) || totalWeight <= 0)
        {
            return null;
        }

        var roll = random.NextDouble() * totalWeight;
        var cumulative = 0.0;
        foreach (var entry in valid)
        {
            cumulative += entry.Weight;
            if (roll < cumulative)
            {
                return entry.Value;
            }
        }

        return valid[^1].Value;
    }

    /// <summary>Selects an index from integer weights out of <paramref name="totalWeight"/>.</summary>
    /// <param name="weights">The weights for each index.</param>
    /// <param name="totalWeight">The exclusive upper bound for the random draw.</param>
    /// <param name="random">The randomizer.</param>
    /// <returns>The selected index, or <c>-1</c> if the draw falls outside all weights or <paramref name="weights"/> is empty.</returns>
    public static int SelectIndex(IReadOnlyList<int> weights, int totalWeight, IRandomizer random)
    {
        if (weights.Count == 0 || totalWeight <= 0)
        {
            return -1;
        }

        var roll = random.NextInt(0, totalWeight);
        long cumulative = 0;
        for (var i = 0; i < weights.Count; i++)
        {
            var weight = Math.Max(0, weights[i]);
            if (weight == 0)
            {
                continue;
            }

            cumulative += weight;
            if (roll < cumulative)
            {
                return i;
            }
        }

        return -1;
    }
}
