// <copyright file="HandSlotRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Decides which items can be held at the same time. Items without a definition of wearable slots exclude nothing.
/// </summary>
public static class HandSlotRules
{
    /// <summary>Determines whether an item can't be worn because of what the other hand holds.</summary>
    /// <param name="slot">The slot where the item should go.</param>
    /// <param name="item">The item.</param>
    /// <param name="otherHand">The item in the other hand, if any.</param>
    /// <returns><c>true</c> if the items exclude each other.</returns>
    public static bool Conflicts(int slot, IHandItem item, IHandItem? otherHand)
    {
        return otherHand is { HasWearableSlots: true } && item.HasWearableSlots && slot switch
        {
            EquipmentSlots.LeftHandSlot => NeedsBothHands(item) && !otherHand.IsAmmunition,
            EquipmentSlots.RightHandSlot => ((item.IsShield || item.FitsEitherHand) && NeedsBothHands(otherHand))
                || (!item.IsShield && NeedsBothHands(item) && !otherHand.IsAmmunition),
            _ => false,
        };
    }

    private static bool NeedsBothHands(IHandItem item) => item.Width >= 2;
}
