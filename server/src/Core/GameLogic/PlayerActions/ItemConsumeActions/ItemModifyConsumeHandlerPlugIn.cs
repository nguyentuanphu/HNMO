// <copyright file="ItemModifyConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Uses something, such as a jewel, on another item of the bag.</summary>
public abstract class ItemModifyConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    /// <remarks>The client is also told if the item was used up in vain.</remarks>
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await this.CanModifyAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false))
        {
            return false;
        }

        var before = ActivityLogEmitter.TrySnapshot(targetItem);
        if (!await this.ModifyAsync(player, targetItem!).ConfigureAwait(false))
        {
            return false;
        }

        ActivityLogEmitter.EmitItemUpgrade(player, before, targetItem!, this.GetType().Name);
        player.Show<IItemUpgradedPlugIn>(x => x.ItemUpgradedAsync(targetItem!));
        ItemExpirySender.QueueItemExpiry(player, targetItem!);
        return true;
    }

    /// <summary>Checks whether the other item can be changed at all.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The used item.</param>
    /// <param name="targetItem">The other item.</param>
    /// <param name="fruitUsage">What a fruit has to do.</param>
    /// <returns><c>true</c> if it's in the bag and not locked.</returns>
    protected async ValueTask<bool> CanModifyAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
        => await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            && targetItem?.Definition is not null
            && JewelTargets.IsAllowedSlot(targetItem.ItemSlot)
            && !await player.GameContext.Restrictions.RefuseLockedAsync(player, RestrictedAction.Upgrade, targetItem).ConfigureAwait(false);

    /// <summary>Changes the other item, or tries it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="targetItem">The other item.</param>
    /// <returns><c>false</c> if that's not possible. Then nothing was drawn, and the used item is kept.</returns>
    protected abstract ValueTask<bool> ModifyAsync(Player player, Item targetItem);
}
