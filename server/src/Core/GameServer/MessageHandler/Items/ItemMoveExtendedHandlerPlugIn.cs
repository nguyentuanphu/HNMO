// <copyright file="ItemMoveExtendedHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Moves an item with the client which doesn't send the item itself.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemMoveExtendedHandlerPlugIn_Name), Description = nameof(PlugInResources.ItemMoveExtendedHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F68AFB2B-CEE0-420E-89F2-30694045ED46")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ItemMoveExtendedHandlerPlugIn : ItemMoveHandlerPlugInBase, IPacketHandlerPlugIn
{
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
        await this.MoveAsync(player, message.FromSlot, message.FromStorage, message.ToSlot, message.ToStorage).ConfigureAwait(false);
    }
}
