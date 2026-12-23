// <copyright file="PickupItemAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Takes something from the ground.</summary>
public class PickupItemAction
{
    /// <summary>Takes money or an item.</summary>
    /// <param name="player">The player.</param>
    /// <param name="dropId">The number of the drop on the map.</param>
    /// <returns>The task.</returns>
    public ValueTask PickupItemAsync(Player player, ushort dropId) => player.RunPersistenceExclusiveAsync(async () =>
    {
        void ShowFailure() => player.Show<IItemPickUpFailedPlugIn>(x => x.ItemPickUpFailedAsync(ItemPickFailReason.General));
        if (await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.PickUp, ShowFailure).ConfigureAwait(false))
        {
            return;
        }

        // While something is put aside, the bag can still change back to what it was.
        if (player.BackupInventory is not null
            || player.CurrentMap?.GetDrop(dropId) is not { } drop
            || !player.IsAlive
            || !PickupRules.IsInReach(player.Position, drop.Position)
            || drop.Owners?.Contains(player) is false
            || !drop.TryTake())
        {
            ShowFailure();
            return;
        }

        var isTaken = false;
        try
        {
            isTaken = drop is DroppedMoney money && MoneyPayment.Pay(money, player);
        }
        finally
        {
            if (isTaken)
            {
                await drop.CurrentMap.RemoveAsync(drop).ConfigureAwait(false);
            }
            else
            {
                await drop.PutBackAsync().ConfigureAwait(false);
            }
        }

        if (!isTaken)
        {
            ShowFailure();
        }
    });
}
