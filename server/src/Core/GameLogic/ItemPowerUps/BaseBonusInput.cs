// <copyright file="BaseBonusInput.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The values of an item which decide its excellent and ancient bonus.
/// </summary>
public sealed record BaseBonusInput
{
    /// <summary>Gets the base value of the item.</summary>
    public float BaseValue { get; init; }

    /// <summary>Gets the bonus of the item level.</summary>
    public float LevelBonus { get; init; }

    /// <summary>Gets the drop level of this kind of item, without any bonus.</summary>
    public int DropLevel { get; init; }

    /// <summary>Gets how many drop levels an ancient item counts more.</summary>
    public int AncientDropLevelBonus { get; init; } = 30;

    /// <summary>Gets the bonus which replaces the excellent formula; 0 if there is none.</summary>
    public int FixedExcellentBonus { get; init; }

    /// <summary>Gets a value indicating whether the item has an excellent option.</summary>
    public bool IsExcellent { get; init; }

    /// <summary>Gets a value indicating whether the item is an ancient one.</summary>
    public bool IsAncient { get; init; }

    /// <summary>
    /// Gets a value indicating whether the value is a rise of a staff, scepter or book. Its bonuses are calculated
    /// from the doubled value and then halved.
    /// </summary>
    public bool IsRise { get; init; }
}
