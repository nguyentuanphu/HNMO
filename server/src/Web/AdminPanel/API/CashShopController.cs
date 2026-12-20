// <copyright file="CashShopController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>
/// The public API to show and grant the cash shop coins of accounts, e.g. for a payment provider.
/// </summary>
[ApiController]
[Route("api/accounts/{loginName}/cash-shop")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedCashShop)]
[RequiresHubFeature("payments-vip:cashshop")]
public class CashShopController : ControllerBase
{
    private readonly CashShopCoinService _coinService;
    private readonly AdminOperationExecutor _executor;
    private readonly ILogger<CashShopController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="CashShopController"/> class.
    /// </summary>
    /// <param name="persistenceContextProvider">The persistence context provider.</param>
    /// <param name="gameConfigurationSource">The game configuration source.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="executor">The shared audit executor.</param>
    public CashShopController(
        IPersistenceContextProvider persistenceContextProvider,
        IDataSource<GameConfiguration> gameConfigurationSource,
        ILogger<CashShopController> logger,
        AdminOperationExecutor executor,
        ISharedPersistenceContextProvider? sharedPersistence = null)
    {
        this._coinService = new CashShopCoinService(persistenceContextProvider, gameConfigurationSource, sharedPersistence);
        this._logger = logger;
        this._executor = executor;
    }

    /// <summary>
    /// Gets the cash shop coins of an account, with its latest grants.
    /// </summary>
    /// <param name="loginName">The login name of the account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The coins of the account; 404, if the account doesn't exist.</returns>
    [HttpGet]
    public async Task<IActionResult> GetAsync(string loginName, CancellationToken cancellationToken)
    {
        var summary = await this._coinService.GetSummaryAsync(loginName, cancellationToken).ConfigureAwait(false);
        return summary is null ? this.NotFound() : this.Ok(summary);
    }

    /// <summary>
    /// Grants cash shop coins to an account. The game server applies them the next time the player opens the cash shop.
    /// </summary>
    /// <param name="loginName">The login name of the account.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// 201 with the created grant;
    /// 200 with the existing grant, if the account already got a grant with the same reference;
    /// 400, if the request is invalid;
    /// 404, if the account doesn't exist;
    /// 409, if another account already got a grant with the same reference.
    /// </returns>
    [HttpPost("grants")]
    public async Task<IActionResult> GrantAsync(string loginName, [FromBody] CashShopCoinGrantRequest request, CancellationToken cancellationToken)
    {
        if (request.Amount is null or 0)
        {
            this.ModelState.AddModelError(nameof(request.Amount), "The amount must not be zero.");
        }
        else if (this.User?.Identity?.IsAuthenticated == true
                 && !this.User.IsInRole(AdminRoles.Administrator)
                 && (request.Amount < 0 || request.Amount > 1_000_000))
        {
            this.ModelState.AddModelError(nameof(request.Amount), "Only an Administrator may issue negative or >1,000,000 coin grants.");
        }

        if (request.CoinType is not { } requestedCoinType || !Enum.IsDefined(requestedCoinType))
        {
            this.ModelState.AddModelError(nameof(request.CoinType), "The coin type is unknown.");
        }

        if (!this.ModelState.IsValid)
        {
            return this.BadRequest(new ValidationProblemDetails(this.ModelState));
        }

        var amount = request.Amount!.Value;
        var coinType = request.CoinType!.Value;

        var clientName = this.User?.Identity?.Name;
        if (amount > 0)
        {
            // K3: giving coins is for the host or an admin (or API key) the host delegated, with a reason.
            try
            {
                var caller = await this._executor.RequireAsync(AdminRoles.CashShop, cancellationToken).ConfigureAwait(false);
                await this._executor.Gifts.AuthorizeAsync(caller, request.Reason, 0, amount, cancellationToken).ConfigureAwait(false);
            }
            catch (AdminOperationException ex)
            {
                return ex.Kind == AdminOperationErrorKind.InvalidInput
                    ? this.BadRequest(new ProblemDetails { Title = ex.Message })
                    : this.StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails { Title = ex.Message });
            }
        }

        try
        {
            var result = await this._executor.ExecuteAsync(
                AdminRoles.CashShop,
                "cashshop_grant",
                new { loginName, coinType = coinType.ToString(), amount, request.Reason, request.Reference, itemCount = 0, coinCount = Math.Max(0, amount) },
                async actor =>
                {
                    var (grantStatus, createdGrant) = await this._coinService.GrantAsync(loginName, coinType, amount, request.Reason, request.Reference, actor.Name, cancellationToken).ConfigureAwait(false);
                    return new { Status = grantStatus, Grant = createdGrant };
                },
                cancellationToken,
                value => value.Status is CashShopCoinGrantStatus.Created or CashShopCoinGrantStatus.AlreadyGranted).ConfigureAwait(false);
            var status = result.Status;
            var grant = result.Grant;
            switch (status)
            {
                case CashShopCoinGrantStatus.Created:
                    this._logger.LogInformation("API client {Client} granted {Amount} {CoinType} to account {LoginName}, reference {Reference}.", clientName, amount, coinType, loginName, request.Reference);
                    return this.StatusCode(StatusCodes.Status201Created, grant);
                case CashShopCoinGrantStatus.AlreadyGranted:
                    return this.Ok(grant);
                case CashShopCoinGrantStatus.AccountNotFound:
                    return this.NotFound();
                default:
                    return this.Conflict();
            }
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new ProblemDetails { Title = ex.Message });
        }
    }
}
