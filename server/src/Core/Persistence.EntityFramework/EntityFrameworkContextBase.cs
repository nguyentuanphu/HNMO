// <copyright file="EntityFrameworkContextBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

/// <summary>A context whose objects are stored in the database (sections 2.3 and 4.3 of the persistence-ef spec).</summary>
public abstract class EntityFrameworkContextBase : IContext, IConfigurationEditContext, ISaveBlockingContext
{
    private const int MaximumAttempts = 3;

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(10);

    /// <summary>Objects which left a context with changes which weren't saved. The next context has to save them.</summary>
    private static readonly ConditionalWeakTable<object, StrongBox<EntityState>> UnsavedStates = [];

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly IConfigurationChangeListener? _changeListener;
    private readonly ILogger _logger;
    private readonly bool _isOwner;
    private volatile bool _savesBlocked;
    private volatile bool _indeterminateCoinCommit;
    private volatile bool _lastSaveFailedBeforeCommit;
    private bool _coinCommitAttempted;
    private int _suspensions;
    private IDbContextTransaction? _edit;

    /// <summary>Initializes a new instance of the <see cref="EntityFrameworkContextBase"/> class.</summary>
    /// <param name="context">The context of the database.</param>
    /// <param name="repositoryProvider">The provider of the repositories.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="changeListener">Is told about stored changes of the configuration.</param>
    /// <param name="isOwner">If set to <c>true</c>, the context of the database is disposed with this one.</param>
    protected EntityFrameworkContextBase(DbContext context, IContextAwareRepositoryProvider repositoryProvider, ILogger logger, IConfigurationChangeListener? changeListener = null, bool isOwner = true)
    {
        this.Context = context;
        this.RepositoryProvider = repositoryProvider;
        this._logger = logger;
        this._changeListener = changeListener;
        this._isOwner = isOwner;
    }

    /// <inheritdoc />
    public bool HasChanges => this.Context.ChangeTracker.HasChanges();

    /// <inheritdoc />
    public bool SavesBlocked => this._savesBlocked;

    /// <inheritdoc />
    public bool HasIndeterminateCoinCommit => this._indeterminateCoinCommit;

    /// <inheritdoc />
    public bool LastSaveFailedBeforeCommit => this._lastSaveFailedBeforeCommit;

    /// <summary>Gets the context of the database.</summary>
    public DbContext Context { get; }

    /// <summary>Gets the provider of the repositories.</summary>
    protected IContextAwareRepositoryProvider RepositoryProvider { get; }

    /// <inheritdoc />
    public void BlockSaves() => this._savesBlocked = true;

    /// <summary>Saves the changes.</summary>
    /// <returns><c>true</c>, if they were saved.</returns>
    public bool SaveChanges()
    {
#pragma warning disable VSTHRD002 // The caller can't wait in another way. The save runs on another thread, so that it can't wait for this one.
        return !this._savesBlocked && Task.Run(() => this.SaveChangesAsync().AsTask()).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
    }

