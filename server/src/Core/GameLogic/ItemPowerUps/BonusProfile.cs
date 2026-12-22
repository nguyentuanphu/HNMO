// <copyright file="BonusProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The formulas for the excellent and ancient bonuses of an item.
/// </summary>
public sealed record BonusProfile
{
    /// <summary>Gets a formula set which gives nothing.</summary>
    public static BaseBonusTerms None { get; } = new(null, null);

    /// <summary>Gets the formulas for the defense of an armor part.</summary>
    public BaseBonusTerms ArmorDefense { get; init; } = None;

    /// <summary>Gets the formulas for the defense rate of a shield.</summary>
    public BaseBonusTerms ShieldDefenseRate { get; init; } = None;

    /// <summary>Gets the formulas for the defense of a shield.</summary>
    public BaseBonusTerms ShieldDefense { get; init; } = None;

    /// <summary>Gets the formulas for the damage of a weapon.</summary>
    public BaseBonusTerms WeaponDamage { get; init; } = None;

    /// <summary>Gets the formulas for the rise of a staff.</summary>
    public BaseBonusTerms StaffRise { get; init; } = None;

    /// <summary>Gets the formulas for the rise of a scepter.</summary>
    public BaseBonusTerms ScepterRise { get; init; } = None;

    /// <summary>Gets the formulas for the rise of a book.</summary>
    public BaseBonusTerms BookRise { get; init; } = None;

    /// <summary>Gets how many drop levels an ancient item counts more.</summary>
    public int AncientDropLevelBonus { get; init; } = 30;
}
