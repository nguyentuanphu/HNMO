// <copyright file="BaseConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;

/// <summary>Knows what is the same for all items which can be used.</summary>
public abstract class BaseConsumeHandlerPlugIn : IItemConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public abstract ItemIdentifier Key { get; }

    /// <summary>Checks whether the player can use the item now.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="targetItem">The item on which it's used, if any.</param>
    /// <param name="fruitUsage">What a fruit has to do.</param>
    /// <returns><c>true</c> if the player lives, does nothing else and has the item in the bag.</returns>
    public virtual ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
        => new(player.PlayerState.CurrentState == PlayerState.EnteredWorld && player.IsAlive && player.Inventory?.GetItem(item.ItemSlot) == item);
}
