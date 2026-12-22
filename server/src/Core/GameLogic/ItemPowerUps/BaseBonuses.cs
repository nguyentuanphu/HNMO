// <copyright file="BaseBonuses.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The excellent and the ancient bonus of one base value. Without a bonus, a value is <c>null</c>.
/// </summary>
/// <param name="Excellent">The excellent bonus.</param>
/// <param name="Ancient">The ancient bonus.</param>
public readonly record struct BaseBonuses(int? Excellent, int? Ancient)
{
    /// <summary>Calculates the bonuses.</summary>
    /// <param name="input">The values of the item.</param>
    /// <param name="terms">The formulas.</param>
    /// <returns>The bonuses.</returns>
    public static BaseBonuses Calculate(BaseBonusInput input, BaseBonusTerms terms)
    {
        if (!input.IsExcellent && !input.IsAncient)
        {
            return default;
        }

        var factor = input.IsRise ? 2 : 1;
        var value = (int)input.BaseValue * factor;
        var excellent = GetExcellent(input, terms.Excellent, value);
        if (!input.IsAncient || terms.Ancient is not { } ancientTerm)
        {
            return new(excellent / factor, null);
        }

        var levelBonus = terms.AncientCountsLevelBonus ? (int)input.LevelBonus : 0;
        var ancient = ancientTerm.Compute(value + (excellent ?? 0) + levelBonus, input.DropLevel + input.AncientDropLevelBonus);
        return new(excellent / factor, ancient / factor);
    }

    private static int? GetExcellent(BaseBonusInput input, IBonusTerm? term, int value)
    {
        if (input.DropLevel <= 0 || term is null)
        {
            return null;
        }

        return input.FixedExcellentBonus > 0 ? input.FixedExcellentBonus : term.Compute(value, input.DropLevel);
    }
}
