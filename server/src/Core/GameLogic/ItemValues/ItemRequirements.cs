// <copyright file="ItemRequirements.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Calculates what an item requires from a character.
/// </summary>
public static class ItemRequirements
{
    /// <summary>Gets the required value.</summary>
    /// <param name="item">The item.</param>
    /// <param name="requirement">One of the stored requirements of the item.</param>
    /// <param name="profile">The settings for this kind of item.</param>
    /// <returns>The value. A reduction can make it negative.</returns>
    public static int GetValue(IRequiringItem item, ItemRequirement requirement, ItemRequirementProfile profile)
    {
        if (!item.IsWearable)
        {
            return requirement.Value;
        }

        var stored = item.Level < requirement.MinimumItemLevel ? 0 : requirement.Value;
        return requirement.Kind switch
        {
            ItemRequirementKind.Other => stored,
            ItemRequirementKind.Level => GetLevel(item, stored, profile),
            _ => GetStat(item, requirement.Kind, stored, profile) - GetReduction(item, requirement.Kind),
        };
    }

    private static int GetLevel(IRequiringItem item, int stored, ItemRequirementProfile profile)
    {
        if (stored == 0)
        {
            return 0;
        }

        var itemLevel = item.IsTrainablePet ? 0 : item.Level;
        var excellent = profile.ExcellentRaisesLevel && item.IsExcellent ? profile.ExcellentLevelAdd : 0;
        return ToInteger(stored + ((Int128)profile.LevelPerItemLevel * itemLevel) + excellent);
    }

    private static int GetStat(IRequiringItem item, ItemRequirementKind kind, int stored, ItemRequirementProfile profile)
    {
        var value = stored != 0 && GetFormula(kind, profile) is { } formula ? Calculate(item, stored, formula, profile) : stored;
        return kind == ItemRequirementKind.Strength && value > 0 && item.OptionLevel > 0
            ? ToInteger(value + ((Int128)item.OptionLevel * profile.StrengthPerOptionLevel))
            : value;
    }

    private static int Calculate(IRequiringItem item, int stored, RequirementFormula formula, ItemRequirementProfile profile)
    {
        var requiredLevel = formula.UsesLevelRequirement
            ? item.Requirements.FirstOrDefault(other => other is { Kind: ItemRequirementKind.Level, Value: > 0, MinimumItemLevel: 0 })
            : null;
        var level = requiredLevel?.Value ?? GetDropLevel(item, formula, profile);
        return ToInteger(formula.Add + (stored * level * formula.Percent / 100));
    }

    private static Int128 GetDropLevel(IRequiringItem item, RequirementFormula formula, ItemRequirementProfile profile)
    {
        var bonus = item.IsAncient ? profile.AncientDropLevelBonus
            : item.IsExcellent ? profile.ExcellentDropLevelBonus
            : 0;
        return (Int128)item.DropLevel + bonus + ((Int128)item.Level * formula.LevelWeight);
    }

    private static RequirementFormula? GetFormula(ItemRequirementKind kind, ItemRequirementProfile profile) => kind switch
    {
        ItemRequirementKind.Strength => profile.Strength,
        ItemRequirementKind.Agility => profile.Agility,
        ItemRequirementKind.Vitality => profile.Vitality,
        ItemRequirementKind.Energy => profile.Energy,
        _ => profile.Leadership,
    };

    private static int GetReduction(IRequiringItem item, ItemRequirementKind kind)
    {
        var reduction = item.RequirementReductions.FirstOrDefault(option => option.Kind == kind);
        return (int)(reduction?.LevelValue ?? reduction?.OwnValue ?? 0);
    }

    private static int ToInteger(Int128 value) => (int)Int128.Clamp(value, int.MinValue, int.MaxValue);
}
