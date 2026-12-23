// <copyright file="ItemRepairHandlerPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Repairs one item, or all of them.</summary>
public abstract class ItemRepairHandlerPlugInBase : PlayerPacketHandler
{
    private const byte AllItems = 0xFF;

    private readonly ItemRepairAction _action = new();

    /// <summary>Repairs.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the item, or 255 for all which the character wears.</param>
    /// <returns>The task.</returns>
    protected ValueTask RepairAsync(Player player, byte slot)
        => slot == AllItems ? this._action.RepairAllItemsAsync(player) : this._action.RepairItemAsync(player, slot);
}
