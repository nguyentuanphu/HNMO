// <copyright file="ServerController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API
{
    using System.Text.Json;
    using HNMO.GameLogic;
    using HNMO.GameServer;
    using HNMO.Interfaces;
    using HNMO.Persistence;
    using HNMO.Web.AdminPanel.Auth;
    using HNMO.Web.AdminPanel.Operations;
    using Microsoft.AspNetCore.Authorization;
    using Microsoft.AspNetCore.Mvc;

    /// <summary>
    /// Server API controller.
    /// </summary>
    /// <remarks>
    /// This is the public API of the server, meant to be used by external applications like a
    /// game launcher or a website. Unlike the rest of the admin panel, it accepts an API key in
    /// addition to the authentication cookie, because such an application can't go through an
    /// interactive login with a second factor.
    /// </remarks>
    [Route("api/")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.Viewer)]
    public class ServerController : Controller
    {
        private readonly IDictionary<int, IGameServer> _gameServers;
        private readonly ServerWriteOperations _operations;

        /// <summary>
        /// Initializes a new instance of the <see cref="ServerController"/> class.
        /// </summary>
        /// <param name="gameServers">The game servers.</param>
        /// <param name="operations">The audited server operations.</param>
        public ServerController(IDictionary<int, IGameServer> gameServers, ServerWriteOperations operations)
        {
            this._gameServers = gameServers;
            this._operations = operations;
        }

        /// <summary>Verifies that the caller's API key has at least Operator role and returns its granted roles.</summary>
        /// <returns>The role list for website key readiness probes, welcome coins, and whether the coin shop is on.</returns>
        [HttpGet("website/key-check")]
        [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.Operator)]
        public async System.Threading.Tasks.Task<IActionResult> WebsiteKeyCheck()
        {
            var roles = this.User.FindAll(System.Security.Claims.ClaimTypes.Role)
                .Select(c => c.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var cashShopEnabled = false;
            if (this.HttpContext?.RequestServices?.GetService(typeof(HNMO.Persistence.IPersistenceContextProvider)) is HNMO.Persistence.IPersistenceContextProvider persistence)
            {
                var (exists, active, _) = await PlugInSettings.ReadStoredAsync<HNMO.GameLogic.CashShop.CashShopSettings>(
                    persistence,
                    typeof(HNMO.GameLogic.CashShop.CashShopFeaturePlugIn),
                    this.HttpContext.RequestAborted).ConfigureAwait(false);
                cashShopEnabled = exists && active && HNMO.GameLogic.HubFeatureGate.Default.IsFeatureAllowed("payments-vip:cashshop");
            }

            return this.Ok(new
            {
                ok = true,
                roles,
                welcomeCoins = HNMO.Web.AdminPanel.Services.WelcomeCoins.ReadOffer()?.ToString() ?? string.Empty,
                cashShopEnabled,
            });
        }

        /// <summary>
        /// Sends a global message to the specified server.
        /// </summary>
        /// <param name="id">The server id.</param>
        /// <param name="msg">The message.</param>
        /// <remarks>
        /// This is the only endpoint of the API which does something instead of reporting
        /// something, so it requires the operator role and not just the viewer role.
        /// </remarks>
        [HttpPost]
        [Route("send/{id=0}")]
        [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
        public async Task<IActionResult> SendGlobalMessageAsync(int id, [FromQuery(Name = "msg")] string msg)
        {
            await this._operations.SendMessageAsync(id, msg, MessageType.GoldenCenter, this.HttpContext.RequestAborted).ConfigureAwait(false);
            return this.Ok("Done");
        }

        /// <summary>
        /// Gets a flag, if the specified account is currently online.
        /// </summary>
        /// <param name="accountName">Name of the account.</param>
        /// <returns>True, when online.</returns>
        [HttpGet]
        [Route("is-online/{accountName=0}")]
        public async Task<bool> GetIsOnlineAsync(string accountName)
        {
            var isOnline = false;

            foreach (var server in this._gameServers.Values.OfType<GameServer>())
            {
                var players = await server.Context.GetPlayersAsync().ConfigureAwait(false);
                if (players.Any(p => p.Account?.LoginName == accountName))
                {
                    isOnline = true;
                    break;
                }
            }

            return isOnline;
        }

        /// <summary>
        /// Gets the server state.
        /// </summary>
        [HttpGet]
        [Route("status")]
        public async Task<IActionResult> ServerStateAsync()
        {
            var list = new List<string>();
            var sum = 0;
            foreach (var server in this._gameServers.Values.OfType<GameServer>())
            {
                var includeBots = HNMO.GameLogic.Bots.BotFairnessRules.ShouldIncludeBotsInLoadIndicators(server.Context);
                var players = await server.Context.GetPlayersAsync().ConfigureAwait(false);
                var visiblePlayers = players
                    .Where(player => includeBots || player.Account?.IsBot != true)
                    .ToList();
                list.AddRange(visiblePlayers.Select(player => player.GetName()));
                sum += visiblePlayers.Count;
            }

            var item = new
            {
                state = "Online",
                players = sum,
                playersList = list,
            };

            return this.Ok(JsonSerializer.Serialize(item));
        }
    }
}
