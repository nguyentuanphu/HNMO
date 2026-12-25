// <copyright file="IGameServerEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using System.Net;

/// <summary>
/// Represents a game server registered with a <see cref="ConnectServer"/>.
/// </summary>
public interface IGameServerEntry
{
    /// <summary>
    /// Gets the game server identifier.
    /// </summary>
    ushort ServerId { get; }

    /// <summary>
    /// Gets the advertised public endpoint of the game server.
    /// </summary>
    IPEndPoint EndPoint { get; }

    /// <summary>
    /// Gets the computed load percentage in the range 0 to 100.
    /// </summary>
    byte ServerLoadPercentage { get; }

    /// <summary>
    /// Gets the current active player count reported by the game server.
    /// </summary>
    int CurrentConnections { get; }
}
