// <copyright file="AccountDataSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>
/// Implementation of a <see cref="IDataSource{Account}"/> for the editor of an account with its characters, storages and items.
/// </summary>
/// <remarks>
/// It holds the account of this program's own season: its characters, vault, items and stats. The accounts themselves
/// (login name, password, e-mail, state, coins) belong to all seasons and are kept in the shared database. In the
/// Season 6.3 program both are the same database; the other seasons have their own one, with their own ids.
/// </remarks>
public sealed class AccountDataSource : DataSourceBase<Account>
{
    private static readonly IReadOnlyDictionary<Type, Func<Account, IEnumerable>> Enumerables = new Dictionary<Type, Func<Account, IEnumerable>>
    {
        { typeof(Account), a => Enumerable.Repeat(a, 1) },
        { typeof(Character), a => a.Characters },
        { typeof(ItemStorage), a => a.Characters.Select(c => c.Inventory).Concat(Enumerable.Repeat(a.Vault, 1)).Where(i => i is not null) },
        { typeof(Item), a => a.Characters.SelectMany(c => c.Inventory?.Items ?? Enumerable.Empty<Item>()).Concat(a.Vault?.Items ?? Enumerable.Empty<Item>()) },
        { typeof(StatAttribute), a => a.Characters.SelectMany(c => c.Attributes) },
        { typeof(LetterHeader), a => a.Characters.SelectMany(c => c.Letters) },
        { typeof(SkillEntry), a => a.Characters.SelectMany(c => c.LearnedSkills) },
        { typeof(CharacterQuestState), a => a.Characters.SelectMany(c => c.QuestStates) },
        { typeof(QuestMonsterKillRequirementState), a => a.Characters.SelectMany(c => c.QuestStates).SelectMany(q => q.RequirementStates) },
        { typeof(CharacterTimedEffect), a => a.Characters.SelectMany(c => c.TimedEffects) },
    }.AsReadOnly();

    private readonly IDataSource<GameConfiguration> _gameConfigurationSource;
    private readonly ISharedPersistenceContextProvider _sharedPersistence;

    /// <summary>
    /// Initializes a new instance of the <see cref="AccountDataSource"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="persistenceContextProvider">The persistence context provider.</param>
    /// <param name="gameConfigurationSource">The game configuration source.</param>
    /// <param name="sharedPersistence">Optional shared persistence provider targeting the shared <c>hnmo</c> DB.</param>
    public AccountDataSource(
        ILogger<DataSourceBase<Account>> logger,
        IPersistenceContextProvider persistenceContextProvider,
        IDataSource<GameConfiguration> gameConfigurationSource,
        ISharedPersistenceContextProvider? sharedPersistence = null)
        : base(logger, persistenceContextProvider)
    {
        this._gameConfigurationSource = gameConfigurationSource;
        this._sharedPersistence = SharedPersistenceResolver.Resolve(persistenceContextProvider, sharedPersistence);
    }

    /// <summary>Gets the game configuration source used by this account data source.</summary>
    public IDataSource<GameConfiguration> GameConfigurationSource => this._gameConfigurationSource;

    /// <summary>Gets the persistence context provider used by this account data source.</summary>
    public IPersistenceContextProvider PersistenceContextProvider => this.ContextProvider;

    /// <summary>
    /// Gets a value indicating whether the accounts which all seasons share are in another database than the characters
    /// of this season (Season 9, Arena and Classic).
    /// </summary>
    public bool HasSeparateSharedAccounts => SharedPersistenceResolver.IsSeparateProvider(this.ContextProvider, this._sharedPersistence);

    /// <summary>Creates a context for the accounts of this season. The caller disposes it.</summary>
    /// <returns>The new context.</returns>
    public async ValueTask<IPlayerContext> CreateSeasonContextAsync()
        => this.ContextProvider.CreateNewPlayerContext(await this._gameConfigurationSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false));

    /// <summary>Finds the id which an account has in this season's own database.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The id; <see langword="null"/>, when the account never entered this season.</returns>
    public async ValueTask<Guid?> FindSeasonAccountIdAsync(string loginName, CancellationToken cancellationToken = default)
    {
        using var context = await this.CreateSeasonContextAsync().ConfigureAwait(false);
        return (await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false))?.GetId();
    }

    /// <summary>Reads the values of an account which belong to all seasons.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The shared values; <see langword="null"/>, when there is no shared account of that name.</returns>
    public async ValueTask<SharedAccount?> FindSharedAccountAsync(string loginName, CancellationToken cancellationToken = default)
    {
        if (this._sharedPersistence is ISharedAccountStore store)
        {
            return await store.FindAsync(loginName, cancellationToken).ConfigureAwait(false);
        }

        using var context = await this.CreateSharedContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false) is { } account
            ? new SharedAccount(account.LoginName, account.PasswordHash, account.SecurityCode, account.EMail, account.State, account.LanguageIsoCode, account.ChatBanUntil, CoinBalances.Of(account))
            : null;
    }

    /// <inheritdoc />
    protected override IReadOnlyDictionary<Type, Func<Account, IEnumerable>> TypeToEnumerables => Enumerables;

    /// <summary>Creates a context of the database with the accounts of all seasons.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The context; the caller disposes it.</returns>
    public async ValueTask<IPlayerContext> CreateSharedContextAsync(CancellationToken cancellationToken = default)
        => this._sharedPersistence.CreateSharedPlayerContext(await this._gameConfigurationSource.GetOwnerUnlessSharedHostAsync(cancellationToken).ConfigureAwait(false));

    /// <inheritdoc />
    protected override async ValueTask<IContext> CreateNewContextAsync()
        => this.HasSeparateSharedAccounts
            ? await this.CreateSeasonContextAsync().ConfigureAwait(false)
            : await this.CreateSharedContextAsync().ConfigureAwait(false);
}