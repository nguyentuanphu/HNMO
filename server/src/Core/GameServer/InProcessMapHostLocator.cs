// <copyright file="InProcessMapHostLocator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using HNMO.GameLogic;
using HNMO.Interfaces;

/// <summary>Finds maps on the other game servers of this process.</summary>
/// <param name="gameServers">The game servers by their numbers.</param>
public sealed class InProcessMapHostLocator(IDictionary<int, IGameServer> gameServers) : IMapHostLocator
{
    /// <inheritdoc />
    /// <remarks>Of several servers which have the map, it's the one with the lowest number. Only running ones count.</remarks>
    public async ValueTask<MapHost?> LocateAsync(IGameServerContext requester, ushort mapNumber)
    {
        foreach (var (_, server) in gameServers.ToArray().OrderBy(x => x.Key))
        {
            if (server.ServerState == ServerState.Started
                && server is IGameServerContextProvider { Context: GameServerContext context }
                && context.Id != requester.Id
                && await context.GetOwnMapAsync(mapNumber).ConfigureAwait(false) is { } map)
            {
                return new(context.Id, map);
            }
        }

        return null;
    }
}
