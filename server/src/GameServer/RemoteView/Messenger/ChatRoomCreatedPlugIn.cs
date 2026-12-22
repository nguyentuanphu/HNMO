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
using Microsoft.Extensions.Logging;

/// <summary>
/// The default implementation of the <see cref="IChatRoomCreatedPlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatRoomCreatedPlugIn_Name), Description = nameof(PlugInResources.ChatRoomCreatedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("a7c99cb5-94f6-42ea-b6e2-2272a9a81e12")]
public class ChatRoomCreatedPlugIn : IChatRoomCreatedPlugIn
{
    private static readonly bool IsRunningInContainer =
        bool.TryParse(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), out var runningInContainer)
        && runningInContainer;

    private readonly RemotePlayer _player;

    /// <summary>Gets or sets a test override for <see cref="AdvertisedAddressPolicy.GatewayMode"/>.</summary>
    internal Func<bool>? GatewayModeOverride { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatRoomCreatedPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public ChatRoomCreatedPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc/>
    public async ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo authenticationInfo, string friendName, bool success)
    {
        if (!success)
        {
            await this._player.Connection.SendChatRoomConnectionInfoAsync(
                string.Empty,
                0,
                0,
                friendName,
                false)
                .ConfigureAwait(false);
            return;
        }

        var hostAddress = ResolveHostAddress(
            authenticationInfo.HostAddress,
            (this._player.Connection?.LocalEndPoint as IPEndPoint)?.Address,
            (this._player.Connection?.EndPoint as IPEndPoint)?.Address,
            this.GatewayModeOverride?.Invoke() ?? AdvertisedAddressPolicy.GatewayMode,
            IsRunningInContainer);

        if (hostAddress is null)
        {
            this._player.Logger.LogWarning(
                "Refusing to send chat room info for '{FriendName}' to {RemoteEndPoint}: chat server address '{ChatServerAddress}' is non-public/unavailable in gateway mode.",
                friendName,
                this._player.Connection?.EndPoint,
                authenticationInfo.HostAddress);
            await this._player.Connection.SendChatRoomConnectionInfoAsync(
                string.Empty,
                0,
                0,
                friendName,
                false)
                .ConfigureAwait(false);
            return;
        }

        await this._player.Connection.SendChatRoomConnectionInfoAsync(
            hostAddress,
            authenticationInfo.RoomId,
            uint.Parse(authenticationInfo.AuthenticationToken, CultureInfo.InvariantCulture),
            friendName,
            success)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves the chat server address to send to a client, matching <see cref="AdvertisedAddressPolicy"/> parity
    /// while refusing to leak any non-public address (private/LAN, link-local, ULA, CGNAT, unspecified, or loopback)
    /// to a non-private, non-loopback client in gateway mode.
    /// </summary>
    internal static string? ResolveHostAddress(
        string rawHostAddress,
        IPAddress? localAddress,
        IPAddress? remoteAddress,
        bool gatewayMode,
        bool inContainer,
        Func<IPAddress, bool>? isOnSameHost = null)
    {
        if (IPAddress.TryParse(rawHostAddress, out var chatServerAddress))
        {
            var normalizedLocal = localAddress is { IsIPv4MappedToIPv6: true } ? localAddress.MapToIPv4() : localAddress;
            var isLoopbackLocal = normalizedLocal is not null && IPAddress.IsLoopback(normalizedLocal);
            var isPrivateRemote = remoteAddress is not null && AdvertisedAddressPolicy.IsPrivateNetworkAddress(remoteAddress);

            var resolvedAddress = chatServerAddress;
            var onSameHost = isOnSameHost?.Invoke(chatServerAddress) ?? chatServerAddress.IsOnSameHost();
            if (localAddress is not null
                && AdvertisedAddressPolicy.SelectEchoAddress(
                    onSameHost,
                    chatServerAddress,
                    localAddress,
                    remoteAddress,
                    gatewayMode,
                    inContainer) is { } echoAddress)
            {
                resolvedAddress = echoAddress;
            }

            if (gatewayMode && !isLoopbackLocal && !isPrivateRemote && AdvertisedAddressPolicy.IsNonPublicAddress(resolvedAddress))
            {
                return null;
            }

            return ReferenceEquals(resolvedAddress, chatServerAddress) ? rawHostAddress : resolvedAddress.ToString();
        }

        return rawHostAddress;
    }
}