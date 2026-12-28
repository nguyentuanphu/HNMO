// <copyright file="MulticastConnectionServerStateObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Collections.Concurrent;
using System.Net;
using HNMO.Interfaces;

/// <summary>
/// An implementation of a <see cref="IGameServerStateObserver"/> which forwards registrations to multiple state observers,
/// e.g when there are multiple connect servers defined for the same game client.
/// </summary>
/// <seealso cref="HNMO.Interfaces.IGameServerStateObserver" />
internal class MulticastConnectionServerStateObserver : IGameServerStateObserver
{
    private readonly MemorizingObserver _memorizingObserver = new();
    private readonly List<IGameServerStateObserver> _observers = new();
    private readonly System.Threading.Lock _syncRoot = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="MulticastConnectionServerStateObserver"/> class.
    /// </summary>
    public MulticastConnectionServerStateObserver()
    {
        this._observers.Add(this._memorizingObserver);
    }

    /// <summary>
    /// Adds the observer which wants to get notified about changes.
    /// </summary>
    /// <param name="observer">The observer.</param>
    public void AddObserver(IGameServerStateObserver observer)
    {
        lock (this._syncRoot)
        {
            if (!this._observers.Contains(observer))
            {
                this._observers.Add(observer);
            }
        }
    }

    /// <summary>
    /// Removes a previously added observer so stopped servers are no longer retained.
    /// </summary>
    /// <param name="observer">The observer.</param>
    public void RemoveObserver(IGameServerStateObserver observer)
    {
        lock (this._syncRoot)
        {
            this._observers.Remove(observer);
        }
    }

    /// <inheritdoc />
    public void RegisterGameServer(ServerInfo gameServer, IPEndPoint publicEndPoint)
    {
        foreach (var observer in this.SnapshotObservers())
        {
            observer.RegisterGameServer(gameServer, publicEndPoint);
        }
    }

    /// <inheritdoc />
    public void UnregisterGameServer(ushort gameServerId)
    {
        foreach (var observer in this.SnapshotObservers())
        {
            observer.UnregisterGameServer(gameServerId);
        }
    }

    /// <inheritdoc />
    public void CurrentConnectionsChanged(ushort serverId, int currentConnections)
    {
        foreach (var observer in this.SnapshotObservers())
        {
            observer.CurrentConnectionsChanged(serverId, currentConnections);
        }
    }

    /// <inheritdoc />
    public void CurrentConnectionsChanged(ushort serverId, int currentConnections, int humanConnections)
    {
        foreach (var observer in this.SnapshotObservers())
        {
            observer.CurrentConnectionsChanged(serverId, currentConnections, humanConnections);
        }
    }

    private IGameServerStateObserver[] SnapshotObservers()
    {
        lock (this._syncRoot)
        {
            return this._observers.ToArray();
        }
    }

    /// <summary>
    /// Pulls the registrations.
    /// </summary>
    /// <param name="observer">The observer.</param>
    public void PullRegistrations(IGameServerStateObserver observer)
    {
        foreach (var (serverInfo, endpoint) in this._memorizingObserver.ServerInfos.Values)
        {
            observer.RegisterGameServer(serverInfo, endpoint);
        }
    }

    private class MemorizingObserver : IGameServerStateObserver
    {
        public ConcurrentDictionary<ushort, (ServerInfo ServerInfo, IPEndPoint EndPoint)> ServerInfos { get; } = new();

        public void RegisterGameServer(ServerInfo gameServer, IPEndPoint publicEndPoint)
        {
            this.ServerInfos.TryAdd(gameServer.Id, (gameServer, publicEndPoint));
        }

        public void UnregisterGameServer(ushort gameServerId)
        {
            this.ServerInfos.TryRemove(gameServerId, out _);
        }

        public void CurrentConnectionsChanged(ushort serverId, int currentConnections)
        {
            if (this.ServerInfos.TryGetValue(serverId, out var tuple))
            {
                tuple.ServerInfo.CurrentConnections = currentConnections;
                tuple.ServerInfo.HumanConnections = currentConnections;
            }
        }

        public void CurrentConnectionsChanged(ushort serverId, int currentConnections, int humanConnections)
        {
            if (this.ServerInfos.TryGetValue(serverId, out var tuple))
            {
                tuple.ServerInfo.CurrentConnections = currentConnections;
                tuple.ServerInfo.HumanConnections = humanConnections;
            }
        }
    }
}