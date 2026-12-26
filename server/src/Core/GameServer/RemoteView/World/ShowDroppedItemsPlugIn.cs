// <copyright file="ShowDroppedItemsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows items on the ground.</summary>
/// <param name="player">The player who sees it.</param>
/// <remarks>Unconfirmed: each item takes only the bytes which it needs. The number of items in the packet is not limited.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowDroppedItemsPlugIn_Name), Description = nameof(PlugInResources.ShowDroppedItemsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F89308C3-5FE7-46E2-ADFC-85A56BA23233")]
public class ShowDroppedItemsPlugIn(RemotePlayer player) : IShowDroppedItemsPlugIn
{
    /// <inheritdoc />
    public async ValueTask ShowDroppedItemsAsync(IEnumerable<DroppedItem> droppedItems, bool freshDrops)
    {
        DroppedItem[] items = [.. droppedItems];
        var serialized = new byte[items.Length][];
        for (var i = 0; i < items.Length; i++)
        {
            var data = new byte[player.ItemSerializer.NeededSpace];
            serialized[i] = data[..player.ItemSerializer.SerializeItem(data, items[i].Item)];
        }

        var size = ItemsDroppedRef.GetRequiredSize(0, 0) + serialized.Sum(x => ItemsDroppedRef.DroppedItemRef.GetRequiredSize(x.Length));
        await player.Connection.SendPacketAsync(size, Write).ConfigureAwait(false);

        void Write(Span<byte> data)
        {
            _ = new ItemsDroppedRef(data) { ItemCount = (byte)items.Length };
            var rest = data[ItemsDroppedRef.GetRequiredSize(0, 0)..];
            for (var i = 0; i < items.Length; i++)
            {
                var length = ItemsDroppedRef.DroppedItemRef.GetRequiredSize(serialized[i].Length);
                var entry = new ItemsDroppedRef.DroppedItemRef(rest[..length])
                {
                    Id = items[i].Id,
                    IsFreshDrop = freshDrops,
                    PositionX = items[i].Position.X,
                    PositionY = items[i].Position.Y,
                };
                serialized[i].CopyTo(entry.ItemData);
                rest = rest[length..];
            }
        }
    }
}
