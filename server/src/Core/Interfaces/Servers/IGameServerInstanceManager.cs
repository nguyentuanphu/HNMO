// <copyright file="IGameServerInstanceManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;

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
    /// <param name="reloadConfiguration">If set to <c>true</c>, the configuration is loaded again.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    /// <exception cref="RestartInProgressException">Another restart is running.</exception>
    /// <exception cref="GameServerRestartException">At least one server didn't start in time.</exception>
    ValueTask RestartAllAsync(bool reloadConfiguration, CancellationToken cancellationToken = default);
}
