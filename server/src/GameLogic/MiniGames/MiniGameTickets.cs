// <copyright file="MiniGameTickets.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;

/// <summary>
/// Remembers the tickets which the players of one mini game used to enter, to give them back when the game doesn't
/// take place.
/// </summary>
internal sealed class MiniGameTickets
{
    private readonly ConcurrentDictionary<Guid, UsedTicket> _usedTickets = new();

    /// <summary>
    /// Takes one use of the ticket of a player who entered a mini game.
    /// </summary>
    /// <param name="player">The player who entered.</param>
    /// <param name="ticket">The ticket.</param>
    public static async ValueTask UseAsync(Player player, Item ticket)
    {
        if (player.SelectedCharacter is { } character && ticket.Definition is { } definition)
        {
            if (player.CurrentMiniGame is { } game)
            {
                // Who left the waiting room and entered again gets the ticket of the last time back.
                game.Tickets._usedTickets[character.Id] = new UsedTicket(ticket, definition, ticket.Level, BoundItemInheritance.FindBound([ticket]));
            }
        }

        if (ticket.Durability > 0)
        {
            ticket.Durability -= 1;
        }

        if (ticket.Durability > 0)
        {
            await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(ticket, false)).ConfigureAwait(false);
            return;
        }

        await player.DestroyInventoryItemAsync(ticket).ConfigureAwait(false);
    }

    /// <summary>
    /// Gives the player the used ticket back, once.
    /// </summary>
    /// <param name="player">The player.</param>
    public async ValueTask ReturnAsync(Player player)
    {
        if (player.SelectedCharacter is not { } character
            || player.Inventory is not { } inventory
            || !this._usedTickets.TryRemove(character.Id, out var used))
        {
            return;
        }

        if (inventory.Items.Contains(used.Ticket))
        {
            // It has more than one use, and the others are still there.
            used.Ticket.Durability += 1;
            await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(used.Ticket, false)).ConfigureAwait(false);
            return;
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = used.Definition;
        item.Level = used.Level;
        item.Durability = 1;
        BoundItemInheritance.BindResults(used.BoundSource, [item], "MiniGameTicketReturn");
        if (await inventory.AddItemAsync(item).ConfigureAwait(false))
        {
            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
        }
        else
        {
            // The bag got full meanwhile: it's saved with the inventory and gets a place at a next login.
            item.ItemSlot = (byte)InventoryConstants.EquippableSlotsCount;
            inventory.ItemStorage.Items.Add(item);
        }

        ItemTraceHelper.RecordOrigin(item, ItemOriginKinds.MiniGame, "Ticket of a game which didn't take place", player);
    }

    private sealed record UsedTicket(Item Ticket, ItemDefinition Definition, byte Level, GiftItemTag? BoundSource);
}
