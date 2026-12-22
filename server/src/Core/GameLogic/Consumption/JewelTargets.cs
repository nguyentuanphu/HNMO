// <copyright file="JewelTargets.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

/// <summary>The rule about items on which a jewel can be used.</summary>
public static class JewelTargets
{
    /// <summary>Determines whether a jewel can be used on the item in a slot. Worn items are excluded.</summary>
    /// <param name="slot">The slot of the inventory.</param>
    /// <returns><c>true</c>, if the item isn't worn.</returns>
    public static bool IsAllowedSlot(byte slot) => slot > EquipmentSlots.Ring2Slot;
}
