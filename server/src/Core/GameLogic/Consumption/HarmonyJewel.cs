// <copyright file="HarmonyJewel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

/// <summary>The rule of the Jewel of Harmony, which adds a harmony option.</summary>
public static class HarmonyJewel
{
    private const double Chance = 0.5;

    /// <summary>Uses the jewel. The first draw decides about the success, the second one about the option.</summary>
    /// <typeparam name="T">The type of the options.</typeparam>
    /// <param name="isAllowed">If set to <c>false</c>, the item is ancient or has a harmony option already.</param>
    /// <param name="itemLevel">The level of the item.</param>
    /// <param name="requiredStrength">The required strength of the item.</param>
    /// <param name="requiredAgility">The required agility of the item.</param>
    /// <param name="candidates">The options which are defined for the item.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <param name="chance">The chance, from 0 to 1.</param>
    /// <returns>The outcome and the added option. Without an option which fits to the item, the jewel is kept, and nothing is drawn (BUG-ACTIONS-10).</returns>
    public static (ConsumeOutcome Outcome, HarmonyCandidate<T>? Added) Apply<T>(bool isAllowed, int itemLevel, int requiredStrength, int requiredAgility, IEnumerable<HarmonyCandidate<T>> candidates, IRandomizer randomizer, double chance = Chance)
        where T : class
    {
        if (!isAllowed)
        {
            return (ConsumeOutcome.Rejected, null);
        }

        var fitting = candidates.Where(candidate => candidate.BaseLevel <= itemLevel
            && (candidate.Reduces != ReducedRequirement.Strength || requiredStrength != 0)
            && (candidate.Reduces != ReducedRequirement.Agility || requiredAgility != 0)).ToList();
        if (fitting.Count == 0)
        {
            return (ConsumeOutcome.Rejected, null);
        }

        if (!randomizer.NextRandomBool(chance))
        {
            return (ConsumeOutcome.Failed, null);
        }

        return (ConsumeOutcome.Succeeded, fitting.SelectWeightedRandom(fitting.Select(candidate => candidate.Weight), randomizer));
    }
}
