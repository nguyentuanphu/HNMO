// <copyright file="DropItemHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Drops an item.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DropItemHandlerPlugIn_Name), Description = nameof(PlugInResources.DropItemHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B79BC453-74A0-4EEA-8BC3-014D737AAA88")]
public class DropItemHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly DropItemAction _action = new();

    /// <inheritdoc />
    public override byte Key => DropItemRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => DropItemRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        DropItemRequest message = packet;
        return this._action.DropItemAsync(player, message.ItemSlot, new(message.TargetX, message.TargetY));
    }
}
