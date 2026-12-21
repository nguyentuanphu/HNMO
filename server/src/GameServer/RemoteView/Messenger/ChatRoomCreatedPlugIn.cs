// <copyright file="ChatRoomCreatedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Messenger;

using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using HNMO.GameLogic.Views.Messenger;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.PlugIns;

/// <summary>
/// The default implementation of the <see cref="IChatRoomCreatedPlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatRoomCreatedPlugIn_Name), Description = nameof(PlugInResources.ChatRoomCreatedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("a7c99cb5-94f6-42ea-b6e2-2272a9a81e12")]
public class ChatRoomCreatedPlugIn : IChatRoomCreatedPlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatRoomCreatedPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public ChatRoomCreatedPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc/>
    public async ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo authenticationInfo, string friendName, bool success)
    {
        var hostAddress = authenticationInfo.HostAddress;
        if (IPAddress.TryParse(authenticationInfo.HostAddress, out var chatServerAddress)
            && this._player.Connection?.LocalEndPoint is IPEndPoint localEndPoint
            && AdvertisedAddressPolicy.SelectEchoAddress(
                chatServerAddress.IsOnSameHost(),
                chatServerAddress,
                localEndPoint.Address,
                (this._player.Connection.EndPoint as IPEndPoint)?.Address,
                AdvertisedAddressPolicy.GatewayMode,
                inContainer: false) is { } echoAddress)
        {
            hostAddress = echoAddress.ToString();
        }

        await this._player.Connection.SendChatRoomConnectionInfoAsync(
            hostAddress,
            authenticationInfo.RoomId,
            uint.Parse(authenticationInfo.AuthenticationToken, CultureInfo.InvariantCulture),
            friendName,
            success)
            .ConfigureAwait(false);
    }
}