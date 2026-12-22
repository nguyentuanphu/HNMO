// <copyright file="OptionUpgrade.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

/// <summary>The rule of the Jewel of Life, which adds the normal option to an item or raises its level.</summary>
/// <param name="Chance">The chance, from 0 to 1.</param>
/// <param name="LevelLimit">The highest level which the server allows, or <c>null</c>, if only the option itself has a limit.</param>
public sealed record OptionUpgrade(double Chance, int? LevelLimit)
{
    /// <summary>Gets the rule without changes by the host.</summary>
    public static OptionUpgrade Life { get; } = new(0.5, null);

    /// <summary>Adds an option to an item which has none. The first draw decides about the success, the second one about the option.</summary>
    /// <typeparam name="T">The type of the options.</typeparam>
    /// <param name="candidates">The options which this item can have.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The outcome and the new option, which starts at level 1.</returns>
    public (ConsumeOutcome Outcome, T? Added) Add<T>(IReadOnlyList<T> candidates, IRandomizer randomizer)
        where T : class
        => randomizer.NextRandomBool(this.Chance) ? (ConsumeOutcome.Succeeded, candidates.SelectRandom(randomizer)) : (ConsumeOutcome.Failed, null);

    /// <summary>Raises the option of an item by one level.</summary>
    /// <param name="level">The level of the option.</param>
    /// <param name="maximumLevel">The highest level which is defined for the option.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The outcome and the new level. After a failure it is 0, and the item loses the option.</returns>
    public (ConsumeOutcome Outcome, int Level) Raise(int level, int maximumLevel, IRandomizer randomizer)
    {
        if (level >= Math.Min(maximumLevel, this.LevelLimit ?? maximumLevel))
        {
            return (ConsumeOutcome.Rejected, level);
        }

        return randomizer.NextRandomBool(this.Chance) ? (ConsumeOutcome.Succeeded, level + 1) : (ConsumeOutcome.Failed, 0);
    }
}
