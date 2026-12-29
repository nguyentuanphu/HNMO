// <copyright file="AccountController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>Account lookup and mutation endpoints (§6, OQ-14).</summary>
[ApiController]
[Route("api/accounts")]
public sealed class AccountController(
    AccountController.IAccountStore store,
    ILogger<AccountController>? logger = null) : ControllerBase
{
    /// <summary>Abstraction for account lookup and persistence.</summary>
    public interface IAccountStore
    {
        /// <summary>Searches up to <paramref name="maxCount"/> accounts matching <paramref name="emailSubstring"/>.</summary>
        /// <param name="emailSubstring">The email search query.</param>
        /// <param name="maxCount">Maximum items to return.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>Matching accounts.</returns>
        Task<IReadOnlyList<Account>> SearchByEmailAsync(string emailSubstring, int maxCount, CancellationToken cancellationToken);

        /// <summary>Finds an account by <paramref name="loginName"/>.</summary>
        /// <param name="loginName">The login name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The account, or <c>null</c>.</returns>
        Task<Account?> FindByLoginNameAsync(string loginName, CancellationToken cancellationToken);

        /// <summary>Saves changes to <paramref name="account"/>.</summary>
        /// <param name="account">The updated account.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The task.</returns>
        Task SaveAsync(Account account, CancellationToken cancellationToken);
    }

    /// <summary>Finds an account by exact email within the first 100 search matches (case-insensitive, §6).</summary>
    /// <param name="email">The email address.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching account summary or 404.</returns>
    [HttpGet("by-email")]
    [Authorize(Policy = AdminPolicies.Operator)]
    public async Task<IActionResult> GetByEmailAsync([FromQuery] string email, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return this.BadRequest();
        }

        var candidates = await store.SearchByEmailAsync(email, 100, cancellationToken).ConfigureAwait(false);
        var match = candidates.FirstOrDefault(a => string.Equals(a.EMail, email, StringComparison.OrdinalIgnoreCase));
        return match is null
            ? this.NotFound()
            : this.Ok(new { match.LoginName, match.EMail, match.State });
    }

    /// <summary>Updates account state via API key authentication (OQ-14).</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="request">The state change request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>204 No Content or 404 Not Found.</returns>
    [HttpPut("{loginName}/state")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.AuthenticationScheme, Policy = AdminPolicies.Operator)]
    public async Task<IActionResult> SetStateAsync(string loginName, [FromBody] AccountStateChange request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(loginName) || request is null || !Enum.IsDefined(request.State))
        {
            return this.BadRequest();
        }

        var account = await store.FindByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return this.NotFound();
        }

        account.State = request.State;
        await store.SaveAsync(account, cancellationToken).ConfigureAwait(false);
        logger?.LogInformation("Admin API changed account state for {LoginName} to {State}.", account.LoginName, account.State);
        return this.NoContent();
    }

    /// <summary>Resets account password via API key authentication (OQ-14).</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="request">The password change request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>204 No Content or 404 Not Found.</returns>
    [HttpPut("{loginName}/password")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.AuthenticationScheme, Policy = AdminPolicies.Operator)]
    public async Task<IActionResult> SetPasswordAsync(string loginName, [FromBody] AccountPasswordChange request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(loginName) || request is null || !AccountPasswordRules.IsValid(request.NewPassword))
        {
            return this.BadRequest();
        }

        var account = await store.FindByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return this.NotFound();
        }

        account.PasswordHash = BCryptPasswordHasher.HashPassword(request.NewPassword);
        await store.SaveAsync(account, cancellationToken).ConfigureAwait(false);
        logger?.LogInformation("Admin API reset password for {LoginName}.", account.LoginName);
        return this.NoContent();
    }
}
