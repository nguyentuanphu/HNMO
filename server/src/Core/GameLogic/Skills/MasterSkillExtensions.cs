// <copyright file="MasterSkillExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Calculates what a learned master skill gives.</summary>
/// <remarks>Unconfirmed: the variable of the formulas is called <c>level</c>, as in the formulas for the experience.</remarks>
public static class MasterSkillExtensions
{
    private static readonly ConcurrentDictionary<(string Formula, int MaxLevel), ConcurrentDictionary<int, float?>> ValueCache = new();

    /// <summary>Calculates the value of a skill.</summary>
    /// <param name="skillEntry">The learned skill.</param>
    /// <returns>The value; 0 for another kind of skill, or if the formula can't be calculated.</returns>
    public static float CalculateValue(this SkillEntry skillEntry) => skillEntry.FindValue() ?? 0;

    /// <summary>Calculates the value which the client shows.</summary>
    /// <param name="skillEntry">The learned skill.</param>
    /// <returns>The value.</returns>
    public static float CalculateDisplayValue(this SkillEntry skillEntry) => skillEntry.CalculateDisplayValue(skillEntry.Level);

    /// <summary>Calculates the value which the client shows for the next level.</summary>
    /// <param name="skillEntry">The learned skill.</param>
    /// <returns>The value.</returns>
    /// <remarks>Unconfirmed: it's also calculated beyond the highest level.</remarks>
    public static float CalculateNextDisplayValue(this SkillEntry skillEntry) => skillEntry.CalculateDisplayValue(skillEntry.Level + 1);

    /// <summary>Calculates the value of a skill.</summary>
    /// <param name="skillEntry">The learned skill.</param>
    /// <returns>The value; <c>null</c> if there is none.</returns>
    internal static float? FindValue(this SkillEntry skillEntry)
        => skillEntry.Skill?.MasterDefinition is { } definition && skillEntry.Level > 0 ? Calculate(definition.ValueFormula, definition.MaximumLevel, skillEntry.Level) : null;

    /// <summary>Unconfirmed: without a formula of its own, the value itself is shown.</summary>
    private static float CalculateDisplayValue(this SkillEntry skillEntry, int level)
        => skillEntry.Skill?.MasterDefinition is { } definition
            ? Calculate(string.IsNullOrWhiteSpace(definition.DisplayValueFormula) ? definition.ValueFormula : definition.DisplayValueFormula, definition.MaximumLevel, level) ?? 0
            : 0;

    private static float? Calculate(string formula, int maxLevel, int level)
    {
        var table = ValueCache.GetOrAdd((formula, maxLevel), static _ => new());
        return table.GetOrAdd(
            level,
            lvl => (float?)Formula.Calculate(formula, new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["level"] = lvl }));
    }
}
