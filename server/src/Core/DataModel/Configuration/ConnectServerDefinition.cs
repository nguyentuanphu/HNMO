// <copyright file="ConnectServerDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The definition of a connect server.
/// </summary>
[AggregateRoot]
[Cloneable]
public partial class ConnectServerDefinition : IConnectServerSettings
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets the id of the configuration, which is the same as <see cref="Id"/>.</summary>
    public Guid ConfigurationId => this.Id;

    /// <summary>Gets or sets the id of the server.</summary>
    public byte ServerId { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets the game client.</summary>
    [Required]
    public virtual GameClientDefinition? Client { get; set; }

    /// <summary>Gets or sets a value indicating whether an unknown packet leads to a disconnect.</summary>
    public bool DisconnectOnUnknownPacket { get; set; }

    /// <summary>Gets or sets the maximum size of received data.</summary>
    public byte MaximumReceiveSize { get; set; }

    /// <summary>Gets or sets the port of the listener for clients.</summary>
    public int ClientListenerPort { get; set; }

    /// <summary>Gets or sets the timeout.</summary>
    public TimeSpan Timeout { get; set; }

    /// <summary>Gets or sets the current version of the patch.</summary>
    public byte[]? CurrentPatchVersion { get; set; }

    /// <summary>Gets or sets the address of the patch.</summary>
    public string PatchAddress { get; set; } = string.Empty;

    /// <summary>Gets or sets the maximum number of connections per address.</summary>
    public int MaxConnectionsPerAddress { get; set; }

    /// <summary>Gets or sets a value indicating whether the maximum number of connections per address is checked.</summary>
    public bool CheckMaxConnectionsPerAddress { get; set; }

    /// <summary>Gets or sets the maximum number of connections.</summary>
    public int MaxConnections { get; set; }

    /// <summary>Gets or sets the backlog of the listener.</summary>
    public int ListenerBacklog { get; set; }

    /// <summary>Gets or sets the maximum number of FTP requests.</summary>
    public int MaxFtpRequests { get; set; }

    /// <summary>Gets or sets the maximum number of IP requests.</summary>
    public int MaxIpRequests { get; set; }

    /// <summary>Gets or sets the maximum number of requests of the server list.</summary>
    public int MaxServerListRequests { get; set; }

    /// <inheritdoc />
    IGameClientVersion IConnectServerSettings.Client => this.Client ?? throw new InvalidOperationException("ConnectServerDefinition.Client not initialized.");

    /// <inheritdoc />
    byte[] IConnectServerSettings.CurrentPatchVersion => this.CurrentPatchVersion ?? throw new InvalidOperationException("Patch Version is not initialized");

    /// <summary>Sets the usual values. The ids, the description, the client and the port of the listener stay as they are.</summary>
    public void InitializeDefaults()
    {
        this.DisconnectOnUnknownPacket = true;
        this.MaximumReceiveSize = 6;
        this.Timeout = TimeSpan.FromMinutes(1);
        this.CurrentPatchVersion = [1, 3, 43];
        this.PatchAddress = "localhost";
        this.MaxConnectionsPerAddress = 30;
        this.CheckMaxConnectionsPerAddress = true;
        this.MaxConnections = 10000;
        this.ListenerBacklog = 100;
        this.MaxFtpRequests = 1;
        this.MaxIpRequests = 5;
        this.MaxServerListRequests = 20;
    }

    /// <inheritdoc />
    public override string ToString() => this.Description;
}
