// <copyright file="IPowerUpItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An item which changes the attributes of the character who wears it.
/// </summary>
public interface IPowerUpItem : IEquippedItem
{
    /// <summary>Gets the group of this kind of item.</summary>
    int Group { get; }

    /// <summary>Gets the number of this kind of item within its group.</summary>
    int Number { get; }

    /// <summary>Gets the drop level of this kind of item.</summary>
    int DropLevel { get; }

    /// <summary>Gets a value indicating whether this kind of item fits a slot from the helm to the boots.</summary>
    bool IsArmorPart { get; }

    /// <summary>Gets a value indicating whether the item is a shield.</summary>
    bool IsShield { get; }

    /// <summary>Gets a value indicating whether the item is jewelry.</summary>
    bool IsJewelry { get; }

    /// <summary>Gets the bonus which replaces the excellent formula of weapons; 0 if there is none.</summary>
    int FixedExcellentBonus { get; }

    /// <summary>Gets the formulas for the excellent and ancient bonuses.</summary>
    BonusProfile BonusProfile { get; }

    /// <summary>Gets the values which every item of this kind gives, in their order.</summary>
    IReadOnlyList<BasePowerUp> BasePowerUps { get; }

    /// <summary>Gets the options of the item, in their order.</summary>
    IReadOnlyList<PowerUpOption> Options { get; }
}
