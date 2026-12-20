// <copyright file="ServerListHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer.PacketHandler;

using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging;
using IConnectServer = HNMO.ConnectServer.IConnectServer;

/// <summary>
/// Handles the requests of server data.
/// </summary>
internal class ServerListHandler : IPacketHandler<Client>
{
    private readonly ILogger<ServerListHandler> _logger;
    private readonly IConnectServerSettings _connectServerSettings;
    private readonly PreAuthIpGate? _preAuthIpGate;
    private readonly IDictionary<byte, IPacketHandler<Client>> _packetHandlers = new Dictionary<byte, IPacketHandler<Client>>();

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerListHandler" /> class.
    /// </summary>
    /// <param name="connectServer">The connect server.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="preAuthIpGate">Optional pre-auth IP gate for malformed packet strikes.</param>
    public ServerListHandler(IConnectServer connectServer, ILoggerFactory loggerFactory, PreAuthIpGate? preAuthIpGate = null)
    {
        this._logger = loggerFactory.CreateLogger<ServerListHandler>();
        this._connectServerSettings = connectServer.Settings;
        this._preAuthIpGate = preAuthIpGate;
        this._packetHandlers.Add(0x03, new ServerInfoRequestHandler(connectServer, loggerFactory.CreateLogger<ServerInfoRequestHandler>(), preAuthIpGate));
        this._packetHandlers.Add(0x06, new ServerListRequestHandler(connectServer, loggerFactory.CreateLogger<ServerListRequestHandler>()));

        // old protocol:
        this._packetHandlers.Add(0x02, new ServerListRequestHandler(connectServer, loggerFactory.CreateLogger<ServerListRequestHandler>()));
    }

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Client client, Memory<byte> packet)
    {
        if (packet.Length < 4)
        {
            this._preAuthIpGate?.RecordMalformedPacket(client.Connection, client.Connection.EndPoint);
            await client.Connection.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        var packetSubType = packet.Span[3];
        if (this._packetHandlers.TryGetValue(packetSubType, out var packetHandler))
        {
            await packetHandler.HandlePacketAsync(client, packet).ConfigureAwait(false);
        }
        else if (this._connectServerSettings.DisconnectOnUnknownPacket)
        {
            this._preAuthIpGate?.RecordMalformedPacket(client.Connection, client.Connection.EndPoint);
            this._logger.LogInformation("Client {Address}:{Port} will be disconnected because it sent an unknown F4 sub-packet (len={Length}, sub=0x{SubCode:X2}).", client.Address, client.Port, packet.Length, packetSubType);
            await client.Connection.DisconnectAsync().ConfigureAwait(false);
        }
        else
        {
            // do nothing
        }
    }
}