// <copyright file="GameServerRegistrations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Collections.Concurrent;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>The registered game servers of each client version. A connect server only knows the endpoints which its own clients can use.</summary>
/// <remarks>The season and the episode make the version. An endpoint without a client belongs to a connect server without a client.</remarks>
/// <param name="loggerFactory">Makes the loggers.</param>
public sealed class GameServerRegistrations(ILoggerFactory loggerFactory)
{
    private readonly ConcurrentDictionary<(byte Season, byte Episode), MulticastConnectionServerStateObserver> _versions = new();

    /// <summary>Gets the registrations of a client version. They stay, so that a connect server which comes later gets them.</summary>
    /// <param name="client">The client version.</param>
    /// <returns>The registrations, which tell all connect servers of this version.</returns>
    public MulticastConnectionServerStateObserver Get(IGameClientVersion? client)
        => this._versions.GetOrAdd((client?.Season ?? 0, client?.Episode ?? 0), _ => new(loggerFactory.CreateLogger<MulticastConnectionServerStateObserver>()));

    /// <summary>Removes a connect server, whichever version it has.</summary>
    /// <param name="observer">The connect server.</param>
    public void RemoveObserver(IGameServerStateObserver observer)
    {
        foreach (var version in this._versions.Values)
        {
            version.RemoveObserver(observer);
        }
    }
}
