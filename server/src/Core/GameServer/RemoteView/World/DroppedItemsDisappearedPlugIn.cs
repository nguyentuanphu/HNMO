// <copyright file="DroppedItemsDisappearedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Removes items and money from the ground.</summary>
/// <param name="player">The player who sees it.</param>
/// <remarks>The number of items in the packet is not limited.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.DroppedItemsDisappearedPlugIn_Name), Description = nameof(PlugInResources.DroppedItemsDisappearedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("ECD14E95-33BE-44F7-BB9B-1429A57A7A94")]
public class DroppedItemsDisappearedPlugIn(RemotePlayer player) : IDroppedItemsDisappearedPlugIn
{
    /// <inheritdoc />
    public ValueTask DroppedItemsDisappearedAsync(IEnumerable<ushort> disappearedItemIds)
    {
        ushort[] ids = [.. disappearedItemIds];
        return player.Connection.SendPacketAsync(ItemDropRemovedRef.GetRequiredSize(ids.Length), data =>
        {
            var packet = new ItemDropRemovedRef(data) { ItemCount = (byte)ids.Length };
            for (var i = 0; i < ids.Length; i++)
            {
                var entry = packet[i];
                entry.Id = ids[i];
            }
        });
    }
}
