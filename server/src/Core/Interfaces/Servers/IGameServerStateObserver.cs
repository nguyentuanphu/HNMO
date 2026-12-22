// <copyright file="IGameServerStateObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Net;

/// <summary>Is told which game servers are running and how many players they have.</summary>
public interface IGameServerStateObserver
{
    /// <summary>Gets the number of players of each game server.</summary>
    ICollection<(ushort Id, int PlayerCount)> CurrentConnections { get; }

    /// <summary>Adds a game server or updates it.</summary>
    /// <param name="gameServer">The game server.</param>
    /// <param name="publicEndPoint">The address for the players.</param>
    void RegisterGameServer(ServerInfo gameServer, IPEndPoint publicEndPoint);

    /// <summary>Removes a game server.</summary>
    /// <param name="gameServerId">The identifier of the game server.</param>
    void UnRegisterGameServer(ushort gameServerId);

    /// <summary>Updates the number of players.</summary>
    /// <param name="serverId">The identifier of the game server.</param>
    /// <param name="currentConnections">The number of players.</param>
    void CurrentConnectionsChanged(ushort serverId, int currentConnections);
}
