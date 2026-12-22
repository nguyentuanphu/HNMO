// <copyright file="IConnectServerSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The settings of a connect server.</summary>
/// <remarks>Unconfirmed: the two specs differ in some names and in the type of <see cref="ServerId"/>. This is the version which the data model has, too.</remarks>
public interface IConnectServerSettings
{
    /// <summary>Gets the identifier of the configuration.</summary>
    Guid ConfigurationId { get; }

    /// <summary>Gets the number of the server, starting with 0.</summary>
    byte ServerId { get; }

    /// <summary>Gets the description.</summary>
    string Description { get; }

    /// <summary>Gets a value indicating whether clients which send unknown packets are disconnected.</summary>
    bool DisconnectOnUnknownPacket { get; }

    /// <summary>Gets the maximum size of a received packet.</summary>
    byte MaximumReceiveSize { get; }

    /// <summary>Gets the port for clients.</summary>
    int ClientListenerPort { get; }

    /// <summary>Gets the version of the expected client.</summary>
    IGameClientVersion Client { get; }

    /// <summary>Gets the time after which a silent client is disconnected.</summary>
    TimeSpan Timeout { get; }

    /// <summary>Gets the version of the current patch.</summary>
    byte[] CurrentPatchVersion { get; }

    /// <summary>Gets the address of the patches.</summary>
    string PatchAddress { get; }

    /// <summary>Gets the maximum number of connections from the same address.</summary>
    int MaxConnectionsPerAddress { get; }

    /// <summary>Gets a value indicating whether <see cref="MaxConnectionsPerAddress"/> is checked.</summary>
    bool CheckMaxConnectionsPerAddress { get; }

    /// <summary>Gets the maximum number of connections.</summary>
    int MaxConnections { get; }

    /// <summary>Gets the number of connections which can wait for their acceptance.</summary>
    int ListenerBacklog { get; }

    /// <summary>Gets the maximum number of requests for the patch address.</summary>
    int MaxFtpRequests { get; }

    /// <summary>Gets the maximum number of requests for the address of a server.</summary>
    int MaxIpRequests { get; }

    /// <summary>Gets the maximum number of requests for the list of servers.</summary>
    int MaxServerListRequests { get; }
}
