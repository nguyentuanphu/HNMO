// <copyright file="IInventoryStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// The inventory of a character, with the items which it wears.
/// </summary>
public interface IInventoryStorage : IStorage
{
    /// <summary>Occurs after an item was put on or taken off. The items can have changed again meanwhile.</summary>
    event EventHandler<EquippedItemsChangedEventArgs>? EquippedItemsChanged;

    /// <summary>Gets the worn items, in the order of their slots.</summary>
    IReadOnlyList<Item> EquippedItems { get; }

    /// <summary>Gets the arrows or bolts in one of the hands, if any.</summary>
    Item? EquippedAmmunitionItem { get; }
}
