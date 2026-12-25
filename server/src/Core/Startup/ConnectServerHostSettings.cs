// <copyright file="ConnectServerHostSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.GameServer;
using HNMO.Interfaces;

/// <summary>The stored settings of a connect server, with what the host decides.</summary>
/// <param name="stored">The stored settings.</param>
/// <param name="host">The settings of the host.</param>
internal sealed class ConnectServerHostSettings(IConnectServerSettings stored, IServerHostSettings host) : IConnectServerSettings
{
    /// <inheritdoc />
    public Guid ConfigurationId => stored.ConfigurationId;

    /// <inheritdoc />
    public byte ServerId => stored.ServerId;

    /// <inheritdoc />
    public string Description => stored.Description;

    /// <inheritdoc />
    public bool DisconnectOnUnknownPacket => stored.DisconnectOnUnknownPacket;

    /// <inheritdoc />
    public byte MaximumReceiveSize => stored.MaximumReceiveSize;

    /// <inheritdoc />
    public int ClientListenerPort { get; } = ConnectServerContainer.ResolveClientListenerPort(stored.ClientListenerPort, host.ConnectServerPort, host.PortOffset);

    /// <inheritdoc />
    public IGameClientVersion Client => stored.Client;

    /// <inheritdoc />
    public TimeSpan Timeout { get; } = LimitTimeout(stored.Timeout, host.ConnectionIdleTimeout);

    /// <inheritdoc />
    public byte[] CurrentPatchVersion => stored.CurrentPatchVersion;

    /// <inheritdoc />
    public string PatchAddress => stored.PatchAddress;

    /// <inheritdoc />
    public int MaxConnectionsPerAddress => stored.MaxConnectionsPerAddress;

    /// <inheritdoc />
    public bool CheckMaxConnectionsPerAddress => stored.CheckMaxConnectionsPerAddress;

    /// <inheritdoc />
    public int MaxConnections { get; } = host.PlayerLimit is > 0 and var limit ? Math.Min(limit, stored.MaxConnections) : stored.MaxConnections;

    /// <inheritdoc />
    public int ListenerBacklog => stored.ListenerBacklog;

    /// <inheritdoc />
    public int MaxFtpRequests => stored.MaxFtpRequests;

    /// <inheritdoc />
    public int MaxIpRequests => stored.MaxIpRequests;

    /// <inheritdoc />
    public int MaxServerListRequests => stored.MaxServerListRequests;

    /// <summary>The host only shortens the time, or sets it if there's none.</summary>
    private static TimeSpan LimitTimeout(TimeSpan stored, TimeSpan? host)
    {
        var limit = host >= DefaultTcpGameServerListener.MinimumIdleTimeout ? host.Value : DefaultTcpGameServerListener.DefaultIdleTimeout;
        return stored == TimeSpan.Zero || stored > limit ? limit : stored;
    }
}
