// <copyright file="LoggedInAccountService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Paged <see cref="IDataService{TData}"/> and disconnect helper for logged-in accounts (§2.1.4).</summary>
public sealed class LoggedInAccountService(IReadOnlyList<LoggedInAccount>? accounts = null) : IDataService<LoggedInAccount>
{
    private readonly List<LoggedInAccount> _accounts = accounts?.ToList() ?? [];

    /// <inheritdoc />
    public Task<List<LoggedInAccount>> GetAsync(int offset, int count)
        => Task.FromResult(OnlineAccountOrdering.OrderByParty(this._accounts).Skip(Math.Max(0, offset)).Take(Math.Max(0, count)).ToList());

    /// <summary>Disconnects <paramref name="loginName"/> and optionally marks it blocked.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="blockAccount">Whether to block the account.</param>
    /// <returns>The disconnect outcome.</returns>
    public Task<DisconnectAccountResult> DisconnectAsync(string loginName, bool blockAccount = false)
    {
        var removed = this._accounts.RemoveAll(a => string.Equals(a.LoginName, loginName, StringComparison.Ordinal));
        if (removed == 0)
        {
            return Task.FromResult(new DisconnectAccountResult(DisconnectAccountOutcome.AlreadyOffline, blockAccount));
        }

        return Task.FromResult(new DisconnectAccountResult(
            blockAccount ? DisconnectAccountOutcome.DisconnectedAndBlocked : DisconnectAccountOutcome.Disconnected,
            blockAccount));
    }
}
