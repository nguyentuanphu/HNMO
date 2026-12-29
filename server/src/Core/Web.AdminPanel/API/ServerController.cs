// <copyright file="ServerController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Text.Json;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Authenticated status and online-check endpoints (§3, §6).</summary>
[ApiController]
[Route("api")]
[Authorize(AuthenticationSchemes = $"{AdminAuthenticationDefaults.AuthenticationScheme},{ApiKeyAuthenticationDefaults.AuthenticationScheme}", Policy = AdminPolicies.Viewer)]
public sealed class ServerController(IEnumerable<IManageableServer> servers) : ControllerBase
{
    /// <summary>Returns the double-serialized server status JSON string (§3).</summary>
    /// <returns>The double-serialized status JSON.</returns>
    [HttpGet("status")]
    public async Task<ActionResult<string>> GetStatusAsync()
    {
        var serverList = servers.ToList();
        var count = ServerStatistics.GetOnlinePlayerCount(serverList);
        var players = new List<string>();
        foreach (var s in serverList.Where(x => x.Type == ServerType.GameServer && x.ServerState == ServerState.Started))
        {
            if (s is IGameServerContextProvider provider)
            {
                foreach (var player in await provider.Context.GetPlayersAsync().ConfigureAwait(false))
                {
                    players.Add(player.Name);
                }
            }
        }

        var inner = JsonSerializer.Serialize(new
        {
            state = "Online",
            players = count,
            playersList = players,
        });
        return this.Ok(inner);
    }

    /// <summary>Checks case-sensitively whether <paramref name="accountName"/> is online (§6).</summary>
    /// <param name="accountName">The account login name.</param>
    /// <returns><c>true</c> if online on any started game server.</returns>
    [HttpGet("is-online/{accountName}")]
    public async Task<ActionResult<bool>> IsOnlineAsync(string accountName)
    {
        if (string.IsNullOrWhiteSpace(accountName))
        {
            return this.BadRequest();
        }

        foreach (var s in servers.Where(x => x.Type == ServerType.GameServer && x.ServerState == ServerState.Started))
        {
            if (s is IGameServerContextProvider provider)
            {
                var players = await provider.Context.GetPlayersAsync().ConfigureAwait(false);
                if (players.Any(p => string.Equals(p.Account?.LoginName, accountName, StringComparison.Ordinal)))
                {
                    return this.Ok(true);
                }
            }
        }

        return this.Ok(false);
    }
}
