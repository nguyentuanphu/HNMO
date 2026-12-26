// <copyright file="ConsumeItemHandlerPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Uses an item with an old client, which has no fruits.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ConsumeItemHandlerPlugIn075_Name), Description = nameof(PlugInResources.ConsumeItemHandlerPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("04F05526-C88A-4E3A-A872-B9103524AD38")]
public class ConsumeItemHandlerPlugIn075 : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly ItemConsumeAction _action = new();

    /// <inheritdoc />
    public override byte Key => ConsumeItemRequest075.Code;

    /// <inheritdoc />
    protected override int MinimumLength => ConsumeItemRequest075.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        ConsumeItemRequest075 message = packet;
        return this._action.HandleConsumeRequestAsync(player, message.ItemSlot, message.TargetSlot, FruitUsage.Undefined);
    }
}
