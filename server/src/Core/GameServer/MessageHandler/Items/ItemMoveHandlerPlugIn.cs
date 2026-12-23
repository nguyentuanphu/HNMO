// <copyright file="ItemMoveHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.Inventory;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Moves an item. The packet has the item in it, whose length depends on the version of the client.</summary>
[PlugIn]
[Guid("C499C596-7711-4971-BC83-7ABD9E6B5553")]
public class ItemMoveHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private const int HeadLength = 5;
    private const int DefaultItemLength = 12;

    private readonly MoveItemAction _action = new();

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
        var target = packet[(HeadLength + ((player as RemotePlayer)?.ItemSerializer.NeededSpace ?? DefaultItemLength))..];
        if (target.Length >= 2 && message.FromStorage.Convert() is { } from && ((ItemStorageKind)target.Span[0]).Convert() is { } to)
        {
            await this._action.MoveItemAsync(player, message.FromSlot, from, target.Span[1], to).ConfigureAwait(false);
        }
    }
}
