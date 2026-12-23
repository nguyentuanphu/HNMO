// <copyright file="ItemMoveHandlerPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.RemoteView.Inventory;
using HNMO.Network.Packets;

/// <summary>Moves an item, as the packets of all versions ask for it.</summary>
public abstract class ItemMoveHandlerPlugInBase : PlayerPacketHandler
{
    private readonly MoveItemAction _action = new();

    /// <summary>Moves an item. Nothing happens if there is no such storage.</summary>
    /// <param name="player">The player.</param>
    /// <param name="fromSlot">The slot of the item.</param>
    /// <param name="fromStorage">Where it is.</param>
    /// <param name="toSlot">The new slot.</param>
    /// <param name="toStorage">Where it goes.</param>
    /// <returns>The task.</returns>
    protected async ValueTask MoveAsync(Player player, byte fromSlot, ItemStorageKind fromStorage, byte toSlot, ItemStorageKind toStorage)
    {
        if (fromStorage.Convert() is not { } from || toStorage.Convert() is not { } to)
        {
            return;
        }

        if (fromStorage.IsOpenFor(player) && toStorage.IsOpenFor(player))
        {
            await this._action.MoveItemAsync(player, fromSlot, from, toSlot, to).ConfigureAwait(false);
        }
        else
        {
            var item = player.GetStorage(from)?.GetItem(fromSlot);
            await player.InvokeViewPlugInAsync<IItemMoveFailedPlugIn>(x => x.ItemMoveFailedAsync(item)).ConfigureAwait(false);
        }
    }
}
