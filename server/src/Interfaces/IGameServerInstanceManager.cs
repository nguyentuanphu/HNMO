// <copyright file="IGameServerInstanceManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>
/// Interface for an instance which manages game servers.
/// </summary>
public interface IGameServerInstanceManager
{
    /// <summary>
    /// Restarts all servers of this container.
    /// </summary>
    /// <param name="onDatabaseInit">If set to <c>true</c>, this method is called during a database initialization.</param>
    ValueTask RestartAllAsync(bool onDatabaseInit);

    /// <summary>
    /// Initializes a game server.
    /// </summary>
    /// <param name="serverId">The server identifier.</param>
    ValueTask InitializeGameServerAsync(byte serverId);

    /// <summary>
    /// Removes the game server instance.
    /// </summary>
    /// <param name="serverId">The server identifier.</param>
    ValueTask RemoveGameServerAsync(byte serverId);
}

/// <summary>
/// Thrown when a game server restart is requested while another restart is already running.
/// </summary>
public sealed class RestartInProgressException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RestartInProgressException"/> class.
    /// </summary>
    public RestartInProgressException()
        : base("A game server restart is already in progress.")
    {
    }
}

/// <summary>
/// Thrown when one or more game servers fail to start or reach <see cref="ServerState.Started"/> during a restart.
/// Carries only the failure count and server names (never raw exception details).
/// </summary>
public sealed class GameServerRestartException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="GameServerRestartException"/> class.
    /// </summary>
    /// <param name="failedCount">The number of failed servers.</param>
    /// <param name="totalCount">The total number of target servers.</param>
    /// <param name="failedServers">The display names or identifiers of the failed servers.</param>
    public GameServerRestartException(int failedCount, int totalCount, IReadOnlyList<string> failedServers)
        : base($"{failedCount} of {totalCount} game server(s) failed to restart: {string.Join(", ", failedServers)}.")
    {
        this.FailedCount = failedCount;
        this.TotalCount = totalCount;
        this.FailedServers = failedServers;
    }

    /// <summary>Gets the number of failed servers.</summary>
    public int FailedCount { get; }

    /// <summary>Gets the total number of target servers.</summary>
    public int TotalCount { get; }

    /// <summary>Gets the names or identifiers of the failed servers.</summary>
    public IReadOnlyList<string> FailedServers { get; }
}