// <copyright file="ItemRemovedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Takes an item out of the shown inventory.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemRemovedPlugIn_Name), Description = nameof(PlugInResources.ItemRemovedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("06F1B02C-32B5-4D88-8D09-719246C8EBFE")]
public class ItemRemovedPlugIn(RemotePlayer player) : IItemRemovedPlugIn
{
    /// <inheritdoc />
    public ValueTask RemoveItemAsync(byte inventorySlot) => player.Connection.SendItemRemovedAsync(inventorySlot);
}
