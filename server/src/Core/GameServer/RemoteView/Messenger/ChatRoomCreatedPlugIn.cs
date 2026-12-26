// <copyright file="ChatRoomCreatedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Messenger;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Tells the client how it comes into a chat room.
/// </summary>
/// <remarks>Unconfirmed: a token which is no number counts as a failure.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatRoomCreatedPlugIn_Name), Description = nameof(PlugInResources.ChatRoomCreatedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A7C99CB5-94F6-42EA-B6E2-2272A9A81E12")]
public class ChatRoomCreatedPlugIn(RemotePlayer player) : IChatRoomCreatedPlugIn
{
    /// <inheritdoc />
    public ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo authenticationInfo, string friendName, bool success)
    {
        if (success
            && uint.TryParse(authenticationInfo.AuthenticationToken, NumberStyles.None, CultureInfo.InvariantCulture, out var token)
            && this.GetHost(authenticationInfo.HostAddress) is { } host)
        {
            return player.Connection.SendChatRoomConnectionInfoAsync(host, authenticationInfo.RoomId, token, friendName, true);
        }

        return player.Connection.SendChatRoomConnectionInfoAsync(string.Empty, 0, 0, friendName, false);
    }

    private string? GetHost(string host)
    {
        _ = IPAddress.TryParse(host, out var registered);
        var remote = (player.Connection?.EndPoint as IPEndPoint)?.Address;
        var echo = AdvertisedAddressPolicy.SelectEchoAddress(registered, (player.Connection?.LocalEndPoint as IPEndPoint)?.Address, remote);
        return ChatServerAddress.Select(host, echo, remote, AdvertisedAddressPolicy.GatewayMode);
    }
}
