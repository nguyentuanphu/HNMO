// <copyright file="FriendStateUpdatePlugIn.cs" company="HNMO">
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
/// Shows on which server a friend plays.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.FriendStateUpdatePlugIn_Name), Description = nameof(PlugInResources.FriendStateUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1ED98D6A-7917-4209-BD03-E8A966B99688")]
public class FriendStateUpdatePlugIn(RemotePlayer player) : IFriendStateUpdatePlugIn
{
    /// <inheritdoc />
    public ValueTask FriendStateUpdateAsync(string friend, int serverId)
        => player.Connection.SendFriendOnlineStateUpdateAsync(friend, (byte)serverId);
}
