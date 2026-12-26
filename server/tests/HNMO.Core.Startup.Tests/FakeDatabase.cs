// <copyright file="FakeDatabase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;

/// <summary>A database in memory which can be missing, away or broken.</summary>
internal sealed class FakeDatabase : IMigratableDatabaseContextProvider, IInterruptedRestoreRecovery
{
    private readonly InMemoryPersistenceContextProvider _memory = new();

    /// <summary>Gets what happened, one after the other.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>Gets every startup step in order, including checks and restore recovery.</summary>
    public List<string> Sequence { get; } = [];

    /// <summary>Gets or sets an error thrown by <see cref="RecoverInterruptedRestoreAsync"/>.</summary>
    public Exception? RecoveryError { get; set; }

    /// <inheritdoc />
    public IReadOnlyList<InterruptedRestoreNotice> Notices { get; } = [];

    /// <summary>Gets or sets a value indicating whether there is a database.</summary>
    public bool Exists { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether nothing can be read.</summary>
    public bool IsBroken { get; set; }

    /// <summary>Gets or sets a value indicating whether no migration waits.</summary>
    public bool IsUpToDate { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the setting allows migrations.</summary>
    public bool UpdatesItself { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether something else has made the database.</summary>
    public bool IsUnknown { get; set; }

    /// <summary>Gets or sets how many checks fail before the database can be reached.</summary>
    public int FailedChecks { get; set; }

    /// <summary>Gets or sets the number of checks.</summary>
    public int Checks { get; set; }

    /// <inheritdoc />
    public IRepositoryProvider RepositoryProvider => this._memory.RepositoryProvider;

    /// <inheritdoc />
    public IContext CreateNewContext() => this._memory.CreateNewContext();

    /// <inheritdoc />
    public IContext CreateNewContext(GameConfiguration gameConfiguration) => this._memory.CreateNewContext(gameConfiguration);

    /// <inheritdoc />
    public IConfigurationContext CreateNewConfigurationContext() => this.IsBroken ? throw new InvalidOperationException("Broken.") : this._memory.CreateNewConfigurationContext();

    /// <inheritdoc />
    public IContext CreateNewTradeContext() => this._memory.CreateNewTradeContext();

    /// <inheritdoc />
    public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => this._memory.CreateNewPlayerContext(gameConfiguration);

    /// <inheritdoc />
    public IFriendServerContext CreateNewFriendServerContext() => this._memory.CreateNewFriendServerContext();

    /// <inheritdoc />
    public IGuildServerContext CreateNewGuildContext() => this._memory.CreateNewGuildContext();

    /// <inheritdoc />
    public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null) => this._memory.CreateNewTypedContext(editType, useCache, gameConfiguration);

    /// <inheritdoc />
    public Task RecoverInterruptedRestoreAsync(CancellationToken cancellationToken = default)
    {
        this.Sequence.Add("recover");
        return this.RecoveryError is { } error ? Task.FromException(error) : Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> DatabaseExistsAsync(CancellationToken cancellationToken = default)
    {
        this.Sequence.Add("exists");
        return Task.FromResult(this.Exists);
    }

    /// <inheritdoc />
    public Task<bool> IsDatabaseUpToDateAsync(CancellationToken cancellationToken = default) => Task.FromResult(this.IsUpToDate);

    /// <inheritdoc />
    public Task ApplyAllPendingUpdatesAsync(CancellationToken cancellationToken = default)
    {
        this.Calls.Add("update");
        this.Sequence.Add("update");
        return this.IsUnknown ? Task.FromException(new UnknownDatabaseException("other")) : Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task WaitForUpdatedDatabaseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <inheritdoc />
    public Task<bool> CanConnectToDatabaseAsync(CancellationToken cancellationToken = default)
    {
        this.Sequence.Add("canConnect");
        return Task.FromResult(this.Checks++ >= this.FailedChecks);
    }

    /// <inheritdoc />
    public Task<bool> ShouldDoAutoSchemaUpdateAsync(CancellationToken cancellationToken = default) => Task.FromResult(this.UpdatesItself);

    /// <inheritdoc />
    public Task<IDisposable> ReCreateDatabaseAsync(bool recreate = true)
    {
        this.Calls.Add("recreate");
        this.Sequence.Add("recreate");
        this.Exists = true;
        return this._memory.ReCreateDatabaseAsync(recreate);
    }

    /// <inheritdoc />
    public void ResetCache() => this._memory.ResetCache();
}
