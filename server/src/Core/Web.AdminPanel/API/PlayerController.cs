// <copyright file="PlayerController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>Live player moderation endpoints (§2.2).</summary>
[ApiController]
[Route("api/players")]
public sealed class PlayerController(
    ILoggedInAccountService? loggedInAccounts = null,
    ILogger<PlayerController>? logger = null) : ControllerBase
{
    /// <summary>Disconnects a live player session by login name (<c>HNMO.ApiKey</c> + <c>Operator</c>).</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="blockAccount">Whether to also block the account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>200 OK with outcome, 404 when offline, or 503 when unavailable.</returns>
    [HttpPost("{loginName}/disconnect")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.AuthenticationScheme, Policy = AdminPolicies.Operator)]
    public async Task<IActionResult> DisconnectAsync(string loginName, [FromQuery] bool blockAccount = false, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return this.BadRequest();
        }

        if (loggedInAccounts is null)
        {
            return this.StatusCode(503);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = await loggedInAccounts.DisconnectAsync(loginName, blockAccount).ConfigureAwait(false);
        logger?.LogInformation("Admin API disconnect requested for {LoginName} (blockAccount={BlockAccount}): {Outcome}.", loginName, blockAccount, result.Outcome);
        return result.Outcome == DisconnectAccountOutcome.AlreadyOffline
            ? this.NotFound(result)
            : this.Ok(result);
    }
}
