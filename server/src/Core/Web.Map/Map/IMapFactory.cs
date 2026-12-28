// <copyright file="IMapFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map.Map;

/// <summary>Creates browser-backed live map controllers (§2.2).</summary>
public interface IMapFactory
{
    /// <summary>Computes the DOM container identifier for <paramref name="serverId"/> and <paramref name="mapId"/>.</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="mapId">The map ID.</param>
    /// <returns>The container identifier.</returns>
    string GetMapContainerIdentifier(int serverId, Guid mapId);

    /// <summary>Creates and initializes a live map controller for <paramref name="mapId"/> on <paramref name="server"/>.</summary>
    /// <param name="server">The observable game server.</param>
    /// <param name="mapId">The map ID.</param>
    /// <returns>The created controller.</returns>
    ValueTask<IMapController> CreateMapAsync(IObservableGameServer server, Guid mapId);
}
