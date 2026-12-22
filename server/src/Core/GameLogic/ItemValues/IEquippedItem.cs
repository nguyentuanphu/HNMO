// <copyright file="IEquippedItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An item in an equipment slot, whose effect depends on its durability.
/// </summary>
public interface IEquippedItem : IDurableItem
{
    /// <summary>Gets the slot of the item.</summary>
    byte Slot { get; }

    /// <summary>Gets the current durability, which can be a fraction.</summary>
    double Durability { get; }

    /// <summary>Gets a value indicating whether the item is a transformation ring.</summary>
    bool IsTransformationRing { get; }
}
