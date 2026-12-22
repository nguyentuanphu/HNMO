// <copyright file="EquipmentSlots.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The slot numbers of worn items.
/// </summary>
public static class EquipmentSlots
{
    /// <summary>The slot of the main weapon, and of every weapon for two hands.</summary>
    public const byte LeftHandSlot = 0;

    /// <summary>The slot of the second weapon, shield or ammunition.</summary>
    public const byte RightHandSlot = 1;

    /// <summary>The helm slot.</summary>
    public const byte HelmSlot = 2;

    /// <summary>The armor slot.</summary>
    public const byte ArmorSlot = 3;

    /// <summary>The pants slot.</summary>
    public const byte PantsSlot = 4;

    /// <summary>The gloves slot.</summary>
    public const byte GlovesSlot = 5;

    /// <summary>The boots slot.</summary>
    public const byte BootsSlot = 6;

    /// <summary>The wings slot.</summary>
    public const byte WingsSlot = 7;

    /// <summary>The pet slot.</summary>
    public const byte PetSlot = 8;

    /// <summary>The pendant slot.</summary>
    public const byte PendantSlot = 9;

    /// <summary>The slot of the first ring.</summary>
    public const byte Ring1Slot = 10;

    /// <summary>The slot of the second ring.</summary>
    public const byte Ring2Slot = 11;

    /// <summary>The pentagram slot, which only Season 9 uses.</summary>
    public const byte PentagramSlot = 236;
}
