// <copyright file="ItemDurabilityChangedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the durability of an item, which is also the number of pieces.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemDurabilityChangedPlugIn_Name), Description = nameof(PlugInResources.ItemDurabilityChangedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F121286F-2E43-4A66-8F34-5DBE69304E1E")]
public class ItemDurabilityChangedPlugIn(RemotePlayer player) : IItemDurabilityChangedPlugIn
{
    /// <inheritdoc />
    public ValueTask ItemDurabilityChangedAsync(Item item, bool causedByConsumption)
        => player.Connection.SendItemDurabilityChangedAsync(item.ItemSlot, item.Durability(), causedByConsumption);
}
