// <copyright file="CashShopController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>Cash Shop coin grant endpoints (§2.6, §3).</summary>
[ApiController]
[Route("api/cash-shop")]
[Authorize(Policy = AdminPolicies.CashShop)]
public sealed class CashShopController(
    CashShopController.ICoinGrantService? grantService = null,
    ILogger<CashShopController>? logger = null) : ControllerBase
{
    /// <summary>Abstraction for granting Cash Shop coins to an account.</summary>
    public interface ICoinGrantService
    {
        /// <summary>Grants coins to <paramref name="loginName"/>.</summary>
        /// <param name="loginName">The target login name.</param>
        /// <param name="request">The grant request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The created grant, or <c>null</c> if the account does not exist.</returns>
        Task<CashShopCoinGrant?> GrantAsync(string loginName, CashShopCoinGrantRequest request, CancellationToken cancellationToken);
    }

    /// <summary>Grants Cash Shop coins to <paramref name="loginName"/>.</summary>
    /// <param name="loginName">The target account login name.</param>
    /// <param name="request">The grant payload.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The grant result or 404/503.</returns>
    [HttpPost("{loginName}/grant")]
    public async Task<IActionResult> GrantAsync(string loginName, [FromBody] CashShopCoinGrantRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(loginName)
            || request is null
            || !Enum.IsDefined(request.CoinType)
            || request.Amount <= 0
            || request.Reason is { Length: > 200 }
            || request.Reference is { Length: > 100 })
        {
            return this.BadRequest();
        }

        if (grantService is null)
        {
            return this.StatusCode(503);
        }

        var grant = await grantService.GrantAsync(loginName, request, cancellationToken).ConfigureAwait(false);
        if (grant is null)
        {
            return this.NotFound();
        }

        logger?.LogInformation("Admin API granted {Amount} {CoinType} to {LoginName}.", request.Amount, request.CoinType, loginName);
        return this.Ok(grant);
    }
}
