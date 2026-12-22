// <copyright file="EquippedItemsChangedEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// Tells which worn item was put on or taken off.
/// </summary>
/// <param name="item">The item.</param>
/// <param name="isEquipped">If set to <c>true</c>, it was put on.</param>
public sealed class EquippedItemsChangedEventArgs(Item item, bool isEquipped) : EventArgs
{
    /// <summary>Gets the item.</summary>
    public Item Item => item;

    /// <summary>Gets a value indicating whether it was put on.</summary>
    public bool IsEquipped => isEquipped;
}
