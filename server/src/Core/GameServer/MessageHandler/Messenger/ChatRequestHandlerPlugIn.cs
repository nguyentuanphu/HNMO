// <copyright file="ChatRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Opens a chat with a friend.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.ChatRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("ACF9263F-BA71-4D84-B8F8-84E494EB4462")]
public class ChatRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly ChatRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => ChatRoomCreateRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => ChatRoomCreateRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.RequestChatAsync(player, ((ChatRoomCreateRequest)packet).FriendName);
}
