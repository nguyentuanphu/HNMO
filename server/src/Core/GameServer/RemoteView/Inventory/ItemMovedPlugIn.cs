// <copyright file="ItemMovedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows where an item is now.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemMovedPlugIn_Name), Description = nameof(PlugInResources.ItemMovedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5C4C20FE-763D-42B6-BDFA-2EC943B191BC")]
public class ItemMovedPlugIn(RemotePlayer player) : IItemMovedPlugIn
{
    /// <inheritdoc />
    public ValueTask ItemMovedAsync(Item item, byte toSlot, Storages storage)
    {
        var data = player.ItemSerializer.GetData(item);
        return player.Connection.SendPacketAsync(ItemMovedRef.GetRequiredSize(data.Length), packet => data.Span.CopyTo(new ItemMovedRef(packet) { TargetStorageType = storage.Convert(), TargetSlot = toSlot }.ItemData));
    }
}
