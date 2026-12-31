// -----------------------------------------------------------------------
// <copyright file="ItemModifyConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Threading;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>
/// Consume handler to modify items which are specified by the target slot.
/// </summary>
public abstract class ItemModifyConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    private static readonly AsyncLocal<Player?> CurrentConsumingPlayer = new();

    /// <summary>Gets the player currently executing <see cref="ModifyItem"/> on this async flow, if any.</summary>
    protected Player? CurrentPlayer => CurrentConsumingPlayer.Value;

    /// <inheritdoc/>
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return false;
        }

        if (targetItem is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.JewelNeedsAnItem)).ConfigureAwait(false);
            return false;
        }

        if (targetItem.ItemSlot <= InventoryConstants.LastEquippableItemSlotIndex)
        {
            // It shouldn't be possible to upgrade an equipped item.
            // The original server allowed this, however people managed to downgrade their maxed out weapons to +6 when some
            // visual bugs on the client occured :D Example: On the server side there is a jewel of bless on a certain slot,
            // but client shows a health potion. When the client then consumes the potion it would apply the bless to item slot 0.
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.JewelNotOnWornItem)).ConfigureAwait(false);
            return false;
        }

        if (!this.CheckPreconditions(player, item))
        {
            return false;
        }

        // K3: read before the jewel is used up. A bound jewel makes the item it goes into bound (owner decision, #506).
        var boundSource = HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.FindBound([item]);
        var previousOptions = targetItem.ItemOptions.ToList();
        CurrentConsumingPlayer.Value = player;
        bool modified;
        try
        {
            modified = this.ModifyItem(targetItem, player.PersistenceContext);
        }
        finally
        {
            CurrentConsumingPlayer.Value = null;
        }

        if (!modified)
        {
            await player.ShowLocalizedBlueMessageAsync(this.GetRefusalMessageKey(targetItem)).ConfigureAwait(false);
            return false;
        }

        // An option which was removed from the item is deleted: without its item, its row would stay in the database forever.
        foreach (var removedOption in previousOptions.Except(targetItem.ItemOptions))
        {
            await player.PersistenceContext.DeleteAsync(removedOption).ConfigureAwait(false);
        }

        HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.BindResults(boundSource, [targetItem], "JewelApply");
        await this.ConsumeSourceItemAsync(player, item).ConfigureAwait(false);

        await player.InvokeViewPlugInAsync<IItemUpgradedPlugIn>(p => p.ItemUpgradedAsync(targetItem)).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Modifies the item.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="persistenceContext">The persistence context.</param>
    /// <returns>Flag indicating whether the modification of the item occured.</returns>
    protected abstract bool ModifyItem(Item item, IContext persistenceContext);

    /// <summary>
    /// Gets the key of the message which tells the player why the item wasn't modified.
    /// </summary>
    /// <param name="item">The item which wasn't modified.</param>
    /// <returns>The key of the <see cref="PlayerMessage"/>.</returns>
    protected virtual string GetRefusalMessageKey(Item item) => nameof(PlayerMessage.JewelDoesNotFitItem);
}