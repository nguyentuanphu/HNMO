// <copyright file="FriendAddResponseHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Answers somebody who wants to be a friend.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.FriendAddResponseHandlerPlugIn_Name), Description = nameof(PlugInResources.FriendAddResponseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("171B8F75-3927-4325-B694-54130365E4A2")]
public class FriendAddResponseHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly AddResponseAction _action = new();

    /// <inheritdoc />
    public override byte Key => FriendAddResponse.Code;

    /// <inheritdoc />
    protected override int MinimumLength => FriendAddResponse.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        FriendAddResponse message = packet;
        return this._action.ProceedResponseAsync(player, message.FriendRequesterName, message.Accepted);
    }
}
