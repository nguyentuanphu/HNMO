// <copyright file="EquippedItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// An item in an equipment slot, for tests.
/// </summary>
internal sealed record EquippedItem : IEquippedItem
{
    public byte Slot { get; init; } = EquipmentSlots.ArmorSlot;

    public double Durability { get; init; }

    public int BaseDurability { get; init; }

    public int Level { get; init; }

    public bool IsWearable { get; init; } = true;

    public bool IsTrainablePet { get; init; }

    public bool IsTransformationRing { get; init; }

    public bool IsAncient { get; init; }

    public bool IsExcellent { get; init; }
}
