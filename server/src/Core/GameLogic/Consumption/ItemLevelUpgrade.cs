// <copyright file="ItemLevelUpgrade.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

/// <summary>The rule of a jewel which raises the level of an item.</summary>
/// <param name="SuccessPercentage">The chance in percent.</param>
/// <param name="LuckBonusPercentage">What the luck option of the item adds to the chance, in percent.</param>
/// <param name="MaximumLevel">The highest item level at which the jewel can be used.</param>
/// <param name="ResetFromLevel">The item level from which a failure sets the level to 0. Below it, the item loses one level.</param>
public sealed record ItemLevelUpgrade(int SuccessPercentage, int LuckBonusPercentage, int MaximumLevel, int ResetFromLevel)
{
    /// <summary>Gets the rule of the Jewel of Bless.</summary>
    public static ItemLevelUpgrade Bless { get; } = new(100, 0, 5, 0);

    /// <summary>Gets the rule of the Jewel of Soul.</summary>
    public static ItemLevelUpgrade Soul { get; } = new(50, 25, 8, 7);

    /// <summary>Gets the lowest item level at which the jewel can be used.</summary>
    public int MinimumLevel { get; init; }

    /// <summary>Gets the number of levels which a success adds.</summary>
    public int LevelAmount { get; init; } = 1;

    /// <summary>Uses the jewel. A possible use draws once, also with a chance of 100 percent.</summary>
    /// <param name="level">The level of the item.</param>
    /// <param name="isAncient">Whether the item is ancient. Retained for caller compatibility; ignored because Bless and Soul upgrade ancient items like others.</param>
    /// <param name="hasLuck">If set to <c>true</c>, the item has the luck option.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The outcome and the new level.</returns>
    public (ConsumeOutcome Outcome, int Level) Apply(int level, bool isAncient, bool hasLuck, IRandomizer randomizer)
    {
        if (level < this.MinimumLevel || level > this.MaximumLevel)
        {
            return (ConsumeOutcome.Rejected, level);
        }

        var percentage = Math.Clamp(this.SuccessPercentage + (hasLuck ? this.LuckBonusPercentage : 0), 0, 100);
        if (randomizer.NextRandomBool(percentage / 100.0))
        {
            return (ConsumeOutcome.Succeeded, level + this.LevelAmount);
        }

        return (ConsumeOutcome.Failed, level >= this.ResetFromLevel ? 0 : Math.Max(0, level - 1));
    }
}
