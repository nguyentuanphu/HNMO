// <copyright file="NonCachingRepositoryProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;

/// <summary>Knows a repository for each stored type. All of them load from the database each time.</summary>
/// <param name="createContext">Creates the context for the repositories when none is used. What they load with it isn't tracked.</param>
public class NonCachingRepositoryProvider(Func<DbContext> createContext) : BaseRepositoryProvider, IContextAwareRepositoryProvider
{
    /// <inheritdoc />
    public IContextStack ContextStack { get; } = new ContextStack();

    /// <summary>Gets the loader of the configuration.</summary>
    internal JsonObjectLoader ConfigurationLoader { get; } = new GameConfigurationJsonObjectLoader();

    /// <summary>Gets the loader of everything else.</summary>
    internal JsonObjectLoader Loader { get; } = new AccountJsonObjectLoader();

    /// <summary>Creates a context for a single request.</summary>
    /// <returns>The context.</returns>
    internal DbContext CreateContext() => createContext();

    /// <summary>Gets the objects which aren't loaded again for a context.</summary>
    /// <param name="context">The context, if one is used.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Finds an object by its identifier.</returns>
    internal virtual ValueTask<Func<Guid, object?>> GetSharedObjectsAsync(EntityFrameworkContextBase? context, CancellationToken cancellationToken)
        => ValueTask.FromResult<Func<Guid, object?>>(_ => null);

    /// <inheritdoc />
    protected override void Initialize()
    {
        foreach (var type in EntityDataContext.CompleteModel.GetEntityTypes().Select(x => x.ClrType).Where(x => x.IsAssignableTo(typeof(IIdentifiable))))
        {
            this.RegisterRepository(type, this.CreateRepository(type));
        }
    }

    /// <summary>Creates the repository of a type.</summary>
    /// <param name="type">The stored type.</param>
    /// <returns>The repository.</returns>
    protected virtual IRepository CreateRepository(Type type)
        => type == typeof(GameConfiguration) ? new GenericRepository<GameConfiguration>(this, this.ConfigurationLoader)
            : type == typeof(Account) ? new AccountRepository(this, this.Loader)
            : type == typeof(LetterBody) ? new LetterBodyRepository(this, this.Loader)
            : type == typeof(GameServerDefinition) ? new GameServerDefinitionRepository(this, this.Loader)
            : (IRepository)Activator.CreateInstance(typeof(GenericRepository<>).MakeGenericType(type), this, this.Loader)!;
}
