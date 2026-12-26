// <copyright file="ChatRoomInvitationRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Messenger;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Invites a friend to a chat.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatRoomInvitationRequestPlugIn_Name), Description = nameof(PlugInResources.ChatRoomInvitationRequestPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("FC779867-7D2D-4409-83B4-B6616BB9234E")]
public class ChatRoomInvitationRequestPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly ChatRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => ChatRoomInvitationRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => ChatRoomInvitationRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        ChatRoomInvitationRequest message = packet;
        return this._action.InviteFriendToChatAsync(player, message.FriendName, message.RoomId, message.RequestId);
    }
}
