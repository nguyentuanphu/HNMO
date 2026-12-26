// <copyright file="JewelMixHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Puts jewels together to a bundle, or takes one apart.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.JewelMixHandlerPlugIn_Name), Description = nameof(PlugInResources.JewelMixHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D6067475-A910-488D-8450-9310AE394C47")]
public class JewelMixHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    /// <summary>Whoever puts jewels together doesn't name a slot.</summary>
    private const int LengthWithoutSlot = 6;

    private readonly ItemStackAction _action = new();

    /// <inheritdoc />
    public override byte Key => LahapJewelMixRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => LengthWithoutSlot;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        LahapJewelMixRequest message = packet;
        switch (message.Operation)
        {
            case LahapJewelMixRequest.MixType.Mix when GetStackSize(message.MixingStackSize) is { } size:
                await this._action.StackItemsAsync(player, (byte)message.Item, size).ConfigureAwait(false);
                break;
            case LahapJewelMixRequest.MixType.Unmix when packet.Length >= LahapJewelMixRequest.Length:
                await this._action.UnstackItemsAsync(player, (byte)message.Item, message.UnmixingSourceSlot).ConfigureAwait(false);
                break;
            default:
                // There is no such operation.
                break;
        }
    }

    private static byte? GetStackSize(LahapJewelMixRequest.StackSize size) => size switch
    {
        LahapJewelMixRequest.StackSize.Ten => 10,
        LahapJewelMixRequest.StackSize.Twenty => 20,
        LahapJewelMixRequest.StackSize.Thirty => 30,
        _ => null,
    };
}
