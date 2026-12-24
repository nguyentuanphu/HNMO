// <copyright file="IGameServerListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using HNMO.Core.PlugIns;

/// <summary>Waits for players who want to connect.</summary>
public interface IGameServerListener
{
    /// <summary>Is raised when somebody has connected. The packets of the player are read after that.</summary>
    event AsyncEventHandler<PlayerConnectedEventArgs>? PlayerConnected;

    /// <summary>Begins to wait.</summary>
    /// <returns>A task which ends when players can connect.</returns>
    ValueTask StartAsync();

    /// <summary>Ends it. Players who are connected stay.</summary>
    void Stop();
}
