// <copyright file="InMemoryPersistenceContextProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory;

using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>Creates the contexts whose objects are in memory.</summary>
/// <param name="changePublisher">Gets told about the configuration with each save.</param>
public class InMemoryPersistenceContextProvider(IConfigurationChangePublisher? changePublisher = null) : IMigratableDatabaseContextProvider
{
    private volatile InMemoryRepositoryProvider _repositoryProvider = new();

    /// <summary>Gets or sets the publisher which is told about the configuration with each save.</summary>
    public IConfigurationChangePublisher? ChangePublisher { get; set; } = changePublisher;

    /// <summary>Gets or sets what writes the state of a feature, which is saved together with an operation of an account. New contexts use it.</summary>
    /// <remarks>HNMO has its own store for these states, which is connected here.</remarks>
    public Action<FeatureStateWrite>? FeatureStateWriter { get; set; }

    /// <inheritdoc />
    public IRepositoryProvider RepositoryProvider => this._repositoryProvider;

    /// <inheritdoc />
    public IContext CreateNewContext() => this.CreateNewTypedContext(typeof(PlugInConfiguration), useCache: false);

    /// <inheritdoc />
    public IContext CreateNewContext(GameConfiguration gameConfiguration) => this.CreateNewContext();

    /// <inheritdoc />
    public IConfigurationContext CreateNewConfigurationContext() => new ConfigurationInMemoryContext(this._repositoryProvider);

    /// <inheritdoc />
    public IContext CreateNewTradeContext() => new InMemoryContext(this._repositoryProvider);

    /// <inheritdoc />
    public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => new PlayerInMemoryContext(this._repositoryProvider, this.FeatureStateWriter);

    /// <inheritdoc />
    public IFriendServerContext CreateNewFriendServerContext() => new FriendServerInMemoryContext(this._repositoryProvider);

    /// <inheritdoc />
    public IGuildServerContext CreateNewGuildContext() => new GuildServerInMemoryContext(this._repositoryProvider);

    /// <inheritdoc />
    public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
    {
        var context = new InMemoryContext(this._repositoryProvider);
        if (this.ChangePublisher is { } publisher)
        {
            // Nobody waits for the publisher, and its errors are ignored (section 4.3 of the spec).
            context.SavedChanges += (_, _) => _ = PublishAsync(publisher, context, editType);
        }

        return context;
    }

    /// <inheritdoc />
    public Task<bool> DatabaseExistsAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    /// <inheritdoc />
    public Task<bool> IsDatabaseUpToDateAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    /// <inheritdoc />
    public Task ApplyAllPendingUpdatesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <inheritdoc />
    public Task WaitForUpdatedDatabaseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <inheritdoc />
    public Task<bool> CanConnectToDatabaseAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    /// <inheritdoc />
    public Task<bool> ShouldDoAutoSchemaUpdateAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    /// <inheritdoc />
    /// <remarks>Contexts which exist already keep the old objects.</remarks>
    public Task<IDisposable> ReCreateDatabaseAsync(bool recreate = true)
    {
        this._repositoryProvider = new();
        return Task.FromResult<IDisposable>(new Handle());
    }

    /// <inheritdoc />
    public void ResetCache()
    {
    }

    /// <summary>Publishes each object of a type. The first error ends it.</summary>
    /// <remarks>Unconfirmed: whether the objects after an error are published.</remarks>
    private static async Task PublishAsync(IConfigurationChangePublisher publisher, IContext context, Type type)
    {
        try
        {
            foreach (var item in await context.GetAsync(type).ConfigureAwait(false))
            {
                await publisher.ConfigurationChangedAsync(type, item.GetId(), item).ConfigureAwait(false);
            }
        }
        catch
        {
            // The spec wants that errors are ignored.
        }
    }

    /// <summary>Nothing has to wait for the data in memory.</summary>
    private sealed class Handle : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
