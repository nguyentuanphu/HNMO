// <copyright file="ServerInfoRequestHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer.PacketHandler;

using System.Net;
using HNMO.Network;
using HNMO.Network.Packets.ConnectServer;
using Microsoft.Extensions.Logging;

/// <summary>
/// Handles the server info request of a client, which means the client wants to know the connect data of the server it just clicked on.
/// </summary>
internal class ServerInfoRequestHandler : IPacketHandler<Client>
{
    private static readonly bool IsRunningInContainer =
        bool.TryParse(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), out var runningInContainer)
        && runningInContainer;

    private readonly IConnectServer _connectServer;
    private readonly ILogger<ServerInfoRequestHandler> _logger;
    private readonly PreAuthIpGate? _preAuthIpGate;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerInfoRequestHandler" /> class.
    /// </summary>
    /// <param name="connectServer">The connect server.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="preAuthIpGate">Optional pre-auth IP gate for malformed packet strikes.</param>
    public ServerInfoRequestHandler(IConnectServer connectServer, ILogger<ServerInfoRequestHandler> logger, PreAuthIpGate? preAuthIpGate = null)
    {
        this._connectServer = connectServer;
        this._logger = logger;
        this._preAuthIpGate = preAuthIpGate;
    }

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Client client, Memory<byte> packet)
    {
        if (!TryGetServerId(packet.Span, out var serverId))
        {
            client.ServerInfoRequestCount++;
            this._preAuthIpGate?.RecordMalformedPacket(client.Connection, client.Connection.EndPoint);
            var code = packet.Length > 2 ? packet.Span[2] : (byte)0;
            var subCode = packet.Length > 3 ? packet.Span[3] : (byte)0;
            this._logger.LogDebug(
                "Client {Address}:{Port} sent invalid server info request (len={Length}, code=0x{Code:X2}, sub=0x{SubCode:X2}).",
                client.Address,
                client.Port,
                packet.Length,
                code,
                subCode);
            await client.Connection.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        this._logger.LogDebug("Client {0}:{1} requested Connection Info of ServerId {2}", client.Address, client.Port, serverId);
        if (client.ServerInfoRequestCount >= this._connectServer.Settings.MaxIpRequests)
        {
            this._logger.LogDebug($"Client {client.Address}:{client.Port} reached max ip requests.");
            await client.Connection.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        // First we look, if we can just use the IP address which the client connected to.
        // If the game server is running on the same ip as the connect server, we can use that.
        // This way, we can be sure, that the client can connect to it, too. In gateway mode (the public address
        // is on a router or cloud NAT), clients on this computer or a private network get it as well.
        var localIpEndPoint = client.Connection.LocalEndPoint as IPEndPoint;
        var remoteIpEndPoint = client.Connection.EndPoint as IPEndPoint;
        var serverItem = this._connectServer.ServerList.GetItem(serverId);
        var echoAddress = AdvertisedAddressPolicy.SelectEchoAddress(
            serverItem?.EndPoint.Address,
            localIpEndPoint?.Address,
            remoteIpEndPoint?.Address,
            AdvertisedAddressPolicy.GatewayMode,
            IsRunningInContainer);

        // Only if we can't use the cached data.
        if (serverItem is not null && echoAddress is not null)
        {
            int WritePacket()
            {
                var data = client.Connection.Output.GetSpan(ConnectionInfoRef.Length)[..ConnectionInfoRef.Length];
                _ = new ConnectionInfoRef(data)
                {
                    IpAddress = echoAddress.ToString(),
                    Port = (ushort)serverItem.EndPoint.Port,
                };
                return data.Length;
            }

            await client.Connection.SendAsync(WritePacket).ConfigureAwait(false);
        }
        else if (this._connectServer.ConnectInfos.TryGetValue(serverId, out var connectInfo))
        {
            // more optimal way, because the serialized data was cached.
            int WritePacket()
            {
                var span = client.Connection.Output.GetSpan(connectInfo.Length)[..connectInfo.Length];
                connectInfo.CopyTo(span);
                return span.Length;
            }

            await client.Connection.SendAsync(WritePacket).ConfigureAwait(false);
        }
        else
        {
            this._logger.LogDebug($"Client {client.Address}:{client.Port}: Connection Info not found, sending Server List instead.");
            int WritePacket()
            {
                var serverList = this._connectServer.ServerList.Serialize();
                var span = client.Connection.Output.GetSpan(serverList.Length)[..serverList.Length];
                serverList.CopyTo(span);
                return span.Length;
            }

            await client.Connection.SendAsync(WritePacket).ConfigureAwait(false);
        }

        await client.SendHelloAsync().ConfigureAwait(false);
        client.ServerInfoRequestCount++;
    }

    private static bool TryGetServerId(Span<byte> packet, out ushort serverId)
    {
        if (packet.Length == ConnectionInfoRequestRef.Length)
        {
            ConnectionInfoRequestRef data = packet;
            serverId = data.ServerId;
            return true;
        }

        if (packet.Length == ConnectionInfoRequest075Ref.Length)
        {
            ConnectionInfoRequest075Ref data = packet;
            serverId = data.ServerId;
            return true;
        }

        serverId = 0;
        return false;
    }
}