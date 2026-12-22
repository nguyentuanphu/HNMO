// <copyright file="ItemPickFailReason.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// The reasons why an item isn't picked up into a slot of its own.
/// </summary>
public enum ItemPickFailReason
{
    /// <summary>No reason.</summary>
    Undefined = 0,

    /// <summary>It isn't possible.</summary>
    General,

    /// <summary>The item was put on a stack.</summary>
    ItemStacked,

    /// <summary>The inventory can't hold more money.</summary>
    MaximumInventoryMoneyReached,
}
