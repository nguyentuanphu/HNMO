// <copyright file="MulticastConnectionServerStateObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Net;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>Tells the connect servers of one client version which game servers there are.</summary>
/// <param name="logger">The logger.</param>
public sealed class MulticastConnectionServerStateObserver(ILogger<MulticastConnectionServerStateObserver> logger) : IGameServerStateObserver
{
    private readonly System.Threading.Lock _lock = new();
    private readonly SortedDictionary<ushort, (ServerInfo Server, IPEndPoint EndPoint)> _gameServers = [];
    private readonly List<IGameServerStateObserver> _observers = [];

    /// <summary>Adds a connect server. It gets to know the game servers which are there already.</summary>
    /// <param name="observer">The connect server.</param>
    public void AddObserver(IGameServerStateObserver observer)
    {
        lock (this._lock)
        {
            if (this._observers.Contains(observer))
            {
                return;
            }

            this._observers.Add(observer);
            foreach (var (server, endPoint) in this._gameServers.Values)
            {
                this.Tell(observer, x => x.RegisterGameServer(server, endPoint));
            }
        }
    }

    /// <summary>Removes a connect server.</summary>
    /// <param name="observer">The connect server.</param>
    public void RemoveObserver(IGameServerStateObserver observer)
    {
        lock (this._lock)
        {
            this._observers.Remove(observer);
        }
    }

    /// <inheritdoc />
    public void RegisterGameServer(ServerInfo gameServer, IPEndPoint publicEndPoint)
        => this.TellAll(() => this._gameServers[gameServer.Id] = (gameServer, publicEndPoint), x => x.RegisterGameServer(gameServer, publicEndPoint));

    /// <inheritdoc />
    public void UnregisterGameServer(ushort gameServerId)
        => this.TellAll(() => this._gameServers.Remove(gameServerId), x => x.UnregisterGameServer(gameServerId));

    /// <inheritdoc />
    public void CurrentConnectionsChanged(ushort serverId, int currentConnections)
        => this.TellAll(
            () =>
            {
                if (this._gameServers.TryGetValue(serverId, out var entry))
                {
                    entry.Server.CurrentConnections = currentConnections;
                }
            },
            x => x.CurrentConnectionsChanged(serverId, currentConnections));

    private void TellAll(Action change, Action<IGameServerStateObserver> action)
    {
        IGameServerStateObserver[] observers;
        lock (this._lock)
        {
            change();
            observers = [.. this._observers];
        }

        foreach (var observer in observers)
        {
            this.Tell(observer, action);
        }
    }

    private void Tell(IGameServerStateObserver observer, Action<IGameServerStateObserver> action)
    {
        try
        {
            action(observer);
        }
#pragma warning disable CA1031 // The other connect servers have to know it, too.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger.LogError(exception, "A connect server couldn't take over the state of a game server.");
        }
    }
}
