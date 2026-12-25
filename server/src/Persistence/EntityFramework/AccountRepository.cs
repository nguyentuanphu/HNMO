// <copyright file="AccountRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Linq;
using System.Threading;
using BCrypt.Net;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Repository for accounts.
/// </summary>
internal class AccountRepository : CachingGenericRepository<Account>
{
    private readonly Func<string, string, bool> _passwordVerifier;

    /// <summary>
    /// Initializes a new instance of the <see cref="AccountRepository" /> class.
    /// </summary>
    /// <param name="repositoryProvider">The repository provider.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public AccountRepository(IContextAwareRepositoryProvider repositoryProvider, ILoggerFactory loggerFactory)
        : this(repositoryProvider, loggerFactory, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AccountRepository" /> class with an optional password verifier seam.
    /// </summary>
    /// <param name="repositoryProvider">The repository provider.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="passwordVerifier">Optional BCrypt verifier delegate for testing.</param>
    internal AccountRepository(IContextAwareRepositoryProvider repositoryProvider, ILoggerFactory loggerFactory, Func<string, string, bool>? passwordVerifier)
        : base(repositoryProvider, loggerFactory)
    {
        this._passwordVerifier = passwordVerifier ?? DefaultPasswordVerifier;
    }

    /// <inheritdoc />
    public override async ValueTask<Account?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var context = this.GetContext();
        if (context.Context is EntityDataContext { CurrentGameConfiguration: null })
        {
            return context.Context.ChangeTracker.Entries<Account>().FirstOrDefault(a => a.Entity.Id == id)?.Entity
                ?? await context.Context.Set<Account>().FirstOrDefaultAsync(a => a.Id == id, cancellationToken).ConfigureAwait(false);
        }

        (this.RepositoryProvider as ICacheAwareRepositoryProvider)?.EnsureCachesForCurrentGameConfiguration();
        await context.Context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var accountEntry = context.Context.ChangeTracker.Entries<Account>().FirstOrDefault(a => a.Entity.Id == id);
            var account = accountEntry?.Entity;
            if (account is null || accountEntry?.References.Any(reference => !reference.IsLoaded) is true)
            {
                if (account is not null)
                {
                    context.Detach(account);
                }

                var objectLoader = new AccountJsonObjectLoader((this.RepositoryProvider as CacheAwareRepositoryProvider)?.ConfigurationReferences);
                account = await objectLoader.LoadObjectAsync<Account>(id, context.Context, cancellationToken).ConfigureAwait(false);
                if (account != null && !(context.Context.Entry(account) is { } entry && entry.State != EntityState.Detached))
                {
                    context.Context.Attach(account);
                }
            }

            return account;
        }
        finally
        {
            await context.Context.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets the account by character name.
    /// </summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The account; otherwise, null.
    /// </returns>
    internal async ValueTask<DataModel.Entities.Account?> GetAccountByCharacterNameAsync(string characterName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var context = this.GetContext();
        var accountId = await context.Context.Set<Account>()
            .Where(a => a.RawCharacters.Any(c => c.Name == characterName))
            .Select(a => (Guid?)a.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (accountId is { } id)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>
    /// Gets the account by login name if the password is correct.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The account, if the password is correct. Otherwise, null.
    /// </returns>
    internal async ValueTask<DataModel.Entities.Account?> GetAccountByLoginNameAsync(string loginName, string password, CancellationToken cancellationToken = default)
    {
        using var context = this.GetContext();
        return await this.LoadAccountByLoginNameByJsonQueryAsync(loginName, password, context, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Authenticates the account by login name and password, returning minimal state data without loading the full account.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The <see cref="DataModel.Entities.AccountState"/> if credentials are valid; otherwise, null.</returns>
    internal async ValueTask<DataModel.Entities.AccountState?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken = default)
    {
        using var context = this.GetContext();
        cancellationToken.ThrowIfCancellationRequested();

        var accountInfo = await FindUniqueMatchAsync(context, loginName, cancellationToken).ConfigureAwait(false);
        if (!this.VerifyCredentials(password, accountInfo?.PasswordHash) || accountInfo is null)
        {
            return null;
        }

        return accountInfo.State;
    }

    /// <summary>
    /// Gets the account by login name.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The account, if exists. Otherwise, null.
    /// </returns>
    internal async ValueTask<DataModel.Entities.Account?> GetAccountByLoginNameAsync(string loginName, CancellationToken cancellationToken = default)
    {
        using var context = this.GetContext();
        var accountInfo = await FindUniqueMatchAsync(context, loginName, cancellationToken).ConfigureAwait(false);
        if (accountInfo != null)
        {
            return await this.GetByIdAsync(accountInfo.Id, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    private static bool DefaultPasswordVerifier(string password, string hash) =>
        BCrypt.Verify(password, hash);

    private static async ValueTask<LoginMatch?> FindUniqueMatchAsync(EntityFrameworkContextBase context, string loginName, CancellationToken cancellationToken)
    {
        if (SharedAccountHealth.IsCaseConflictLogin(loginName))
        {
            throw new AccountLoginCaseConflictException(loginName);
        }

        var normalizedLogin = loginName.ToLowerInvariant();
        var matches = await context.Context.Set<Account>()
            .Where(a => a.LoginName.ToLower() == normalizedLogin)
            .Select(a => new LoginMatch(a.Id, a.LoginName, a.PasswordHash, a.State, a.IsTemplate, a.IsBot))
            .AsNoTracking()
            .Take(4)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var liveMatches = matches.Where(m => !m.IsTemplate && !m.IsBot).ToList();
        if (liveMatches.Count > 1)
        {
            throw new AccountLoginCaseConflictException(loginName, liveMatches.Count);
        }

        if (liveMatches.Count == 1)
        {
            return liveMatches[0];
        }

        return matches.Count == 1
            ? matches[0]
            : matches.FirstOrDefault(m => string.Equals(m.LoginName, loginName, StringComparison.Ordinal));
    }

    private async ValueTask<Account?> LoadAccountByLoginNameByJsonQueryAsync(string loginName, string password, EntityFrameworkContextBase context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var accountInfo = await FindUniqueMatchAsync(context, loginName, cancellationToken).ConfigureAwait(false);
        if (!this.VerifyCredentials(password, accountInfo?.PasswordHash) || accountInfo is null)
        {
            return null;
        }

        return await this.GetByIdAsync(accountInfo.Id, cancellationToken).ConfigureAwait(false);
    }

    private sealed record LoginMatch(Guid Id, string LoginName, string PasswordHash, DataModel.Entities.AccountState State, bool IsTemplate, bool IsBot);

    private bool VerifyCredentials(string password, string? storedPasswordHash)
    {
        if (string.IsNullOrWhiteSpace(storedPasswordHash))
        {
            // Run BCrypt at default cost against a static dummy hash so missing/empty-hash accounts do not leak via timing.
            _ = this._passwordVerifier(password ?? string.Empty, PasswordVerificationDefaults.DummyBCryptHash);
            return false;
        }

        return this._passwordVerifier(password ?? string.Empty, storedPasswordHash);
    }
}