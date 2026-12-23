// <copyright file="ItemMoveExtendedHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameServer.RemoteView.Inventory;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Moves an item with the client which doesn't send the item itself.</summary>
[PlugIn]
[Guid("F68AFB2B-CEE0-420E-89F2-30694045ED46")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ItemMoveExtendedHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly MoveItemAction _action = new();

    /// <inheritdoc />
    public override byte Key => ItemMoveRequestExtended.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => ItemMoveRequestExtended.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        ItemMoveRequestExtended message = packet;
        if (message.FromStorage.Convert() is { } from && message.ToStorage.Convert() is { } to)
        {
            await this._action.MoveItemAsync(player, message.FromSlot, from, message.ToSlot, to).ConfigureAwait(false);
        }
    }
}
