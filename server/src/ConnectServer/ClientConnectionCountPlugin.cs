// <copyright file="ClientConnectionCountPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using System.Net;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging;

/// <summary>
/// The client connection count plugin.
/// </summary>
internal class ClientConnectionCountPlugin : IAfterSocketAcceptPlugin
{
    private readonly ILogger<ClientConnectionCountPlugin> _logger;
    private readonly ClientConnectionCounter _clientCounter;
    private readonly IConnectServerSettings _connectServerSettings;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientConnectionCountPlugin" /> class.
    /// </summary>
    /// <param name="connectServerSettings">The settings.</param>
    /// <param name="logger">The logger.</param>
    public ClientConnectionCountPlugin(IConnectServerSettings connectServerSettings, ILogger<ClientConnectionCountPlugin> logger)
    {
        this._connectServerSettings = connectServerSettings;
        this._logger = logger;
        this._clientCounter = new ClientConnectionCounter();
    }

    /// <inheritdoc/>
    public bool OnAfterSocketAccept(ClientAcceptingEventArgs admission)
    {
        var socket = admission.AcceptingSocket;
        var ipAddress = (admission.RemoteEndPoint as IPEndPoint)?.Address ?? (socket.RemoteEndPoint as IPEndPoint)?.Address;
        if (ipAddress is null)
        {
            // should never happen - but who knows. In this case, we allow the connection.
            this._logger.LogDebug($"Non-IPEndPoint connected: {admission.RemoteEndPoint ?? socket.RemoteEndPoint}.");
            return true;
        }

        if (this._connectServerSettings.CheckMaxConnectionsPerAddress
            && this._clientCounter.GetConnectionCount(ipAddress) >= this._connectServerSettings.MaxConnectionsPerAddress)
        {
            this._logger.LogWarning("Maximum Connections per IP reached: {0}, Connection refused.", ipAddress);
            return false;
        }

        // The slot belongs to the resolved endpoint address (including the relayed address after PROXY header parsing),
        // and is given back by the listener exactly once, on whichever path the socket is dropped or disconnected.
        this._clientCounter.AddConnection(ipAddress);
        admission.RegisterCleanup(() => this._clientCounter.RemoveConnection(ipAddress));
        return true;
    }

    /// <summary>
    /// Gets the number of connections which are counted for the address.
    /// </summary>
    /// <param name="address">The raw address of the sockets.</param>
    /// <returns>The count.</returns>
    internal int GetConnectionCount(IPAddress address) => this._clientCounter.GetConnectionCount(address);
}