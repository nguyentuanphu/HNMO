// <copyright file="BoundItemAdmin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>
/// K3 (admin): finds the account a stuck bound held item goes back to, by the id of the account which put it in
/// (<c>HeldByAccountId</c>), for the market and escrow pages.
/// </summary>
internal static class BoundItemAdmin
{
    /// <summary>Gets the login name of the account which held the item.</summary>
    /// <param name="provider">The persistence context provider.</param>
    /// <param name="configurationSource">The game configuration source.</param>
    /// <param name="accountId">The account's id.</param>
    /// <returns>The login; <c>null</c> when the id is empty or the account no longer exists.</returns>
    internal static async Task<string?> FindHolderLoginAsync(IPersistenceContextProvider provider, IDataSource<GameConfiguration> configurationSource, Guid accountId)
    {
        if (accountId == Guid.Empty)
        {
            return null;
        }

        var configuration = await configurationSource.GetOwnerAsync(Guid.Empty, default).ConfigureAwait(false);
        using var context = provider.CreateNewPlayerContext(configuration);
        var account = await context.GetByIdAsync<Account>(accountId).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(account?.LoginName) ? null : account.LoginName;
    }
}
