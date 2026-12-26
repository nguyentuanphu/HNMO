// <copyright file="ShowFriendInvitationResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Messenger;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows whether a friend could be invited into a chat room.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowFriendInvitationResultPlugIn_Name), Description = nameof(PlugInResources.ShowFriendInvitationResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8DF329BD-88DA-423C-8F85-173180AB8601")]
public class ShowFriendInvitationResultPlugIn(RemotePlayer player) : IShowFriendInvitationResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowFriendInvitationResultAsync(bool result, uint requestId)
        => player.Connection.SendFriendInvitationResultAsync(result, requestId);
}
