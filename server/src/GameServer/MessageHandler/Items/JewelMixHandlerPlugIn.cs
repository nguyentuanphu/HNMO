// <copyright file="JewelMixHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Handler for jewel mix packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.JewelMixHandlerPlugIn_Name), Description = nameof(PlugInResources.JewelMixHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("d6067475-a910-488d-8450-9310ae394c47")]
internal class JewelMixHandlerPlugIn : IPacketHandlerPlugIn
{
    private readonly ItemStackAction _mixAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => LahapJewelMixRequest.HeaderType >= 0xC3;

    /// <inheritdoc/>
    public byte Key => LahapJewelMixRequest.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < 6)
        {
            return;
        }

        LahapJewelMixRequest message = packet;

        switch (message.Operation)
        {
            case LahapJewelMixRequest.MixType.Mix:
                if (GetStackSize(message.MixingStackSize) is { } stackSize)
                {
                    await this._mixAction.StackItemsAsync(player, (byte)message.Item, stackSize).ConfigureAwait(false);
                }

                break;
            case LahapJewelMixRequest.MixType.Unmix:
                if (packet.Length < 7)
                {
                    return;
                }

                await this._mixAction.UnstackItemsAsync(player, (byte)message.Item, message.UnmixingSourceSlot).ConfigureAwait(false);
                break;
            default:
                return;
        }
    }

    private static byte? GetStackSize(LahapJewelMixRequest.StackSize stackSize)
    {
        return stackSize switch
        {
            LahapJewelMixRequest.StackSize.Ten => 10,
            LahapJewelMixRequest.StackSize.Twenty => 20,
            LahapJewelMixRequest.StackSize.Thirty => 30,
            _ => null,
        };
    }
}