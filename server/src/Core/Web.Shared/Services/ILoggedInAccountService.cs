// <copyright file="ILoggedInAccountService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Abstraction for querying and disconnecting live logged-in accounts (§2.1.4).</summary>
public interface ILoggedInAccountService : IDataService<LoggedInAccount>
{
    /// <summary>Disconnects <paramref name="loginName"/> and optionally marks it blocked.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="blockAccount">Whether to block the account.</param>
    /// <returns>The disconnect outcome.</returns>
    Task<DisconnectAccountResult> DisconnectAsync(string loginName, bool blockAccount = false);
}
