// <copyright file="IGameServerInstanceManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Adds, removes and restarts game servers.</summary>
public interface IGameServerInstanceManager
{
    /// <summary>Creates a game server.</summary>
    /// <param name="serverId">The identifier of the server.</param>
    /// <returns>The task.</returns>
    ValueTask InitializeGameServerAsync(byte serverId);

    /// <summary>Stops and removes a game server.</summary>
    /// <param name="serverId">The identifier of the server.</param>
    /// <returns>The task.</returns>
    ValueTask RemoveGameServerAsync(byte serverId);

    /// <summary>Restarts all game servers.</summary>
    /// <param name="onDatabaseInit">Unconfirmed, because only its name is specified: if set to <c>true</c>, the reason is that the database was initialized.</param>
    /// <returns>The task.</returns>
    /// <exception cref="RestartInProgressException">Another restart is running.</exception>
    /// <exception cref="GameServerRestartException">At least one server didn't start in time.</exception>
    ValueTask RestartAllAsync(bool onDatabaseInit);
}
