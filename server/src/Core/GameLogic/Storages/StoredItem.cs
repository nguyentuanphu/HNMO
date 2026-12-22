// <copyright file="StoredItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;

/// <summary>
/// An item with the size which it had when it was put in its place.
/// </summary>
/// <remarks>The size of a kind of item can change while the server runs. The cells must be freed as they were taken.</remarks>
/// <param name="item">The item.</param>
internal sealed class StoredItem(Item item) : IGridItem, IHandItem
{
    /// <summary>Gets the item.</summary>
    public Item Item => item;

    /// <inheritdoc cref="IGridItem.Width" />
    public int Width { get; } = item.Definition?.Width ?? 0;

    /// <inheritdoc />
    public int Height { get; } = item.Definition?.Height ?? 0;

    /// <inheritdoc />
    public bool HasWearableSlots => item.Definition?.ItemSlot is not null;

    /// <inheritdoc />
    public bool IsShield => item.Definition?.IsShield() is true;

    /// <inheritdoc />
    public bool IsAmmunition => item.Definition?.IsAmmunition is true;

    /// <inheritdoc />
    public bool FitsEitherHand => item.Definition is { } definition
        && definition.FitsSlot(x => x == EquipmentSlots.LeftHandSlot)
        && definition.FitsSlot(x => x == EquipmentSlots.RightHandSlot);
}