    /// <inheritdoc />
    /// <exception cref="PersistenceConflictException">The database has certainly stored nothing.</exception>
    /// <remarks>
    /// Any other error of the database means that nobody knows whether the changes were stored. During an edit of the configuration it isn't
    /// tried again, because the transaction of the edit can't go on after an error (BUG-EF-06, kept as it is).
    /// </remarks>
    public async ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        List<ConfigurationChange> changes;
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            PendingPostCommitBatch? pendingPostCommit = null;
            this._coinCommitAttempted = false;
            this._indeterminateCoinCommit = false;
            this._lastSaveFailedBeforeCommit = false;
            try
            {
                for (var attempt = 1; ; attempt++)
                {
                    if (this._savesBlocked)
                    {
                        return false;
                    }

                    this._lastSaveFailedBeforeCommit = false;
                    try
                    {
                        (changes, pendingPostCommit) = await this.SaveOnceAsync(this._edit is null, cancellationToken).ConfigureAwait(false);
                        break;
                    }
                    catch (Exception ex) when (attempt < MaximumAttempts && this._edit is null && !this._coinCommitAttempted && SaveErrors.IsTransient(ex))
                    {
                        this._logger.LogDebug(ex, "The save failed in attempt {Attempt} and is tried again.", attempt);
                        await Task.Delay(RetryDelay * attempt, cancellationToken).ConfigureAwait(false);
                    }
                }

                await this.EndEditAsync(cancellationToken, pendingPostCommit).ConfigureAwait(false);
                pendingPostCommit = null;
            }
            finally
            {
                pendingPostCommit?.Restore();
            }
        }
        finally
        {
            this._lock.Release();
        }

        await this.PublishAsync(changes).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The origins are stored by the same transaction, and a save with them isn't tried again (BUG-EF-06, kept as it is). An item which has
    /// an origin already keeps it.
    /// </remarks>
    public virtual async ValueTask<bool> SaveChangesWithItemOriginsAsync(IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken = default)
        => origins.Count == 0
            ? await this.SaveChangesAsync(cancellationToken).ConfigureAwait(false)
            : await this.SaveInTransactionAsync(null, () => this.AddOriginsAsync(origins, cancellationToken), cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public virtual async ValueTask<bool> SavePairAtomicallyAsync(IContext other, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other is not EntityFrameworkContextBase otherEf)
        {
            throw new NotSupportedException("Atomic two-context saves require matching Entity Framework contexts.");
        }

        if (ReferenceEquals(this, otherEf))
        {
            return await this.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!this.Context.Database.IsRelational() || !otherEf.Context.Database.IsRelational())
        {
            throw new NotSupportedException("Atomic two-context saves require a relational database provider.");
        }

        // Acquire context locks in deterministic order to avoid deadlocks.
        var (firstLock, secondLock) = this.Context.ContextId.InstanceId.CompareTo(otherEf.Context.ContextId.InstanceId) <= 0
            ? (this._lock, otherEf._lock)
            : (otherEf._lock, this._lock);

        await firstLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await secondLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (this._savesBlocked || otherEf._savesBlocked)
                {
                    return false;
                }

                var otherConnection = otherEf.Context.Database.GetDbConnection();
                if (otherConnection.State != ConnectionState.Closed)
                {
                    throw new NotSupportedException("Atomic two-context saves require the partner connection to be closed before enlisting in the shared transaction.");
                }

                // Capture the full connection string before swapping: SetDbConnection disposes the partner's owned connection.
                var otherConnectionString = otherEf.Context.Database.GetConnectionString() ?? otherConnection.ConnectionString;
                this._indeterminateCoinCommit = false;
                otherEf._indeterminateCoinCommit = false;
                this._lastSaveFailedBeforeCommit = false;
                otherEf._lastSaveFailedBeforeCommit = false;
                IDbContextTransaction transaction;
                try
                {
                    transaction = await this.Context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    this._lastSaveFailedBeforeCommit = true;
                    otherEf._lastSaveFailedBeforeCommit = true;
                    throw;
                }

                await using var ownedTransaction = transaction;
                var sharedConnection = this.Context.Database.GetDbConnection();
                var dbTransaction = ownedTransaction.GetDbTransaction();
                var connectionSwapped = false;
                PendingPostCommitBatch? selfPostCommit = null;
                PendingPostCommitBatch? otherPostCommit = null;
                var committed = false;
                var txCommitAttempted = false;
                var coinCommitAttempted = false;
                try
                {
                    (_, selfPostCommit) = await this.SaveOnceAsync(false, cancellationToken).ConfigureAwait(false);

                    AttachSharedConnection(otherEf.Context.Database, sharedConnection);
                    connectionSwapped = true;
                    await otherEf.Context.Database.UseTransactionAsync(dbTransaction, cancellationToken).ConfigureAwait(false);
                    (_, otherPostCommit) = await otherEf.SaveOnceAsync(false, cancellationToken).ConfigureAwait(false);

                    coinCommitAttempted = (selfPostCommit?.HasChanges is true) || (otherPostCommit?.HasChanges is true);
                    txCommitAttempted = true;
                    await ownedTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    committed = true;
                    selfPostCommit?.Commit();
                    otherPostCommit?.Commit();
                    this.Context.ChangeTracker.AcceptAllChanges();
                    otherEf.Context.ChangeTracker.AcceptAllChanges();
                    return true;
                }
                catch (Exception ex) when (SaveErrors.IsRejected(ex))
                {
                    await TryRollbackPreservingOriginalAsync(ownedTransaction, this._logger, ex, "rejected atomic trade save").ConfigureAwait(false);
                    throw new PersistenceConflictException("The database rejected the atomic trade save.", ex);
                }
                catch (Exception originalEx)
                {
                    if (!txCommitAttempted)
                    {
                        this._lastSaveFailedBeforeCommit = true;
                        otherEf._lastSaveFailedBeforeCommit = true;
                    }
                    else if (coinCommitAttempted)
                    {
                        this._indeterminateCoinCommit = true;
                        otherEf._indeterminateCoinCommit = true;
                    }

                    await TryRollbackPreservingOriginalAsync(ownedTransaction, this._logger, originalEx, "atomic trade save error").ConfigureAwait(false);
                    throw;
                }
                finally
                {
                    if (!committed)
                    {
                        selfPostCommit?.Restore();
                        otherPostCommit?.Restore();
                    }

                    if (connectionSwapped)
                    {
                        try
                        {
                            await otherEf.Context.Database.UseTransactionAsync(null, CancellationToken.None).ConfigureAwait(false);
                        }
                        finally
                        {
                            RestorePartnerConnection(otherEf.Context.Database, otherConnectionString);
                        }
                    }
                }
            }
            finally
            {
                secondLock.Release();
            }
        }
        finally
        {
            firstLock.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>The database gives the state of the first request to all of them.</remarks>
    public async ValueTask<TResult> InReadSnapshotAsync<TResult>(Func<ValueTask<TResult>> action, CancellationToken cancellationToken = default)
    {
        if (this.Context.Database.CurrentTransaction is not null)
        {
            return await action().ConfigureAwait(false);
        }

        await using var transaction = await this.Context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        var result = await action().ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">There is already an edit.</exception>
    public async ValueTask BeginConfigurationEditAsync(CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._edit is not null)
            {
                throw new InvalidOperationException("The context has already begun an edit of the configuration.");
            }

            this._edit = await this.Context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>What is saved during the pause isn't told later.</remarks>
    public IDisposable SuspendChangeNotifications()
    {
        Interlocked.Increment(ref this._suspensions);
        return new Suspension(this);
    }

    /// <inheritdoc />
    /// <remarks>What belongs to the object leaves with it.</remarks>
    public bool Detach(object item)
    {
        var hadChanges = false;
        AggregateParts.Change(this.Context, item, entry =>
        {
            hadChanges |= entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted;
            Leave(entry, EntityState.Detached);
        });
        return hadChanges;
    }

    /// <inheritdoc />
    /// <remarks>An object which was deleted in this context isn't deleted anymore. Everything it refers to comes with it.</remarks>
    public void Attach(object item) => this.Attach(item, null, EntityState.Unchanged);

    /// <inheritdoc />
    public void RestoreDeleted(object item)
    {
        foreach (var entry in AggregateParts.GetEntries(this.Context, item))
        {
            if (UnsavedStates.Remove(entry.Entity, out var unsaved))
            {
                entry.State = unsaved.Value;
            }
            else if (entry.State is EntityState.Deleted)
            {
                entry.State = EntityState.Modified;
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// The former owner would bring everything else it has. The reference to it is only put back if the context knows it, because the next look
    /// for changes would find it again.
    /// </remarks>
    public void AttachWithoutParent(object item)
    {
        var link = this.Context.Model.FindEntityType(item.GetType())?.GetNavigations()
            .FirstOrDefault(x => x.PropertyInfo is { } property && Attribute.IsDefined(property, typeof(IsLinkToParentAttribute)));
        this.Attach(item, link, EntityState.Modified);
    }

    /// <inheritdoc />
    public T CreateNew<T>(params object?[] args)
        where T : class
        => (T)this.CreateNew(typeof(T), args);

    /// <inheritdoc />
    public object CreateNew(Type type, params object?[] args) => this.Add(typeof(EntityFrameworkContextBase).Assembly.CreateNew(type, args));

    /// <inheritdoc />
    /// <exception cref="ArgumentException">The identifier is empty, or an object of this type has none.</exception>
    public object CreateNewWithId(Type type, Guid id)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("The identifier is empty.", nameof(id));
        }

        if (typeof(EntityFrameworkContextBase).Assembly.CreateNew(type) is not IIdentifiable item)
        {
            throw new ArgumentException($"An object of the type {type} can't get an identifier.", nameof(type));
        }

        item.Id = id;
        return this.Add(item);
    }

    /// <inheritdoc />
    /// <remarks>What belongs to the object is deleted with it, but only what is in the memory, and never a definition which others use too.</remarks>
    public ValueTask<bool> DeleteAsync<T>(T obj)
        where T : class
    {
        if (!this.IsSupporting(obj.GetType()))
        {
            return ValueTask.FromResult(false);
        }

        AggregateParts.Change(this.Context, obj, entry => Leave(entry, EntityState.Deleted));
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public async ValueTask<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default)
        where T : class
        => (T?)await this.GetByIdAsync(id, typeof(T), cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default)
    {
        using var usage = this.RepositoryProvider.ContextStack.UseContext(this);
        return await this.GetRepository(type).GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default)
        where T : class
        => (await this.GetAsync(typeof(T), cancellationToken).ConfigureAwait(false)).Cast<T>();

    /// <inheritdoc />
    public async ValueTask<IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default)
    {
        using var usage = this.RepositoryProvider.ContextStack.UseContext(this);
        return await this.GetRepository(type).GetAllAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public bool IsSupporting(Type type)
        => typeof(EntityFrameworkContextBase).Assembly.GetPersistentTypeOf(type) is { } stored && this.Context.Model.FindEntityType(stored) is not null;

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Attaches <paramref name="sharedConnection"/> to a partner context without transferring ownership so it is never disposed by the partner.</summary>
    /// <param name="partnerDatabase">The partner database facade.</param>
    /// <param name="sharedConnection">The primary context's open connection.</param>
    internal static void AttachSharedConnection(Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade partnerDatabase, System.Data.Common.DbConnection sharedConnection)
        => partnerDatabase.SetDbConnection(sharedConnection, contextOwnsConnection: false);

    /// <summary>Detaches the shared connection (without disposing it) and restores the partner context's connection string so EF lazily creates a fresh owned connection.</summary>
    /// <param name="partnerDatabase">The partner database facade.</param>
    /// <param name="originalConnectionString">The partner's original connection string captured before swapping.</param>
    internal static void RestorePartnerConnection(Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade partnerDatabase, string? originalConnectionString)
    {
        partnerDatabase.SetDbConnection(null, contextOwnsConnection: false);
        if (!string.IsNullOrEmpty(originalConnectionString))
        {
            partnerDatabase.SetConnectionString(originalConnectionString);
        }
    }

    /// <summary>Rolls back <paramref name="transaction"/> without masking <paramref name="originalException"/> if rollback fails.</summary>
    /// <param name="transaction">The transaction to roll back.</param>
    /// <param name="logger">The logger receiving any rollback failure warning.</param>
    /// <param name="originalException">The original failure being preserved.</param>
    /// <param name="operationDescription">A short description of the failed operation.</param>
    /// <returns>The task.</returns>
    internal static async Task TryRollbackPreservingOriginalAsync(
        IDbContextTransaction transaction,
        ILogger logger,
        Exception originalException,
        string operationDescription)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Preserve the original failure when rollback also fails.
        catch (Exception rollbackException)
#pragma warning restore CA1031
        {
            logger.LogWarning(
                rollbackException,
                "Rollback failed after {Operation}; preserving original error ({OriginalType}: {OriginalMessage}).",
                operationDescription,
                originalException.GetType().Name,
                originalException.Message);
        }
    }

    /// <summary>Saves the changes together with other statements, all or nothing. It isn't tried again.</summary>
    /// <param name="prepare">Runs before the changes are saved. If it gives <c>false</c>, nothing is saved.</param>
    /// <param name="complete">Runs after the changes were sent.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if everything was saved.</returns>
    /// <exception cref="PersistenceConflictException">The database has certainly stored nothing.</exception>
    /// <remarks>The objects only count as saved after the database has stored everything. An open edit ends with it.</remarks>
    protected async ValueTask<bool> SaveInTransactionAsync(Func<Task<bool>>? prepare, Func<Task> complete, CancellationToken cancellationToken)
    {
        List<ConfigurationChange> changes;
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._savesBlocked)
            {
                return false;
            }

            this._indeterminateCoinCommit = false;
            this._lastSaveFailedBeforeCommit = false;
            IDbContextTransaction? transaction = null;
            if (this._edit is null)
            {
                try
                {
                    transaction = await this.Context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    this._lastSaveFailedBeforeCommit = true;
                    throw;
                }
            }

            await using var ownedTransaction = transaction;
            PendingPostCommitBatch? pendingPostCommit = null;
            var committed = false;
            var txCommitAttempted = false;
            var coinCommitAttempted = false;
            try
            {
                if (prepare is not null && !await prepare().ConfigureAwait(false))
                {
                    return false;
                }

                (changes, pendingPostCommit) = await this.SaveOnceAsync(false, cancellationToken).ConfigureAwait(false);
                await complete().ConfigureAwait(false);
                if (ownedTransaction is not null)
                {
                    coinCommitAttempted = pendingPostCommit?.HasChanges is true;
                    txCommitAttempted = true;
                    await ownedTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    committed = true;
                    pendingPostCommit?.Commit();
                    this.Context.ChangeTracker.AcceptAllChanges();
                }
                else
                {
                    coinCommitAttempted = pendingPostCommit?.HasChanges is true;
                    txCommitAttempted = true;
                    await this.EndEditAsync(cancellationToken, pendingPostCommit).ConfigureAwait(false);
                    committed = true;
                }
            }
            catch (Exception ex) when (ex is not PersistenceConflictException && SaveErrors.IsRejected(ex))
            {
                throw new PersistenceConflictException("The database has rejected the changes.", ex);
            }
            catch
            {
                if (!txCommitAttempted)
                {
                    this._lastSaveFailedBeforeCommit = true;
                }
                else if (coinCommitAttempted)
                {
                    this._indeterminateCoinCommit = true;
                }

                throw;
            }
            finally
            {
                if (!committed)
                {
                    pendingPostCommit?.Restore();
                }
            }
        }
        finally
        {
            this._lock.Release();
        }

        await this.PublishAsync(changes).ConfigureAwait(false);
        return true;
    }

    /// <summary>Releases what the context holds.</summary>
    /// <param name="disposing">If set to <c>true</c>, the context is disposed by its owner.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
        {
            return;
        }

        // Without a save before, the database takes everything back.
        this._edit?.Dispose();
        this._edit = null;
        if (this._isOwner)
        {
            this.Context.Dispose();
        }
    }

    /// <summary>Validates tracked entities immediately before a save begins. Any exception marks the failure as pre-commit.</summary>
    protected virtual void ValidateBeforeSave()
    {
    }

    /// <summary>Lets an object leave the context, and remembers what wasn't saved.</summary>
    private static void Leave(EntityEntry entry, EntityState state)
    {
        if (entry.State is EntityState.Added or EntityState.Modified)
        {
            UnsavedStates.AddOrUpdate(entry.Entity, new(entry.State));
        }

        // The database doesn't have a new object, so that there's nothing to delete.
        entry.State = entry.State is EntityState.Added ? EntityState.Detached : state;
    }

    private static bool IsConnectionRefused(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.ConnectionRefused })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Stores the origins of new items.</summary>
    /// <param name="origins">The origins.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    /// <remarks>The database can't store the character with the code 0.</remarks>
    private async Task AddOriginsAsync(IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken)
    {
        foreach (var origin in origins)
        {
            await this.Context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO hnmo.item_origin (serial, source_kind, source_detail, map_name, monster_name, admin_user, gift_id, reason, owner_account, owner_character, created_at_utc, item_group, item_number, item_level, item_name)
                 VALUES ({origin.Serial}, {Clean(origin.SourceKind)}, {Clean(origin.SourceDetail)}, {Clean(origin.MapName)}, {Clean(origin.MonsterName)}, {Clean(origin.AdminUser)}, {origin.GiftId}, {Clean(origin.Reason)}, {Clean(origin.OwnerAccount)}, {Clean(origin.OwnerCharacter)}, {origin.CreatedAtUtc.ToUniversalTime()}, {origin.Group}, {origin.Number}, {origin.Level}, {Clean(origin.ItemName)})
                 ON CONFLICT (serial) DO NOTHING
                 """,
                cancellationToken).ConfigureAwait(false);
        }

        static string? Clean(string? text) => text?.Replace("\0", string.Empty, StringComparison.Ordinal);
    }

    private object Add(object item)
    {
        // Only this object. The context would add everything else which it finds there as new, too.
        this.Context.Entry(item).State = EntityState.Added;
        return item;
    }

    private void Attach(object item, INavigation? parentLink, EntityState state)
    {
        var entry = this.Context.Entry(item);
        if (entry.State is EntityState.Detached)
        {
            var parent = parentLink?.PropertyInfo!.GetValue(item);
            parentLink?.PropertyInfo!.SetValue(item, null);
            this.Context.Attach(item);
            entry.State = state;
            if (parent is not null && this.Context.Entry(parent).State is not EntityState.Detached)
            {
                parentLink!.PropertyInfo!.SetValue(item, parent);
            }
        }

        this.RestoreDeleted(item);
    }

    private IRepository GetRepository(Type type) => this.RepositoryProvider.GetRepository(type) ?? throw new RepositoryNotFoundException(type);

    /// <summary>Ends an open edit. Only now its objects are the ones of the database.</summary>
    private async ValueTask EndEditAsync(CancellationToken cancellationToken, PendingPostCommitBatch? pendingPostCommit = null)
    {
        if (this._edit is { } edit)
        {
            this._coinCommitAttempted = pendingPostCommit?.HasChanges is true;
            try
            {
                await edit.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!SaveErrors.IsRejected(ex))
            {
                if (this._coinCommitAttempted)
                {
                    this._indeterminateCoinCommit = true;
                }

                throw;
            }

            this._edit = null;
            pendingPostCommit?.Commit();
            this.Context.ChangeTracker.AcceptAllChanges();
            await edit.DisposeAsync().ConfigureAwait(false);
        }
        else
        {
            pendingPostCommit?.Commit();
        }
    }

    private async ValueTask<(List<ConfigurationChange> Changes, PendingPostCommitBatch? PostCommit)> SaveOnceAsync(bool isStoredAtOnce, CancellationToken cancellationToken)
    {
        try
        {
            this.ValidateBeforeSave();
        }
        catch
        {
            this._lastSaveFailedBeforeCommit = true;
            throw;
        }

        var changes = this.CollectChanges();
        var isRelational = this.Context.Database.IsRelational();
        var pendingCoinDeltas = isRelational
            ? AccountCoinDeltaHelper.CollectAndDetachCoinProperties(this.Context.ChangeTracker)
            : [];
        var pendingGrantMarks = isRelational
            ? CashShopCoinGrantGuardHelper.CollectAndDetachAppliedGrants(this.Context.ChangeTracker)
            : [];

        if (pendingCoinDeltas.Count == 0 && pendingGrantMarks.Count == 0)
        {
            var isOpened = false;
            if (isRelational
                && this.Context.Database.CurrentTransaction is null
                && this.Context.ChangeTracker.HasChanges()
                && this.Context.Database.GetDbConnection().State != ConnectionState.Open)
            {
                try
                {
                    await this.Context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                    isOpened = true;
                }
                catch
                {
                    this._lastSaveFailedBeforeCommit = true;
                    throw;
                }
            }

            try
            {
                await this.Context.SaveChangesAsync(isStoredAtOnce, cancellationToken).ConfigureAwait(false);
                return (changes, null);
            }
            catch (Exception ex) when (SaveErrors.IsRejected(ex))
            {
                var objects = string.Join(", ", (ex as DbUpdateException)?.Entries.Select(x => $"{x.Metadata.ClrType.Name} {(x.Entity as IIdentifiable)?.Id} ({x.State})") ?? []);
                this._logger.LogWarning(ex, "The database has rejected the changes. Objects: {Objects}", objects);
                throw new PersistenceConflictException($"The database has rejected the changes. Objects: {objects}", ex);
            }
            catch (Exception ex) when (IsConnectionRefused(ex))
            {
                this._lastSaveFailedBeforeCommit = true;
                throw;
            }
            finally
            {
                if (isOpened)
                {
                    await this.Context.Database.CloseConnectionAsync().ConfigureAwait(false);
                }
            }
        }

        var existingTransaction = this.Context.Database.CurrentTransaction;
        IDbContextTransaction? localTransaction = null;
        var settledOrHandedOff = false;
        try
        {
            if (existingTransaction is null)
            {
                localTransaction = await this.Context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            }

            var activeTransaction = existingTransaction ?? localTransaction!;
            await this.Context.SaveChangesAsync(false, cancellationToken).ConfigureAwait(false);
            CashShopCoinGrantGuardHelper.PendingGrantMarkBatch? grantBatch = null;
            if (pendingGrantMarks.Count > 0)
            {
                await CashShopCoinGrantGuardHelper.ExecuteMarksAsync(this.Context, pendingGrantMarks, activeTransaction, cancellationToken).ConfigureAwait(false);
                grantBatch = new CashShopCoinGrantGuardHelper.PendingGrantMarkBatch(pendingGrantMarks);
            }

            AccountCoinDeltaHelper.PendingCoinDeltaBatch? coinBatch = null;
            if (pendingCoinDeltas.Count > 0)
            {
                var returnedBalances = await AccountCoinDeltaHelper.ExecuteDeltasAsync(this.Context, pendingCoinDeltas, activeTransaction, cancellationToken).ConfigureAwait(false);
                coinBatch = new AccountCoinDeltaHelper.PendingCoinDeltaBatch(pendingCoinDeltas, returnedBalances);
            }

            var batch = new PendingPostCommitBatch(coinBatch, grantBatch);
            if (localTransaction is not null)
            {
                this._coinCommitAttempted = true;
                await localTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                batch.Commit();
                settledOrHandedOff = true;
                if (isStoredAtOnce)
                {
                    this.Context.ChangeTracker.AcceptAllChanges();
                }

                return (changes, null);
            }

            // Caller owns the transaction: keep coin/grant state detached until the caller commits or restores it.
            settledOrHandedOff = true;
            return (changes, batch);
        }
        catch (PersistenceConflictException ex)
        {
            if (localTransaction is not null)
            {
                await TryRollbackPreservingOriginalAsync(localTransaction, this._logger, ex, "conflicted save").ConfigureAwait(false);
            }

            throw;
        }
        catch (Exception ex) when (SaveErrors.IsRejected(ex))
        {
            if (localTransaction is not null)
            {
                await TryRollbackPreservingOriginalAsync(localTransaction, this._logger, ex, "rejected save").ConfigureAwait(false);
            }

            var objects = string.Join(", ", (ex as DbUpdateException)?.Entries.Select(x => $"{x.Metadata.ClrType.Name} {(x.Entity as IIdentifiable)?.Id} ({x.State})") ?? []);
            this._logger.LogWarning(ex, "The database has rejected the changes. Objects: {Objects}", objects);
            throw new PersistenceConflictException($"The database has rejected the changes. Objects: {objects}", ex);
        }
        catch
        {
            if (this._coinCommitAttempted)
            {
                this._indeterminateCoinCommit = true;
            }
            else
            {
                this._lastSaveFailedBeforeCommit = true;
            }

            throw;
        }
        finally
        {
            if (!settledOrHandedOff)
            {
                AccountCoinDeltaHelper.RestoreModifiedState(pendingCoinDeltas);
                CashShopCoinGrantGuardHelper.RestoreModifiedState(pendingGrantMarks);
            }

            if (localTransaction is not null)
            {
                await localTransaction.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private List<ConfigurationChange> CollectChanges()
    {
        if (this._changeListener is null || Volatile.Read(ref this._suspensions) > 0)
        {
            return [];
        }

        return
        [
            .. this.Context.ChangeTracker.Entries()
                .Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && x.Entity is IIdentifiable && x.Metadata.ClrType.IsConfigurationType())
                .Select(x => new ConfigurationChange(x.State, x.Metadata.ClrType, x.Entity, this.FindOwner(x))),
        ];
    }

    /// <summary>Finds the object which has a changed one in a list, if the context knows it.</summary>
    private (object Parent, INavigationBase List)? FindOwner(EntityEntry entry)
    {
        foreach (var list in entry.Metadata.GetForeignKeys().Select(x => x.PrincipalToDependent).OfType<INavigation>().Where(x => x.IsCollection))
        {
            var key = entry.Property(list.ForeignKey.Properties[0].Name);
            if ((entry.State is EntityState.Deleted ? key.OriginalValue : key.CurrentValue) is Guid id
                && this.Context.ChangeTracker.Entries().FirstOrDefault(x => x.Metadata == list.DeclaringEntityType && x.Entity.GetId() == id) is { } parent)
            {
                return (parent.Entity, list);
            }
        }

        return null;
    }

    private async ValueTask PublishAsync(List<ConfigurationChange> changes)
    {
        foreach (var (state, type, item, owner) in changes)
        {
            var id = item.GetId();
            await (state switch
            {
                EntityState.Added => this._changeListener!.ConfigurationAddedAsync(type, id, item, owner?.Parent, owner?.List),
                EntityState.Deleted => this._changeListener!.ConfigurationRemovedAsync(type, id, owner?.Parent, owner?.List),
                _ => this._changeListener!.ConfigurationChangedAsync(type, id, item, owner?.Parent),
            }).ConfigureAwait(false);
        }
    }

    private sealed record ConfigurationChange(EntityState State, Type Type, object Item, (object Parent, INavigationBase List)? Owner);

    private sealed class PendingPostCommitBatch(
        AccountCoinDeltaHelper.PendingCoinDeltaBatch? coins,
        CashShopCoinGrantGuardHelper.PendingGrantMarkBatch? grants)
    {
        public bool HasChanges => coins is not null || grants is not null;

        public void Commit()
        {
            grants?.Commit();
            coins?.Commit();
        }

        public void Restore()
        {
            coins?.Restore();
            grants?.Restore();
        }
    }

    private sealed class Suspension(EntityFrameworkContextBase owner) : IDisposable
    {
        private int _isDisposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._isDisposed, 1) == 0)
            {
                Interlocked.Decrement(ref owner._suspensions);
            }
        }
    }
}
