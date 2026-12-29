// <copyright file="ItemDowngrade.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crafting;

/// <summary>What is left of an item after a failed combination of a chaos weapon or the first wings.</summary>
/// <param name="Level">The level.</param>
/// <param name="HasSkill">If set to <c>true</c>, the item has its skill.</param>
/// <param name="HasLuck">If set to <c>true</c>, the item has luck.</param>
public readonly record struct ItemDowngrade(int Level, bool HasSkill, bool HasLuck)
{
    private const int MinimumLevel = 4;

    /// <summary>Applies the failure. An item from +4 on rolls a new level in <c>0..Level-1</c>, rolls skill loss, and preserves luck.</summary>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>What is left.</returns>
    public ItemDowngrade Apply(IRandomizer randomizer)
    {
        if (this.Level < MinimumLevel)
        {
            return this;
        }

        var level = randomizer.NextInt(0, this.Level);
        var keepsSkill = this.HasSkill && !randomizer.NextRandomBool();
        return new(level, keepsSkill, this.HasLuck);
    }
}
