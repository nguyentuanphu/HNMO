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
/// They are in the season's own database. The login, its state and its e-mail belong to the shared database; when that is
/// another one, the fields are taken over when the account is loaded, and <see cref="SaveSharedFieldsAsync"/> writes them there.
/// The list of all accounts and new accounts use <see cref="CreateSharedContextAsync"/>.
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

    /// <summary>Gets a value indicating whether the accounts are shared in another database than the characters of this season.</summary>
    public bool HasSeparateSharedDatabase => SharedPersistenceResolver.IsSeparateProvider(this.ContextProvider, this._sharedPersistence);

    /// <inheritdoc />
    protected override IReadOnlyDictionary<Type, Func<Account, IEnumerable>> TypeToEnumerables => Enumerables;

    /// <summary>Creates a context of the database with the accounts of all seasons.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The context; the caller disposes it.</returns>
    public async ValueTask<IPlayerContext> CreateSharedContextAsync(CancellationToken cancellationToken = default)
        => this._sharedPersistence.CreateSharedPlayerContext(await this._gameConfigurationSource.GetOwnerUnlessSharedHostAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Writes the changed fields which the shared database owns, before the season's own database is saved. Without this, the
    /// next login would take the old ones back.
    /// </summary>
    /// <param name="account">The account of the season's own database.</param>
    /// <param name="before">The fields when the account was loaded.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async ValueTask SaveSharedFieldsAsync(Account account, SharedAccountFields before, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(before);
        var now = SharedAccountFields.Of(account);
        if (now == before || !this.HasSeparateSharedDatabase)
        {
            return;
        }

        using var context = await this.CreateSharedContextAsync(cancellationToken).ConfigureAwait(false);
        if (await context.GetAccountByLoginNameAsync(account.LoginName, cancellationToken).ConfigureAwait(false) is not { } shared)
        {
            if (account.IsBot || account.IsTemplate)
            {
                return;
            }

            throw new InvalidOperationException($"The shared account list has no account '{account.LoginName}', so nothing was saved. / Danh sách tài khoản chung không có tài khoản '{account.LoginName}', nên chưa lưu gì cả.");
        }

        now.WriteChanges(before, shared);
        if (context.HasChanges && !await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The shared account could not be saved, so nothing was saved. / Không lưu được tài khoản chung, nên chưa lưu gì cả.");
        }
    }

    /// <inheritdoc />
    protected override async ValueTask<IContext> CreateNewContextAsync()
    {
        if (!this.HasSeparateSharedDatabase)
        {
            return await this.CreateSharedContextAsync().ConfigureAwait(false);
        }

        return this.ContextProvider.CreateNewPlayerContext(await this._gameConfigurationSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false));
    }

    /// <inheritdoc />
    /// <remarks>The account list gives the id of the shared account; the season's own one can have another id.</remarks>
    protected override async ValueTask<Account?> LoadOwnerAsync(IContext context, Guid ownerId, CancellationToken cancellationToken)
    {
        var ownId = this.HasSeparateSharedDatabase
            ? await this.BringAccountAsync(ownerId, cancellationToken).ConfigureAwait(false)
            : ownerId;
        return await base.LoadOwnerAsync(context, ownId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Does for the editor what a login does: the season's own account gets the current fields of the shared one, and is
    /// made when the account never entered this season. It has a context of its own, because the context of this data source
    /// can hold changes which nobody saved yet.
    /// </summary>
    private async ValueTask<Guid> BringAccountAsync(Guid requestedId, CancellationToken cancellationToken)
    {
        var gameConfiguration = await this._gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        using var sharedContext = this._sharedPersistence.CreateSharedPlayerContext(gameConfiguration);
        using var ownContext = this.ContextProvider.CreateNewPlayerContext(gameConfiguration);
        var shared = await sharedContext.GetByIdAsync<Account>(requestedId, cancellationToken).ConfigureAwait(false);
        Account? own;
        if (shared is null)
        {
            // A link from the season's own data, e.g. of its chat log.
            own = await ownContext.GetByIdAsync<Account>(requestedId, cancellationToken).ConfigureAwait(false);
            shared = own is null ? null : await sharedContext.GetAccountByLoginNameAsync(own.LoginName, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            own = await ownContext.GetAccountByLoginNameAsync(shared.LoginName, cancellationToken).ConfigureAwait(false)
                ?? await ownContext.GetByIdAsync<Account>(requestedId, cancellationToken).ConfigureAwait(false);
        }

        if (shared is null)
        {
            return requestedId;
        }

        if (own is null)
        {
            own = ownContext.CreateNew<Account>();
            own.LoginName = shared.LoginName;
            own.Vault = ownContext.CreateNew<ItemStorage>();
            own.RegistrationDate = DateTime.UtcNow;
            CoinBalances.Of(shared).ApplyTo(own);
        }

        SharedAccountFields.Of(shared).WriteTo(own);
        if (ownContext.HasChanges)
        {
            await ownContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return own.GetId();
    }
}