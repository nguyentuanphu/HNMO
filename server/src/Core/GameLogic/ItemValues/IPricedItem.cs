// <copyright file="IPricedItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The properties of an item which decide its price.
/// </summary>
public interface IPricedItem : IDurableItem
{
    /// <summary>Gets the price settings, if this kind of item has some.</summary>
    ItemPriceDefinition? PriceDefinition { get; }

    /// <summary>Gets the current durability, which can be a fraction.</summary>
    double Durability { get; }

    /// <summary>Gets the drop level of this kind of item.</summary>
    int DropLevel { get; }

    /// <summary>Gets the value of this kind of item.</summary>
    int Value { get; }

    /// <summary>Gets a value indicating whether the item has the automatic price of wings.</summary>
    bool IsWing { get; }

    /// <summary>Gets a value indicating whether the item is of a kind which counts as a stack.</summary>
    bool IsStackable { get; }

    /// <summary>Gets a value indicating whether the item has its skill.</summary>
    bool HasSkill { get; }

    /// <summary>Gets a value indicating whether the item has the luck option.</summary>
    bool HasLuck { get; }

    /// <summary>Gets a value indicating whether the item has the guardian option.</summary>
    bool HasGuardianOption { get; }

    /// <summary>Gets the level of the additional option; 0 if the item has none.</summary>
    int OptionLevel { get; }

    /// <summary>Gets the level of the health recovery option; 0 if the item has none.</summary>
    int HealthRecoveryOptionLevel { get; }

    /// <summary>Gets the number of wing options.</summary>
    int WingOptionCount { get; }

    /// <summary>Gets the number of excellent options.</summary>
    int ExcellentOptionCount { get; }

    /// <summary>Gets how many options of the type <see cref="ItemOptionKind.Option"/> the item has, for price formulas.</summary>
    int OptionCount { get; }
}
