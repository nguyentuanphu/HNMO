// <copyright file="ItemRequirementProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The settings which decide how the requirements of an item grow. The initial values are those of the default profile.
/// </summary>
public sealed record ItemRequirementProfile
{
    private static readonly RequirementFormula CommonFormula = new(20, 3, 3);

    /// <summary>Gets the default profile.</summary>
    public static ItemRequirementProfile Default { get; } = new();

    /// <summary>Gets how much each item level adds to the required level. The level of a trainable pet doesn't count.</summary>
    public int LevelPerItemLevel { get; init; }

    /// <summary>Gets a value indicating whether <see cref="ExcellentLevelAdd"/> counts.</summary>
    public bool ExcellentRaisesLevel { get; init; } = true;

    /// <summary>Gets how much an excellent option adds to the required level.</summary>
    public int ExcellentLevelAdd { get; init; }

    /// <summary>Gets how much each level of the additional option adds to the required strength.</summary>
    public int StrengthPerOptionLevel { get; init; } = 4;

    /// <summary>Gets how many drop levels an ancient item counts more.</summary>
    public int AncientDropLevelBonus { get; init; } = 30;

    /// <summary>Gets how many drop levels an excellent item counts more. An ancient item only gets <see cref="AncientDropLevelBonus"/>.</summary>
    public int ExcellentDropLevelBonus { get; init; } = 25;

    /// <summary>
    /// Gets a value indicating whether the stored level requirement replaces the drop level in the formulas. Items
    /// without such a requirement for every item level keep the drop level.
    /// </summary>
    public bool UsesLevelRequirement { get; init; }

    /// <summary>Gets the formula of the strength; <c>null</c> keeps the stored value.</summary>
    public RequirementFormula? Strength { get; init; } = CommonFormula;

    /// <summary>Gets the formula of the agility; <c>null</c> keeps the stored value.</summary>
    public RequirementFormula? Agility { get; init; } = CommonFormula;

    /// <summary>Gets the formula of the vitality; <c>null</c> keeps the stored value.</summary>
    public RequirementFormula? Vitality { get; init; } = CommonFormula;

    /// <summary>Gets the formula of the energy; <c>null</c> keeps the stored value.</summary>
    public RequirementFormula? Energy { get; init; } = new(20, 3, 4);

    /// <summary>Gets the formula of the leadership; <c>null</c> keeps the stored value.</summary>
    public RequirementFormula? Leadership { get; init; } = CommonFormula;
}
