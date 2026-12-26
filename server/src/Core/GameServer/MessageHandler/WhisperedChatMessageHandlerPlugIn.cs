// <copyright file="WhisperedChatMessageHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles messages for one player.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.WhisperedChatMessageHandlerPlugIn_Name), Description = nameof(PlugInResources.WhisperedChatMessageHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A81C652C-4DAE-477F-A7D0-328924B8A3FC")]
public class WhisperedChatMessageHandlerPlugIn : ChatMessageBaseHandlerPlugIn, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => WhisperMessage.Code;

    /// <inheritdoc />
    protected override int MinimumLength => WhisperMessage.GetRequiredSize(0) - 1;

    /// <inheritdoc />
    protected override bool IsWhisper => true;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        WhisperMessage message = packet;
        return this.WriteAsync(player, message.ReceiverName, message.Message);
    }
}
