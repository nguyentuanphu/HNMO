// <copyright file="PentagramAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Pentagram;

/// <summary>Actions accepted on packet <c>F5:5B</c> (<c>HnmoPentagramCommand</c>).</summary>
public enum PentagramAction : byte
{
    /// <summary>Requests the current Pentagram and Errtel state snapshot.</summary>
    Refresh = 0,

    /// <summary>Equips a pentagram from an inventory slot into <see cref="EquipmentSlots.PentagramSlot"/>.</summary>
    Equip = 1,

    /// <summary>Unequips the worn pentagram back into the inventory bag.</summary>
    Unequip = 2,

    /// <summary>Mounts an Errtel item from the inventory into a pentagram socket slot (0..4).</summary>
    AttachErrtel = 3,

    /// <summary>Extracts an Errtel from a pentagram socket slot (0..4) back to the inventory.</summary>
    RemoveErrtel = 4,

    /// <summary>Levels up an option on a mounted Errtel.</summary>
    LevelUpErrtel = 5,

    /// <summary>Adds the next rank option to a mounted Errtel.</summary>
    RankUpErrtel = 6,

    /// <summary>Executes a configured Pentagram/Errtel material mix.</summary>
    Mix = 7,
}
