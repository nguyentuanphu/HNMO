// <copyright file="AccountRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence.EntityFramework.Json;
using Microsoft.EntityFrameworkCore;
using Account = HNMO.Persistence.EntityFramework.Model.Account;

/// <summary>Loads accounts, also by their login names. Upper and lower case don't matter for them.</summary>
/// <param name="provider">The provider of the repositories.</param>
/// <param name="loader">The loader.</param>
/// <remarks>
/// Older databases can have login names which differ only in that. The account of a person comes before bots and templates. If there are
/// still several, it's an error, even if one has exactly the requested name.
/// </remarks>
public class AccountRepository(NonCachingRepositoryProvider provider, JsonObjectLoader loader) : GenericRepository<Account>(provider, loader)
{
    /// <summary>Gets an account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account, if there is one.</returns>
    /// <exception cref="AccountLoginCaseConflictException">There are several.</exception>
    public async ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, CancellationToken cancellationToken = default)
        => await this.FindUniqueMatchAsync(loginName, cancellationToken).ConfigureAwait(false) is { } match ? await this.GetByIdAsync(match.Id, cancellationToken).ConfigureAwait(false) : null;

    /// <summary>Gets the account of a player who logs in.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account, if the login is right.</returns>
    /// <exception cref="AccountLoginCaseConflictException">There are several.</exception>
    public async ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, string password, CancellationToken cancellationToken = default)
        => await this.FindVerifiedAsync(loginName, password, cancellationToken).ConfigureAwait(false) is { } match ? await this.GetByIdAsync(match.Id, cancellationToken).ConfigureAwait(false) : null;

    /// <summary>Checks the login of a player, without loading the account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state of the account, if the login is right.</returns>
    /// <exception cref="AccountLoginCaseConflictException">There are several.</exception>
    public async ValueTask<AccountState?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken = default)
        => (await this.FindVerifiedAsync(loginName, password, cancellationToken).ConfigureAwait(false))?.State;

    /// <summary>Gets the identifier of an account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The identifier, if there is such an account.</returns>
    /// <exception cref="AccountLoginCaseConflictException">There are several.</exception>
    public async ValueTask<Guid?> GetIdByLoginNameAsync(string loginName, CancellationToken cancellationToken = default)
        => (await this.FindUniqueMatchAsync(loginName, cancellationToken).ConfigureAwait(false))?.Id;

    /// <summary>The answer for an unknown name takes as long as the one for a wrong password.</summary>
    private async ValueTask<Match?> FindVerifiedAsync(string loginName, string password, CancellationToken cancellationToken)
    {
        var match = await this.FindUniqueMatchAsync(loginName, cancellationToken).ConfigureAwait(false);
        return BCrypt.Net.BCrypt.Verify(password, match?.PasswordHash ?? PasswordVerificationDefaults.DummyBCryptHash) ? match : null;
    }

    private async ValueTask<Match?> FindUniqueMatchAsync(string loginName, CancellationToken cancellationToken)
    {
        var current = this.CurrentContext;
        await using var own = current is null ? this.Provider.CreateContext() : null;
        var matches = await (current?.Context ?? own!).Set<Account>().AsNoTracking()
            .Where(x => x.LoginName.ToLower() == EF.Parameter(loginName).ToLower())
            .Select(x => new Match(x.Id, x.PasswordHash, x.State, !x.IsBot && !x.IsTemplate))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (matches.Exists(x => x.IsPerson))
        {
            matches.RemoveAll(x => !x.IsPerson);
        }

        return matches.Count > 1 ? throw new AccountLoginCaseConflictException(loginName, matches.Count) : matches.FirstOrDefault();
    }

    private sealed record Match(Guid Id, string PasswordHash, AccountState State, bool IsPerson);
}
