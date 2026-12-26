// <copyright file="ChatMessageHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles messages which more than one player gets, and commands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatMessageHandlerPlugIn_Name), Description = nameof(PlugInResources.ChatMessageHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("EDECCEC6-9DC7-499F-8658-EAF94498BDEE")]
public class ChatMessageHandlerPlugIn : ChatMessageBaseHandlerPlugIn, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => PublicChatMessage.Code;

    /// <inheritdoc />
    protected override int MinimumLength => PublicChatMessage.GetRequiredSize(0) - 1;

    /// <inheritdoc />
    protected override bool IsWhisper => false;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        PublicChatMessage message = packet;
        return this.WriteAsync(player, message.Character, message.Message);
    }
}
