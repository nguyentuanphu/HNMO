// <copyright file="TerrainController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map.Map;

using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.Shared;
using Microsoft.AspNetCore.Mvc;

/// <summary>Serves live 256x256 terrain PNGs at <c>GET /Terrain/{serverId}/{mapId}</c>.</summary>
[Route("[controller]")]
public sealed class TerrainController(IList<IGameServer> servers) : Controller
{
    /// <summary>Returns the terrain PNG for <paramref name="serverId"/> and <paramref name="mapId"/>.</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="mapId">The map ID.</param>
    /// <returns>PNG image or 404.</returns>
    [HttpGet("{serverId:int}/{mapId:guid}")]
    public async Task<IActionResult> GetAsync(int serverId, Guid mapId)
    {
        var server = servers.FirstOrDefault(s => s.Id == serverId);
        if (server is not IGameServerContextProvider provider)
        {
            return this.NotFound();
        }

        var mapDef = provider.Context.Configuration.Maps.FirstOrDefault(m => m.GetId() == mapId);
        var map = mapDef is not null ? await provider.Context.GetMapAsync(mapDef).ConfigureAwait(false) : null;
        if (map is null)
        {
            return this.NotFound();
        }

        var stream = map.GetTerrainStream();
        this.Response.ContentLength = stream.Length;
        return this.File(stream, "image/png");
    }
}
