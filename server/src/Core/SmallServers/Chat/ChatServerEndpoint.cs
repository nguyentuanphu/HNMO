// <copyright file="ChatServerEndpoint.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using HNMO.Network.PlugIns;

/// <summary>
/// Describes a TCP port and expected <see cref="ClientVersion"/> encryption profile for a <see cref="ChatServer"/> listener.
/// </summary>
public class ChatServerEndpoint
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ChatServerEndpoint"/> class.
    /// </summary>
    public ChatServerEndpoint()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatServerEndpoint"/> class.
    /// </summary>
    /// <param name="networkPort">The TCP port to bind.</param>
    /// <param name="clientVersion">The client version used to select incoming packet decryption.</param>
    public ChatServerEndpoint(int networkPort, ClientVersion clientVersion)
    {
        this.NetworkPort = networkPort;
        this.ClientVersion = clientVersion;
    }

    /// <summary>
    /// Gets or sets the TCP port on which the listener binds.
    /// </summary>
    public int NetworkPort { get; set; }

    /// <summary>
    /// Gets or sets the client version used to resolve the network encryption strategy plug-in.
    /// </summary>
    public ClientVersion ClientVersion { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.NetworkPort} ({this.ClientVersion})";
}
