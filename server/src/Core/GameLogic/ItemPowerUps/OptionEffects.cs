// <copyright file="OptionEffects.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Selects the effect of an item option.
/// </summary>
public static class OptionEffects
{
    /// <summary>Selects the effect for a level.</summary>
    /// <typeparam name="TEffect">The type of the effect.</typeparam>
    /// <param name="ownEffect">The effect of the option itself.</param>
    /// <param name="levels">The effects by level.</param>
    /// <param name="level">The level of the option, or of the item when the option follows it.</param>
    /// <param name="itemLevel">The level of the item.</param>
    /// <param name="isNormal">If set to <c>true</c>, it is a normal option. Without levels it is fixed: its own effect counts at every level.</param>
    /// <returns>The effect; <c>null</c> if the option has none.</returns>
    public static TEffect? Select<TEffect>(TEffect? ownEffect, IReadOnlyCollection<OptionEffectOfLevel<TEffect>> levels, int level, int itemLevel, bool isNormal)
        where TEffect : class
    {
        if (levels.FirstOrDefault(effect => effect.Level == level) is not { } ofLevel)
        {
            return level <= 1 || (isNormal && levels.Count == 0) ? ownEffect : null;
        }

        return ofLevel.RequiredItemLevel > itemLevel ? null : ofLevel.Effect ?? ownEffect;
    }
}
