// <copyright file="AccountDataSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>
/// Implementation of a <see cref="IDataSource{Account}"/>.
/// </summary>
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

    /// <inheritdoc />
    protected override IReadOnlyDictionary<Type, Func<Account, IEnumerable>> TypeToEnumerables => Enumerables;

    /// <inheritdoc />
    protected override async ValueTask<IContext> CreateNewContextAsync()
    {
        var gameConfiguration = await this._gameConfigurationSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);
        return this._sharedPersistence.CreateNewPlayerContext(gameConfiguration);
    }
}