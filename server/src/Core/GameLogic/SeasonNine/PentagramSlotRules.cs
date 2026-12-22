// <copyright file="PentagramSlotRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Decides which items the pentagram slot takes.
/// </summary>
public static class PentagramSlotRules
{
    /// <summary>Determines whether an item can be worn in <see cref="EquipmentSlots.PentagramSlot"/>.</summary>
    /// <param name="realm">The realm. Only Season 9 has pentagrams.</param>
    /// <param name="itemGroup">The group of the item.</param>
    /// <param name="itemNumber">The number of the item within its group.</param>
    /// <returns><c>true</c> if the slot takes the item.</returns>
    public static bool Accepts(RealmKind realm, int itemGroup, int itemNumber)
    {
        return realm == RealmKind.SeasonNine && itemGroup == 12 && itemNumber is >= 200 and <= 214;
    }
}
