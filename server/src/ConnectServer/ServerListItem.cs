// <copyright file="ServerListItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using System.Net;
using HNMO.Network.Packets.ConnectServer;

/// <summary>
/// A list item of an available server.
/// </summary>
internal class ServerListItem : IGameServerEntry
{
    private readonly ServerList _owner;

    private volatile byte[] _connectInfo;
    private byte _serverLoadPercentage;
    private int _currentConnections;
    private int _maximumConnections;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerListItem"/> class.
    /// </summary>
    /// <param name="owner">The owner.</param>
    public ServerListItem(ServerList owner)
    {
        this.LoadIndex = -1;
        this._owner = owner;
        this._connectInfo = new byte[] { 0xC1, 0x16, 0xF4, 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
    }

    /// <summary>
    /// Gets or sets the index of the server in the load (usage rate) array.
    /// </summary>
    /// <value>
    /// The index of the server in the load (usage rate) array.
    /// </value>
    public int LoadIndex { get; set; }

    /// <summary>
    /// Gets or sets the server identifier.
    /// </summary>
    /// <value>
    /// The server identifier.
    /// </value>
    public ushort ServerId { get; set; }

    /// <summary>
    /// Gets the server load (usage rate).
    /// </summary>
    public byte ServerLoadPercentage
    {
        get => this._serverLoadPercentage;

        private set
        {
            this._serverLoadPercentage = value;
            var cache = this._owner.Cache;
            if (cache != null && this.LoadIndex >= 0 && this.LoadIndex < cache.Length)
            {
                cache[this.LoadIndex] = value;
            }
        }
    }

    /// <summary>
    /// Gets the connect information packet bytes (swapped atomically on endpoint updates).
    /// </summary>
    public byte[] ConnectInfo => this._connectInfo;

    /// <summary>
    /// Gets or sets the ip end point atomically without mutating an in-flight <see cref="ConnectInfo"/> buffer.
    /// </summary>
    public IPEndPoint EndPoint
    {
        get
        {
            ConnectionInfoRef connectInfo = this._connectInfo.AsSpan();
            return new IPEndPoint(IPAddress.Parse(connectInfo.IpAddress), connectInfo.Port);
        }

        set
        {
            var next = new byte[] { 0xC1, 0x16, 0xF4, 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            ConnectionInfo connectInfo = new ConnectionInfo(next);
            connectInfo.IpAddress = value.Address.ToString();
            connectInfo.Port = (ushort)value.Port;
            this._connectInfo = next;
        }
    }

    /// <summary>
    /// Gets or sets the maximum connection count.
    /// </summary>
    public int MaximumConnections
    {
        get => this._maximumConnections;
        set
        {
            this._maximumConnections = value;
            this.UpdateServerLoad();
        }
    }

    private int _humanConnections;

    /// <summary>
    /// Gets or sets the current connection count.
    /// </summary>
    public int CurrentConnections
    {
        get => this._currentConnections;
        set
        {
            this._currentConnections = value;
            this._humanConnections = value;
            this.UpdateServerLoad();
        }
    }

    /// <summary>
    /// Gets the effective maximum connection capacity capped by the licensed player limit when configured.
    /// </summary>
    internal int EffectiveMaximumConnections
    {
        get
        {
            if (this._maximumConnections <= 0)
            {
                return 0;
            }

            var cap = this._owner.EffectiveMaximumConnectionsProvider?.Invoke();
            return cap is > 0 ? Math.Min(this._maximumConnections, cap.Value) : this._maximumConnections;
        }
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        return $"ServerId={this.ServerId}, ServerLoadPercentage={this.ServerLoadPercentage}";
    }

    /// <summary>
    /// Updates both total and human connection counts before recomputing <see cref="ServerLoadPercentage"/>.
    /// </summary>
    internal void UpdateConnections(int currentConnections, int humanConnections)
    {
        this._currentConnections = currentConnections;
        this._humanConnections = humanConnections;
        this.UpdateServerLoad();
    }

    /// <summary>
    /// Recomputes <see cref="ServerLoadPercentage"/> from <see cref="CurrentConnections"/> and <see cref="EffectiveMaximumConnections"/>.
    /// </summary>
    internal void UpdateServerLoad()
    {
        var effectiveMaximum = this.EffectiveMaximumConnections;
        if (effectiveMaximum <= 0)
        {
            this.ServerLoadPercentage = 0;
            return;
        }

        var load = (byte)Math.Clamp(this._currentConnections * 100f / effectiveMaximum, 0f, 100f);
        if (load >= 100 && this._humanConnections < effectiveMaximum)
        {
            load = 99;
        }

        this.ServerLoadPercentage = load;
    }
}
