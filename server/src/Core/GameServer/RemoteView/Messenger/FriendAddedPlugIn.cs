// <copyright file="FriendAddedPlugIn.cs" company="HNMO">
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
/// Adds a friend to the list.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.FriendAddedPlugIn_Name), Description = nameof(PlugInResources.FriendAddedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7EDBA5ED-EEC5-4AA7-B302-418444868841")]
public class FriendAddedPlugIn(RemotePlayer player) : IFriendAddedPlugIn
{
    /// <inheritdoc />
    public ValueTask FriendAddedAsync(string friendName)
        => player.Connection.SendFriendAddedAsync(friendName);
}
