// <copyright file="RefineStone.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

/// <summary>The rule of a refine stone, which raises the level of a harmony option.</summary>
/// <param name="Chance">The chance, from 0 to 1.</param>
public sealed record RefineStone(double Chance)
{
    /// <summary>Gets the rule of the Lower Refine Stone.</summary>
    public static RefineStone Lower { get; } = new(0.2);

    /// <summary>Gets the rule of the Higher Refine Stone.</summary>
    public static RefineStone Higher { get; } = new(0.8);

    /// <summary>Uses the stone.</summary>
    /// <param name="level">The level of the harmony option, or <c>null</c>, if the item has none.</param>
    /// <param name="definedLevels">The levels which are defined for the option.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The outcome and the new level: the next defined one after a success, the lowest one after a failure.</returns>
    public (ConsumeOutcome Outcome, int? Level) Apply(int? level, IReadOnlyCollection<int> definedLevels, IRandomizer randomizer)
    {
        var higherLevels = definedLevels.Where(defined => defined > level).ToList();
        if (higherLevels.Count == 0)
        {
            return (ConsumeOutcome.Rejected, level);
        }

        return randomizer.NextRandomBool(this.Chance) ? (ConsumeOutcome.Succeeded, higherLevels.Min()) : (ConsumeOutcome.Failed, definedLevels.Min());
    }
}
