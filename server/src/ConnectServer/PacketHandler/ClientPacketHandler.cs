// <copyright file="ClientPacketHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer.PacketHandler;

using System.Net.Sockets;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging;
using IConnectServer = HNMO.ConnectServer.IConnectServer;

/// <summary>
/// The handler of packets coming from the client.
/// </summary>
internal class ClientPacketHandler : IPacketHandler<Client>
{
    private readonly ILogger<ClientPacketHandler> _logger;

    private readonly IDictionary<byte, IPacketHandler<Client>> _packetHandlers = new Dictionary<byte, IPacketHandler<Client>>();

    private readonly IConnectServerSettings _connectServerSettings;

    private readonly PreAuthIpGate? _preAuthIpGate;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientPacketHandler" /> class.
    /// </summary>
    /// <param name="connectServer">The connect server.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="preAuthIpGate">Optional pre-auth IP gate for malformed packet strikes.</param>
    public ClientPacketHandler(IConnectServer connectServer, ILoggerFactory loggerFactory, PreAuthIpGate? preAuthIpGate = null)
    {
        this._logger = loggerFactory.CreateLogger<ClientPacketHandler>();
        this._connectServerSettings = connectServer.Settings;
        this._preAuthIpGate = preAuthIpGate;

        // TODO: Is 0x05 correct? PatchCheckRequest has Code 0x02
        this._packetHandlers.Add(0x05, new FtpRequestHandler(connectServer.Settings, loggerFactory.CreateLogger<FtpRequestHandler>(), preAuthIpGate));
        this._packetHandlers.Add(0xF4, new ServerListHandler(connectServer, loggerFactory, preAuthIpGate));
    }

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Client client, Memory<byte> packet)
    {
        try
        {
            if (packet.Length > this._connectServerSettings.MaximumReceiveSize || packet.Length < 4)
            {
                await this.DisconnectClientUnknownPacketAsync(client, packet).ConfigureAwait(false);
                return;
            }

            var packetType = packet.Span[2];
            if (this._packetHandlers.TryGetValue(packetType, out var packetHandler))
            {
                await packetHandler.HandlePacketAsync(client, packet).ConfigureAwait(false);
            }
            else if (this._connectServerSettings.DisconnectOnUnknownPacket)
            {
                await this.DisconnectClientUnknownPacketAsync(client, packet).ConfigureAwait(false);
            }
            else
            {
                // do nothing.
            }
        }
        catch (SocketException ex)
        {
            if (this._logger.IsEnabled(LogLevel.Debug))
            {
                this._logger.LogDebug(ex, "SocketException occured in Client.ReceivePacket, Client Address: {Address}:{Port}, Packet: [{Metadata}]", client.Address, client.Port, FormatPacketMetadata(packet.Span));
            }
        }
        catch (Exception ex)
        {
            this._preAuthIpGate?.RecordMalformedPacket(client.Connection, client.Connection.EndPoint);
            this._logger.LogWarning(ex, "Exception occured in Client.ReceivePacket, Client Address: {Address}:{Port}, Packet: [{Metadata}]", client.Address, client.Port, FormatPacketMetadata(packet.Span));
            await client.Connection.DisconnectAsync().ConfigureAwait(false);
        }
    }

    private static string FormatPacketMetadata(ReadOnlySpan<byte> packet)
    {
        var header = packet.Length > 0 ? packet[0] : (byte)0;
        var code = packet.Length > 2 ? packet[2] : (byte)0;
        var subCode = packet.Length > 3 ? packet[3] : (byte)0;
        return $"len={packet.Length}, header=0x{header:X2}, code=0x{code:X2}, sub=0x{subCode:X2}";
    }

    private async ValueTask DisconnectClientUnknownPacketAsync(Client client, Memory<byte> packet)
    {
        this._preAuthIpGate?.RecordMalformedPacket(client.Connection, client.Connection.EndPoint);
        this._logger.LogInformation("Client {Address}:{Port} will be disconnected because it sent an unknown packet ({Metadata}).", client.Address, client.Port, FormatPacketMetadata(packet.Span));
        await client.Connection.DisconnectAsync().ConfigureAwait(false);
    }
}