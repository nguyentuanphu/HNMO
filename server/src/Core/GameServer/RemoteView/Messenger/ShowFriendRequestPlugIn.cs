// <copyright file="ShowFriendRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Messenger;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Messenger;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows who wants to be a friend.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("EFB8B51B-181A-4A7D-B5A4-34C0DBD41748")]
public class ShowFriendRequestPlugIn(RemotePlayer player) : IShowFriendRequestPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowFriendRequestAsync(string requester)
        => player.Connection.SendFriendRequestAsync(requester);
}
