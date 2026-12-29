// <copyright file="LiveEventsController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

/// <summary>Read-only live-events feed honoring <see cref="LiveEventsOptions.RequireAuthenticatedViewer"/>.</summary>
[ApiController]
[Route("api/live-events")]
[AllowAnonymous]
public sealed class LiveEventsController(
    IEnumerable<IManageableServer> servers,
    LiveEventsOptions options,
    IAuthorizationService authorizationService) : ControllerBase
{
    /// <summary>Returns read-only live-event status summaries from started game servers.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The live-event summaries, or <c>401</c>/<c>403</c> when authentication/authorization is required.</returns>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<LiveEventInfo>>> GetLiveEventsAsync(CancellationToken cancellationToken)
    {
        if (options.RequireAuthenticatedViewer)
        {
            var principal = this.User;
            if (principal.Identity?.IsAuthenticated is not true)
            {
                var apiKeyResult = await this.HttpContext.AuthenticateAsync(ApiKeyAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
                if (apiKeyResult.Succeeded && apiKeyResult.Principal is not null)
                {
                    principal = apiKeyResult.Principal;
                }
            }

            var auth = await authorizationService.AuthorizeAsync(principal, AdminPolicies.Viewer).ConfigureAwait(false);
            if (!auth.Succeeded)
            {
                return principal.Identity?.IsAuthenticated is true
                    ? this.StatusCode(StatusCodes.Status403Forbidden)
                    : this.StatusCode(StatusCodes.Status401Unauthorized);
            }
        }

        var events = new List<LiveEventInfo>();
        foreach (var server in servers.Where(x => x.Type == ServerType.GameServer && x.ServerState == ServerState.Started))
        {
            if (server is IGameServerAdministration admin)
            {
                var items = await admin.GetEventsAsync(cancellationToken).ConfigureAwait(false);
                events.AddRange(items);
            }
        }

        return this.Ok(events);
    }
}
