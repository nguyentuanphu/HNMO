// <copyright file="WebsiteGatesController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// The entrance gates of a running game server, for the web game: a gate which the host places, changes or removes
/// in the world editor works there without a new client file (<c>GET /api/website/gates</c>).
/// </summary>
/// <param name="servers">The running game servers.</param>
[ApiController]
[AllowAnonymous]
[Route("api/website/gates")]
public sealed class WebsiteGatesController(IDictionary<int, IGameServer> servers) : ControllerBase
{
    /// <summary>Gets the entrances of all maps.</summary>
    /// <returns>The entrances, or 503 while no game server runs.</returns>
    [HttpGet]
    public IActionResult Get()
    {
        this.Response.Headers.CacheControl = "no-store";
        var provider = servers.Values.OrderBy(server => server.Id).OfType<IGameServerContextProvider>().FirstOrDefault();
        return provider is null
            ? this.StatusCode(503)
            : this.Ok(new { v = 1, gates = Project(provider.Context.Configuration) });
    }

    /// <summary>
    /// Lists the entrances which can work: number 0 means the teleport skill in the game's request, and an entrance
    /// without a destination leads nowhere.
    /// </summary>
    /// <param name="configuration">The configuration the game server uses.</param>
    /// <returns>The entrances, by map and number.</returns>
    internal static IReadOnlyList<GateView> Project(GameConfiguration configuration) =>
        configuration.Maps.ToList()
            .SelectMany(map => map.EnterGates.ToList()
                .Where(gate => gate.Number > 0 && gate.TargetGate?.Map is not null)
                .Select(gate => new GateView(gate.Number, map.Number, gate.X1, gate.Y1, gate.X2, gate.Y2, gate.LevelRequirement)))
            .OrderBy(gate => gate.Map).ThenBy(gate => gate.Number)
            .ToList();

    /// <summary>One entrance.</summary>
    /// <param name="Number">The number the game sends to go through it.</param>
    /// <param name="Map">The map it stands on.</param>
    /// <param name="X1">The left side.</param>
    /// <param name="Y1">The top side.</param>
    /// <param name="X2">The right side.</param>
    /// <param name="Y2">The bottom side.</param>
    /// <param name="Level">The level it asks for.</param>
    internal sealed record GateView(short Number, short Map, byte X1, byte Y1, byte X2, byte Y2, short Level);
}
