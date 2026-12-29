// <copyright file="TicketStackedPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Makes a ticket for an event of a complete stack of its parts.</summary>
/// <param name="part">The part.</param>
/// <param name="ticket">The ticket, which gets the level of the parts.</param>
/// <remarks>Unconfirmed: a client only sees it at once in the inventory; and nothing happens if the realm doesn't have the ticket.</remarks>
public abstract class TicketStackedPlugInBase((byte Group, short Number) part, (byte Group, short Number) ticket) : IItemStackedPlugIn
{
    /// <inheritdoc />
    public ValueTask ItemStackedAsync(Player player, Item source, Item target)
    {
        if (target.Definition is not { } definition
            || (definition.Group, definition.Number) != part
            || target.Durability < target.MaximumStackSize()
            || player.GameContext.Configuration.Items.FirstOrDefault(x => x.IsActive && (x.Group, x.Number) == ticket) is not { } result)
        {
            return default;
        }

        (target.Definition, target.Durability) = (result, 1);
        if (player.Inventory?.GetItem(target.ItemSlot) == target)
        {
            player.Show<IItemUpgradedPlugIn>(x => x.ItemUpgradedAsync(target));
            ItemExpirySender.QueueItemExpiry(player, target);
        }

        return default;
    }
}
