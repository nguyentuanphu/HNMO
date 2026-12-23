// <copyright file="FreeTicketItems.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Finds free tickets for mini games. Stands in until HNMO's own file is there.</summary>
public static class FreeTicketItems
{
    /// <summary>Finds a free ticket. Its level doesn't matter.</summary>
    /// <param name="player">The player.</param>
    /// <param name="miniGameDefinition">The mini game.</param>
    /// <param name="ticketInventoryIndex">The slot which the client has named; 0xFF for none.</param>
    /// <returns>The ticket; <c>null</c> if there is none.</returns>
    /// <remarks>Unconfirmed: the ticket in the named slot comes first, then the one in the lowest slot.</remarks>
    public static Item? Find(Player player, MiniGameDefinition miniGameDefinition, byte ticketInventoryIndex)
        => miniGameDefinition.FreeTicketItem is { } ticket
            ? player.Inventory?.Items.Where(x => x.Definition == ticket && x.Durability > 0).OrderBy(x => x.ItemSlot != ticketInventoryIndex).ThenBy(x => x.ItemSlot).FirstOrDefault()
            : null;
}
