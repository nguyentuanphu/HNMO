// <copyright file="ItemMoveHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Moves an item. The packet has the item in it, whose length depends on the version of the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemMoveHandlerPlugIn_Name), Description = nameof(PlugInResources.ItemMoveHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C499C596-7711-4971-BC83-7ABD9E6B5553")]
public class ItemMoveHandlerPlugIn : ItemMoveHandlerPlugInBase, IPacketHandlerPlugIn
{
    private const int HeadLength = 5;
    private const int DefaultItemLength = 12;

    /// <inheritdoc />
    public override byte Key => ItemMoveRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => HeadLength;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        ItemMoveRequest message = packet;
        var target = HeadLength + ((player as RemotePlayer)?.ItemSerializer.NeededSpace ?? DefaultItemLength);
        if (packet.Length >= target + 2)
        {
            await this.MoveAsync(player, message.FromSlot, message.FromStorage, packet.Span[target + 1], (ItemStorageKind)packet.Span[target]).ConfigureAwait(false);
        }
    }
}
