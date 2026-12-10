// <copyright file="DockerGameServerInstanceManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AdminPanel.Host;

using System.Threading;
using HNMO.Dapr.Common;
using HNMO.Interfaces;

/// <summary>
/// An implementation of <see cref="IGameServerInstanceManager"/>.
/// </summary>
public class DockerGameServerInstanceManager : IGameServerInstanceManager
{
    private readonly IServerProvider _serverProvider;
    private readonly SemaphoreSlim _restartGate = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="DockerGameServerInstanceManager"/> class.
    /// </summary>
    /// <param name="serverProvider">The server provider.</param>
    public DockerGameServerInstanceManager(IServerProvider serverProvider)
    {
        this._serverProvider = serverProvider;
    }

    /// <inheritdoc />
    public async ValueTask RestartAllAsync(bool onDatabaseInit)
    {
        if (!await this._restartGate.WaitAsync(0).ConfigureAwait(false))
        {
            throw new RestartInProgressException();
        }

        try
        {
            var gameServers = this._serverProvider.Servers.OfType<GameServerClient>().ToList();
            var failed = new List<string>();
            foreach (var gameServer in gameServers)
            {
                try
                {
                    // The process ends, and it's started again by the restart policy of its container.
                    await gameServer.RestartAsync().ConfigureAwait(false);
                }
                catch (Exception)
                {
                    failed.Add(string.IsNullOrWhiteSpace(gameServer.Description) ? $"GameServer {gameServer.Id}" : gameServer.Description);
                }
            }

            if (failed.Count > 0)
            {
                throw new GameServerRestartException(failed.Count, gameServers.Count, failed);
            }
        }
        finally
        {
            this._restartGate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask InitializeGameServerAsync(byte serverId)
    {
        // TODO: Implement this... by starting a new docker container
    }

    /// <inheritdoc />
    public async ValueTask RemoveGameServerAsync(byte serverId)
    {
        var gameServer = this._serverProvider.Servers
            .Where(server => server.Type == ServerType.GameServer)
            .FirstOrDefault(server => server.Id == serverId);
        if (gameServer is not null)
        {
            await gameServer.ShutdownAsync().ConfigureAwait(false);

            // TODO: Remove the docker container
        }
    }
}