// <copyright file="IMapHostLocator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Finds the server which has a map, for players of a server which doesn't have it.</summary>
public interface IMapHostLocator
{
    /// <summary>Finds the server which has a map.</summary>
    /// <param name="requester">The game of the server which doesn't have it.</param>
    /// <param name="mapNumber">The number of the map.</param>
    /// <returns>The server and its map; <c>null</c> if no other running server has it.</returns>
    ValueTask<MapHost?> LocateAsync(IGameServerContext requester, ushort mapNumber);
}
