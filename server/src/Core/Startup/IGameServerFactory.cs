// <copyright file="IGameServerFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>Makes game servers.</summary>
public interface IGameServerFactory
{
    /// <summary>Makes a game server, which doesn't run yet.</summary>
    /// <param name="definition">Its settings.</param>
    /// <returns>The server.</returns>
    IGameServer Create(GameServerDefinition definition);
}
