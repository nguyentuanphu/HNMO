// <copyright file="ItemDowngrade.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crafting;

/// <summary>What is left of an item after a failed combination of a chaos weapon, first wings, or third wings.</summary>
/// <param name="Level">The level.</param>
/// <param name="HasSkill">If set to <c>true</c>, the item has its skill.</param>
/// <param name="HasLuck">If set to <c>true</c>, the item has luck.</param>
/// <param name="IsExcellent">If set to <c>true</c>, the item is excellent and keeps its skill on failure.</param>
/// <param name="OptionLevel">The current additional option level (<c>0</c> if absent).</param>
public readonly record struct ItemDowngrade(int Level, bool HasSkill, bool HasLuck, bool IsExcellent = false, int OptionLevel = 0)
{
    private const int MinimumLevel = 4;

    /// <summary>Applies the chaos weapon / first wings failure. From +4 on, rolls level in <c>0..Level-1</c>, preserves luck, keeps skill for excellent items (50% loss otherwise), and has a 50% chance to lower the option level by 1.</summary>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>What is left.</returns>
    public ItemDowngrade Apply(IRandomizer randomizer)
    {
        if (this.Level < MinimumLevel)
        {
            return this;
        }

        var level = randomizer.NextInt(0, this.Level);
        var keepsSkill = this.HasSkill && (this.IsExcellent || !randomizer.NextRandomBool());
        var optionLevel = this.OptionLevel > 0 && randomizer.NextRandomBool()
            ? this.OptionLevel - 1
            : this.OptionLevel;
        return new(level, keepsSkill, this.HasLuck, this.IsExcellent, optionLevel);
    }

    /// <summary>Applies the third wings failure rule: drops 2 or 3 levels (clamped to at least 0).</summary>
    /// <param name="level">The current item level.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The resulting level.</returns>
    public static int ApplyThirdWings(int level, IRandomizer randomizer)
        => Math.Max(0, level - randomizer.NextInt(2, 4));
}
