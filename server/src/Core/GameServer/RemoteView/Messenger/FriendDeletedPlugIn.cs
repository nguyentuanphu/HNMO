// <copyright file="FriendDeletedPlugIn.cs" company="HNMO">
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
/// Takes a friend out of the list.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.FriendDeletedPlugIn_Name), Description = nameof(PlugInResources.FriendDeletedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3F6F86EC-FFE8-4FA7-82C3-4A743FAB7157")]
public class FriendDeletedPlugIn(RemotePlayer player) : IFriendDeletedPlugIn
{
    /// <inheritdoc />
    public ValueTask FriendDeletedAsync(string deletedFriend)
        => player.Connection.SendFriendDeletedAsync(deletedFriend);
}
