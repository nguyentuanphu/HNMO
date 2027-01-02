// <copyright file="EntityFrameworkContextBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections;
using System.Collections.Concurrent;
using System.Data;
using System.Reflection;
using System.Threading;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;
using Nito.Disposables;
using Npgsql;

/// <summary>
/// Abstract base class for an <see cref="IContext"/> which uses an <see cref="DbContext"/>.
/// </summary>
internal class EntityFrameworkContextBase : IContext, IConfigurationEditContext, ISaveBlockingContext, ISavedMoneyContext
{
    /// <summary>
    /// The types whose objects are held by a collection of the <see cref="GameConfiguration"/>.
    /// Such an object is a root of its own and shared between its owners - a magic effect definition
    /// is used by a buff, a skill and an item definition alike - so deleting one of its owners must
    /// not walk into it and take its members along.
    /// </summary>
    private static readonly IReadOnlySet<Type> SharedConfigurationTypes = typeof(GameConfiguration)
        .GetProperties()
        .Select(property => property.PropertyType)
        .Select(GetCollectionInterface)
        .Where(collectionInterface => collectionInterface is not null)
        .Select(collectionInterface => collectionInterface!.GetGenericArguments()[0])
        .ToHashSet();

    private static readonly ConcurrentDictionary<IEntityType, IProperty?> PropertyToParentByEntityType = new();

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> AggregatePropertiesByType = new();

    private readonly bool _isOwner;

    private readonly IConfigurationChangeListener? _changeListener;

    private readonly AsyncLock _lock = new();

    private readonly ILogger _logger;

    private IDbContextTransaction? _configurationEditTransaction;

    private bool _hasFailedConfigurationEdit;

    private bool _isDisposed;

    private int _notificationSuspensions;

    private volatile bool _savesBlocked;

    /// <summary>
    /// Initializes a new instance of the <see cref="EntityFrameworkContextBase" /> class.
    /// </summary>
    /// <param name="context">The db context.</param>
    /// <param name="repositoryProvider">The repository provider.</param>
    /// <param name="isOwner">If set to <c>true</c>, this instance owns the <see cref="Context" />. That means it will be disposed when this instance will be disposed.</param>
    /// <param name="changeListener">The change listener.</param>
    /// <param name="logger">The logger.</param>
    protected EntityFrameworkContextBase(DbContext context, IContextAwareRepositoryProvider repositoryProvider, bool isOwner, IConfigurationChangeListener? changeListener, ILogger logger)
    {
        this.Context = context;
        this.RepositoryProvider = repositoryProvider;
        this._isOwner = isOwner;
        this._changeListener = changeListener;
        this._logger = logger;

        // Ensure that the model is created.
        _ = context.Model;
    }

    /// <inheritdoc />
    public bool HasChanges => this.Context.ChangeTracker.HasChanges();

    /// <inheritdoc />
    public IReadOnlyList<PendingEntityChange> GetPendingChanges()
    {
        using var l = this._lock.Lock();
        this.Context.ChangeTracker.DetectChanges();
        var changes = new List<PendingEntityChange>();
        foreach (var entry in this.Context.ChangeTracker.Entries())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            var properties = new List<PendingPropertyChange>();
            IEnumerable<PropertyEntry> candidateProperties = entry.State == EntityState.Modified
                ? entry.Properties.Where(p => p.IsModified)
                : entry.Properties;
            foreach (var property in candidateProperties)
            {
                var isSecret = property.Metadata.PropertyInfo is { } propertyInfo
                    && Attribute.IsDefined(propertyInfo, typeof(SecretAttribute), inherit: true);
                var before = entry.State == EntityState.Added ? null : property.OriginalValue;
                var after = entry.State == EntityState.Deleted ? null : property.CurrentValue;
                properties.Add(new PendingPropertyChange(
                    property.Metadata.Name,
                    isSecret ? null : before,
                    isSecret ? null : after,
                    isSecret));
            }

            if (entry.State == EntityState.Modified && properties.Count == 0)
            {
                continue;
            }

            changes.Add(new PendingEntityChange(
                entry.Metadata.ClrType.Name,
                ResolveEntityId(entry),
                entry.State.ToString(),
                properties));
        }

        return changes;
    }

    /// <inheritdoc />
    public bool SavesBlocked => this._savesBlocked;

    /// <summary>
    /// Gets the entity framework context.
    /// </summary>
    internal DbContext Context { get; }

    /// <summary>
    /// Gets the repository provider.
    /// </summary>
    protected IContextAwareRepositoryProvider RepositoryProvider { get; }

    /// <inheritdoc />
    public async ValueTask BeginConfigurationEditAsync(CancellationToken cancellationToken)
    {
        using var gate = await this._lock.LockAsync(cancellationToken).ConfigureAwait(false);
        if (!this._isOwner || this._configurationEditTransaction is not null || this.Context.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("Configuration editing requires an owned context without an existing transaction.");
        }

        this._configurationEditTransaction = await this.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        this._hasFailedConfigurationEdit = false;
    }

    /// <inheritdoc />
    public void BlockSaves() => this._savesBlocked = true;

    /// <inheritdoc />
    public async ValueTask<int?> ReadSavedMoneyAsync(DataModel.Entities.ItemStorage storage)
    {
        using var l = await this._lock.LockAsync().ConfigureAwait(false);
        return this.FindSavedMoney(storage)?.OriginalValue as int?;
    }

    /// <inheritdoc />
    public async ValueTask SetSavedMoneyAsync(DataModel.Entities.ItemStorage storage, int before, int after)
    {
        using var l = await this._lock.LockAsync().ConfigureAwait(false);
        if (this.FindSavedMoney(storage) is { } money && money.OriginalValue is int saved && saved == before)
        {
            money.OriginalValue = after;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // A player's entities can be mutated by game logic on a flow that is not serialized against
        // this save (for example item destruction on an attacker's thread during combat). Such a
        // concurrent mutation makes change detection throw while it enumerates a tracked collection.
        // The mutation is a single, quick operation, so a bounded retry lands on a stable moment
        // instead of failing the whole save - which would otherwise leave the session unpersisted and
        // roll the player back on relog.
        const int maxAttempts = 3;
        var inConfigurationEdit = this._configurationEditTransaction is not null;
        var attempt = 0;
        while (true)
        {
            attempt++;
            try
            {
                return await this.SaveChangesCoreAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < maxAttempts && !inConfigurationEdit && !this._hasFailedConfigurationEdit && IsTransientConcurrencyConflict(ex is PersistenceConflictException conflict ? conflict.InnerException! : ex))
            {
                this._logger.LogWarning(ex, "Transient concurrency conflict while saving (attempt {Attempt}/{MaxAttempts}); retrying.", attempt, maxAttempts);
                await Task.Delay(attempt * 10, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> SaveChangesWithItemOriginsAsync(IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken = default)
    {
        if (this.RefuseBlockedSave())
        {
            return false;
        }

        if (origins.Count == 0 || !this.Context.Database.IsNpgsql() || this.Context.Database.GetDbConnection() is not NpgsqlConnection conn)
        {
            if (!await this.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            if (origins.Count > 0)
            {
                await ItemTraceRegistry.RecordOriginsAsync(origins, CancellationToken.None).ConfigureAwait(false);
            }

            return true;
        }

        if (this._hasFailedConfigurationEdit)
        {
            throw new InvalidOperationException("A previous configuration edit save failed and rolled back its transaction. Begin a new configuration edit before saving again on this context.");
        }

        var ownTransaction = this._configurationEditTransaction is null;
        var transaction = this._configurationEditTransaction ?? await this.Context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var committed = false;
        var committing = false;
        List<PendingChangeNotification>? pendingNotifications = null;
        SavedChangesEventArgs? args = null;
        if (this._changeListener is { })
        {
            this.Context.SavedChanges += OnSavedChanges;
        }

        try
        {
            try
            {
                await this.Context.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken).ConfigureAwait(false);
                await PostgresItemTraceStore.WriteOriginsInTransactionAsync(
                    conn,
                    (NpgsqlTransaction)transaction.GetDbTransaction(),
                    origins,
                    cancellationToken).ConfigureAwait(false);
                committing = true;
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                committed = true;
                (this.Context as EntityDataContext)?.CoinsSaved();
                if (this._changeListener is not null)
                {
                    pendingNotifications = this.CaptureAndAcceptSavedChanges(args);
                }
                else
                {
                    this.Context.ChangeTracker.AcceptAllChanges();
                }

                if (!ownTransaction)
                {
                    this._configurationEditTransaction = null;
                }
            }
            catch (Exception exception)
            {
                if (!committed)
                {
                    (this.Context as EntityDataContext)?.CoinsNotSaved(committing ? exception : null);
                }

                if (IsRejectedSave(exception))
                {
                    this.LogConcurrencyConflicts(exception);
                    throw new PersistenceConflictException(exception);
                }

                throw;
            }
            finally
            {
                if (!committed && !ownTransaction)
                {
                    this._hasFailedConfigurationEdit = true;
                    this._configurationEditTransaction = null;
                    try
                    {
                        await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception rollbackException)
                    {
                        this._logger.LogWarning(rollbackException, "Error while rolling back configuration edit transaction after failed save.");
                    }
                }

                if (ownTransaction || !committed || this._configurationEditTransaction is null)
                {
                    await transaction.DisposeAsync().ConfigureAwait(false);
                }
            }

            if (pendingNotifications is { Count: > 0 })
            {
                await this.PublishChangeNotificationsAsync(pendingNotifications).ConfigureAwait(false);
            }

            return true;
        }
        finally
        {
            this.Context.SavedChanges -= OnSavedChanges;
        }

        void OnSavedChanges(object? s, SavedChangesEventArgs e)
        {
            args = e;
        }
    }

    /// <inheritdoc />
    public IDisposable SuspendChangeNotifications()
    {
        Interlocked.Increment(ref this._notificationSuspensions);
        return new Disposable(() => Interlocked.Decrement(ref this._notificationSuspensions));
    }

    /// <inheritdoc />
    public async ValueTask<TResult> InReadSnapshotAsync<TResult>(Func<ValueTask<TResult>> action, CancellationToken cancellationToken = default)
    {
        await using var transaction = await this.Context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        var result = await action().ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public bool Detach(object item)
    {
        using var l = this._lock.Lock();
        return this.DetachInternal(item);
    }

    /// <inheritdoc />
    public void Attach(object item)
    {
        using var l = this._lock.Lock();
        this.Context.Attach(item);
    }

    /// <inheritdoc />
    public void RestoreDeleted(object item)
    {
        using var l = this._lock.Lock();
        var entry = this.Context.Entry(item);
        if (entry.State == EntityState.Detached)
        {
            // It was new and unsaved: deleting it detached it, so it comes back as new.
            this.Context.Add(item);
            return;
        }

        if (entry.State == EntityState.Deleted)
        {
            entry.State = EntityState.Unchanged;
        }

        this.ForEachAggregate(
            item,
            member =>
            {
                var memberEntry = this.Context.Entry(member);
                if (memberEntry.State == EntityState.Deleted)
                {
                    memberEntry.State = EntityState.Unchanged;
                }
                else if (memberEntry.State == EntityState.Detached)
                {
                    this.Context.Add(member);
                }
            },
            stopAtSharedConfiguration: true);
    }

    /// <inheritdoc />
    public void AttachWithoutParent(object item)
    {
        using var l = this._lock.Lock();
        this.AttachWithoutParentInternal(item);
    }

    /// <inheritdoc />
    public void TakeOver(object item, IContext previousContext)
    {
        if (ReferenceEquals(previousContext, this))
        {
            return;
        }

        if (previousContext is not EntityFrameworkContextBase previous)
        {
            previousContext.Detach(item);
            this.AttachWithoutParent(item);
            return;
        }

        // The locks are taken one after the other, so two contexts which take over items from each other can't deadlock.
        var states = previous.DetachKeepingStates(item);
        using var l = this._lock.Lock();
        foreach (var (entity, state) in states)
        {
            // Entry.State only tracks this entity, like in AttachWithoutParentInternal.
            this.Context.Entry(entity).State = state;
        }
    }

    /// <inheritdoc />
    public T CreateNew<T>(params object?[] args)
        where T : class
    {
        using var l = this._lock.Lock();
        var instance = typeof(CachingEntityFrameworkContext).Assembly.CreateNew<T>(args);
        this.Context.Add(instance);
        return instance;
    }

    /// <inheritdoc />
    public object CreateNew(Type type, params object?[] args)
    {
        using var l = this._lock.Lock();
        var instance = typeof(CachingEntityFrameworkContext).Assembly.CreateNew(type, args);
        this.Context.Add(instance);
        return instance;
    }

    /// <inheritdoc />
    public object CreateNewWithId(Type type, Guid id)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("A nonempty identity is required.", nameof(id));
        }

        using var gate = this._lock.Lock();
        var instance = typeof(CachingEntityFrameworkContext).Assembly.CreateNew(type);
        if (instance is not IIdentifiable identified)
        {
            throw new ArgumentException($"The configuration {nameof(type)} must support persistent identities.", nameof(type));
        }

        // Set the key before tracking: detaching and reattaching would lose the Added state.
        identified.Id = id;
        this.Context.Add(instance);
        return instance;
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteAsync<T>(T obj)
        where T : class
    {
        using var l = await this._lock.LockAsync();

        var result = false;
        var entry = this.Context.Entry(obj);
        if (entry.State == EntityState.Detached)
        {
            this.Context.Attach(obj);
            entry = this.Context.Entry(obj);
        }

        switch (entry.State)
        {
            case EntityState.Detached:
                return true;
            case EntityState.Added:
                this.DetachInternal(obj);
                break;
            default:
                // Removing the parent cascades to its children and detaches Added entries.
                // Remember their states first: removing such a child again would reattach it
                // as Deleted, issuing a DELETE for a row which has never been inserted.
                // The whole aggregate is collected, but not the shared configuration objects: deleting a
                // monster definition must not take the magic effect definition of its buffs with it.
                var aggregates = new List<(EntityEntry Entry, EntityState State)>();
                this.ForEachAggregate(
                    obj,
                    a =>
                    {
                        if (this.Context.Model.FindEntityType(a.GetType()) is null)
                        {
                            return;
                        }

                        var aggregateEntry = this.Context.Entry(a);
                        aggregates.Add((aggregateEntry, aggregateEntry.State));
                    },
                    stopAtSharedConfiguration: true);
                this.Context.Remove(obj);
                foreach (var aggregate in aggregates)
                {
                    if (aggregate.State == EntityState.Added)
                    {
                        aggregate.Entry.State = EntityState.Detached;
                    }
                    else
                    {
                        this.Context.Remove(aggregate.Entry.Entity);
                    }
                }

                break;
        }

        result = true;

        return result;
    }

    /// <inheritdoc/>
    public async Task<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken)
        where T : class
    {
        using var l = await this._lock.LockAsync(cancellationToken);
        using var context = this.RepositoryProvider.ContextStack.UseContext(this);
        return await this.GetRepository<T>().GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken)
    {
        using var l = await this._lock.LockAsync(cancellationToken).ConfigureAwait(false);
        using var context = this.RepositoryProvider.ContextStack.UseContext(this);
        return await this.GetRepository(type).GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken)
        where T : class
    {
        using var l = await this._lock.LockAsync(cancellationToken).ConfigureAwait(false);
        using var context = this.RepositoryProvider.ContextStack.UseContext(this);
        return await this.GetRepository<T>().GetAllAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<IEnumerable> GetAsync(Type type, CancellationToken cancellationToken)
    {
        using var l = await this._lock.LockAsync(cancellationToken).ConfigureAwait(false);
        using var context = this.RepositoryProvider.ContextStack.UseContext(this);
        return await this.GetRepository(type).GetAllAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public bool IsSupporting(Type type)
    {
        var currentSearchType = type;
        do
        {
            if (currentSearchType is null)
            {
                break;
            }

            if (this.Context.Model.FindLeastDerivedEntityTypes(currentSearchType).FirstOrDefault() is not null)
            {
                return true;
            }

            if (currentSearchType.Name != currentSearchType.BaseType?.Name)
            {
                break;
            }

            currentSearchType = currentSearchType.BaseType;
        }
        while (currentSearchType != typeof(object));

        return false;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (!this._isDisposed)
        {
            this.Dispose(true);
        }

        this._isDisposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Determines whether changes of an entity type are published as configuration changes.
    /// </summary>
    /// <param name="entityType">The entity type.</param>
    /// <returns><see langword="true"/> when the entity belongs to the configuration schema.</returns>
    internal static bool PublishesConfigurationChanges(IReadOnlyEntityType entityType)
        => entityType.GetSchema() == SchemaNames.Configuration;

    /// <summary>
    /// Determines whether the exception is a transient conflict caused by a concurrent entity mutation
    /// racing this save, and is therefore worth retrying.
    /// </summary>
    /// <param name="exception">The exception thrown by the save.</param>
    /// <returns><c>true</c> if the save should be retried.</returns>
    internal static bool IsTransientConcurrencyConflict(Exception exception)
    {
        // A disposed context instance is not transient - retrying it can never succeed (e.g. a
        // save racing the disposal of its own context during a server shutdown). Note that
        // ObjectDisposedException derives from InvalidOperationException, so it has to be
        // excluded explicitly before the checks below.
        if (exception is ObjectDisposedException)
        {
            return false;
        }

        // A concurrent entity mutation racing this save corrupts the change tracker mid-enumeration.
        // Depending on exactly where change detection was, it surfaces as one of several types - a
        // modified collection (InvalidOperationException), a transiently-null internal key
        // (ArgumentNullException/NullReferenceException), or an out-of-range index. All are transient:
        // the racing mutation is a single quick operation, so a bounded retry lands on a stable moment.
        // A genuinely persistent error of the same type is not masked - it rethrows once the retries
        // are exhausted. The deterministic serialization (per-player persistence lock) is the primary
        // guard; this retry only needs to absorb the rare, bursty sources that lock isn't held for.
        return exception is DbUpdateConcurrencyException
            or InvalidOperationException
            or ArgumentNullException
            or NullReferenceException
            or IndexOutOfRangeException
            or KeyNotFoundException;
    }

    /// <summary>
    /// Saves the tracked changes in one database transaction together with what <paramref name="writeFirst"/> writes in
    /// it. The changes are accepted only after the commit: a commit which fails or whose answer is lost leaves them
    /// pending, so they aren't taken for saved. Entities added by <paramref name="writeFirst"/> are passed back through
    /// <paramref name="addedEntities"/> and detached after the transaction, whatever its outcome.
    /// </summary>
    /// <param name="writeFirst">Writes in the transaction before the changes are saved; returns <c>false</c> to roll back.</param>
    /// <param name="addedEntities">The entities which <paramref name="writeFirst"/> added to the context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> when committed; <c>false</c> when <paramref name="writeFirst"/> refused.</returns>
    internal async ValueTask<bool> SaveChangesInTransactionAsync(
        Func<EntityDataContext, CancellationToken, ValueTask<bool>> writeFirst,
        List<object> addedEntities,
        CancellationToken cancellationToken)
    {
        using var l = await this._lock.LockAsync(cancellationToken).ConfigureAwait(false);
        if (this._changeListener is not null || this._configurationEditTransaction is not null || this.Context is not EntityDataContext context)
        {
            throw new InvalidOperationException("Only a player context saves an asset operation.");
        }

        if (this.RefuseBlockedSave())
        {
            return false;
        }

        await AssetOperationTestBarrier.ReachAsync("before-write", cancellationToken).ConfigureAwait(false);
        var committing = false;
        try
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            if (!await writeFirst(context, cancellationToken).ConfigureAwait(false))
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return false;
            }

            await AssetOperationTestBarrier.ReachAsync("before-save", cancellationToken).ConfigureAwait(false);
            try
            {
                await context.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (IsRejectedSave(exception))
            {
                this.LogConcurrencyConflicts(exception);
                throw new PersistenceConflictException(exception);
            }

            await AssetOperationTestBarrier.ReachAsync("before-commit", cancellationToken).ConfigureAwait(false);
            committing = true;
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            await AssetOperationTestBarrier.ReachAsync("after-commit", cancellationToken).ConfigureAwait(false);
            context.CoinsSaved();
            context.ChangeTracker.AcceptAllChanges();
            return true;
        }
        catch (Exception exception)
        {
            context.CoinsNotSaved(committing ? exception : null);
            throw;
        }
        finally
        {
            foreach (var entity in addedEntities)
            {
                context.Entry(entity).State = EntityState.Detached;
            }
        }
    }

    // Without looking for changes: the player goes on playing meanwhile, and only the saved value is of interest.
    private PropertyEntry? FindSavedMoney(DataModel.Entities.ItemStorage storage)
    {
        var tracker = this.Context.ChangeTracker;
        var detects = tracker.AutoDetectChangesEnabled;
        tracker.AutoDetectChangesEnabled = false;
        try
        {
            var entry = this.Context.Entry(storage);
            return entry.State is EntityState.Unchanged or EntityState.Modified ? entry.Property(nameof(storage.Money)) : null;
        }
        finally
        {
            tracker.AutoDetectChangesEnabled = detects;
        }
    }

    /// <summary>Marks the tracked changes as saved (an asset operation whose commit answer was lost went through).</summary>
    internal void AcceptAllChanges()
    {
        this.Context.ChangeTracker.AcceptAllChanges();
        (this.Context as EntityDataContext)?.UnansweredCoinsWereSaved();
    }

    /// <summary>
    /// Releases unmanaged and - optionally - managed resources.
    /// </summary>
    /// <param name="dispose"><c>true</c> to release both managed and unmanaged resources; <c>false</c> to release only unmanaged resources.</param>
    protected virtual void Dispose(bool dispose)
    {
        if (!dispose || !this._isOwner)
        {
            return;
        }

        try
        {
            this.Context.Dispose();
        }
        catch (Exception ex)
        {
            // Disposal must never throw - e.g. Npgsql throws InvalidOperationException when the
            // underlying connection is still opening ("Can't close, connection is in state
            // Connecting") while it is being closed during a shutdown race. The context is
            // unusable afterwards either way, so logging is all there is to do.
            this._logger.LogWarning(ex, "Error while disposing the entity framework context.");
        }
    }

    /// <summary>
    /// Locks this context for an operation which uses the <see cref="Context"/> directly,
    /// because a <see cref="DbContext"/> doesn't support concurrent operations.
    /// </summary>
    /// <remarks>
    /// The lock is not reentrant, so the locked operation must not call other locking methods of this context.
    /// </remarks>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The disposable which releases the lock.</returns>
    protected AwaitableDisposable<IDisposable> LockAsync(CancellationToken cancellationToken)
    {
        return this._lock.LockAsync(cancellationToken);
    }

    private static string? ResolveEntityId(EntityEntry entry)
    {
        var id = entry.Entity.GetId();
        if (id != Guid.Empty)
        {
            return id.ToString("D");
        }

        var keyProperties = entry.Metadata.FindPrimaryKey()?.Properties;
        if (keyProperties is null || keyProperties.Count == 0)
        {
            return null;
        }

        var keyValues = keyProperties
            .Select(p => entry.Property(p.Name))
            .Select(p => p.CurrentValue ?? p.OriginalValue)
            .Where(v => v is not null)
            .Select(v => v is Guid g ? g.ToString("D") : v!.ToString())
            .ToList();
        return keyValues.Count == 0 ? null : string.Join(",", keyValues);
    }

    private static bool IsRejectedSave(Exception exception)
    {
        // Npgsql may wrap server rejections in both an execution-strategy exception and a DbUpdateException.
        for (Exception? error = exception; error is not null; error = error.InnerException)
        {
            if (error is DbUpdateConcurrencyException)
            {
                return true;
            }

            if (error is Npgsql.PostgresException databaseError)
            {
                return databaseError.SqlState.StartsWith("23", StringComparison.Ordinal)
                    || databaseError.SqlState is "40001" or "40P01";
            }
        }

        return false;
    }

    private static Type? GetCollectionInterface(Type type)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ICollection<>))
        {
            return type;
        }

        return type.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICollection<>));
    }

    private static bool IsSharedConfiguration(object member)
    {
        for (Type? type = member.GetType(); type is not null; type = type.BaseType)
        {
            if (SharedConfigurationTypes.Contains(type))
            {
                return true;
            }
        }

        return false;
    }

    // Checked once the lock is held: a save which waited for a running one doesn't write after the block.
    private bool RefuseBlockedSave()
    {
        if (!this._savesBlocked)
        {
            return false;
        }

        this._logger.LogWarning("A save of a context whose saves are blocked is refused: an asset operation's outcome was lost.");
        return true;
    }

    private async ValueTask<bool> SaveChangesCoreAsync(CancellationToken cancellationToken)
    {
        using var l = await this._lock.LockAsync(cancellationToken).ConfigureAwait(false);
        if (this.RefuseBlockedSave())
        {
            return false;
        }

        if (this._hasFailedConfigurationEdit)
        {
            throw new InvalidOperationException("A previous configuration edit save failed and rolled back its transaction. Begin a new configuration edit before saving again on this context.");
        }

        // when we have a change publisher attached, we want to get the changed entries before accepting them.
        // Otherwise, we can accept them.
        var acceptChanges = true;

        List<PendingChangeNotification>? pendingNotifications = null;
        SavedChangesEventArgs? args = null;
        if (this._changeListener is { })
        {
            this.Context.SavedChanges += OnSavedChanges;
            acceptChanges = false;
        }

        try
        {
            try
            {
                await this.Context.SaveChangesAsync(acceptChanges, cancellationToken).ConfigureAwait(false);
                if (this._configurationEditTransaction is { } editTransaction)
                {
                    // Notify caches and game servers only after the serializable transaction commits.
                    await editTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    await editTransaction.DisposeAsync().ConfigureAwait(false);
                    this._configurationEditTransaction = null;
                }

                if (this._changeListener is not null)
                {
                    pendingNotifications = this.CaptureAndAcceptSavedChanges(args);
                }
            }
            catch (Exception exception)
            {
                if (this._configurationEditTransaction is { } failedTransaction)
                {
                    this._hasFailedConfigurationEdit = true;
                    this._configurationEditTransaction = null;
                    try
                    {
                        await failedTransaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception rollbackException)
                    {
                        this._logger.LogWarning(rollbackException, "Error while rolling back configuration edit transaction after failed save.");
                    }

                    try
                    {
                        await failedTransaction.DisposeAsync().ConfigureAwait(false);
                    }
                    catch (Exception disposeException)
                    {
                        this._logger.LogWarning(disposeException, "Error while disposing configuration edit transaction after failed save.");
                    }
                }

                if (IsRejectedSave(exception))
                {
                    this.LogConcurrencyConflicts(exception);

                    // Classify only explicit server rejections, never a lost connection during commit.
                    throw new PersistenceConflictException(exception);
                }

                throw;
            }

            if (pendingNotifications is { Count: > 0 })
            {
                await this.PublishChangeNotificationsAsync(pendingNotifications).ConfigureAwait(false);
            }
        }
        finally
        {
            this.Context.SavedChanges -= OnSavedChanges;
        }

        return true;

        void OnSavedChanges(object? s, SavedChangesEventArgs e)
        {
            args = e;
        }
    }

    private void LogConcurrencyConflicts(Exception exception)
    {
        // The entries of a concurrency conflict name the entity which was saved with an unexpected
        // state, e.g. a DELETE for a row which was never inserted. Npgsql may wrap the exception.
        for (Exception? error = exception; error is not null; error = error.InnerException)
        {
            if (error is not DbUpdateConcurrencyException concurrencyException)
            {
                continue;
            }

            foreach (var entry in concurrencyException.Entries)
            {
                var key = entry.Metadata.FindPrimaryKey()?.Properties
                    .Select(property => $"{property.Name}={entry.Property(property.Name).CurrentValue}");
                this._logger.LogWarning(
                    "Save conflict for {EntityType} ({EntityKey}), state {EntityState}.",
                    entry.Metadata.ClrType.Name,
                    key is null ? "unknown" : string.Join(", ", key),
                    entry.State);
            }

            return;
        }
    }

    private void AttachWithoutParentInternal(object item)
    {
        // Entry.State only tracks this entity. DbContext.Attach would traverse the item's
        // RawItemStorage back-reference, reattaching all sibling items in the target inventory.
        this.Context.Entry(item).State = EntityState.Unchanged;
        this.ForEachAggregate(item, member => this.Context.Entry(member).State = EntityState.Unchanged, stopAtSharedConfiguration: false);
    }

    private bool DetachInternal(object item)
    {
        var entry = this.Context.Entry(item);
        if (entry is null)
        {
            return false;
        }

        var previousState = entry.State;
        entry.State = EntityState.Detached;

        // ForEachAggregate goes through the whole aggregate, so the action must not recurse itself.
        this.ForEachAggregate(item, this.DetachSingle, stopAtSharedConfiguration: false);

        return previousState != EntityState.Added;
    }

    /// <summary>
    /// Detaches the item and its aggregate members, and returns the states with which another context goes on.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The item and its aggregate members with their states.</returns>
    private List<(object Entity, EntityState State)> DetachKeepingStates(object item)
    {
        using var l = this._lock.Lock();
        var states = new List<(object Entity, EntityState State)>();

        // The item comes first: getting its entry detects its changes, so that e.g. a new option of it is tracked as new.
        AddState(item);
        this.ForEachAggregate(item, AddState, stopAtSharedConfiguration: false);
        foreach (var (entity, _) in states)
        {
            this.Context.Entry(entity).State = EntityState.Detached;
        }

        return states;

        void AddState(object entity)
        {
            var entry = this.Context.Entry(entity);
            var state = entry.State;
            if (state == EntityState.Detached)
            {
                // Nobody knows what changed: without a key it was never saved, otherwise it's written completely.
                state = entry.IsKeySet ? EntityState.Modified : EntityState.Added;
            }

            states.Add((entity, state));
        }
    }

    private void DetachSingle(object item)
    {
        if (this.Context.Entry(item) is { } entry)
        {
            entry.State = EntityState.Detached;
        }
    }

    private IRepository<T> GetRepository<T>()
        where T : class
    {
        if (this.RepositoryProvider.GetRepository<T>() is { } repository)
        {
            return repository;
        }

        throw new RepositoryNotFoundException(typeof(T));
    }

    private IRepository GetRepository(Type type)
    {
        if (this.RepositoryProvider.GetRepository(type) is { } repository)
        {
            return repository;
        }

        throw new RepositoryNotFoundException(type);
    }

    /// <summary>
    /// Executes the given action for every member of the aggregate of the given object, including
    /// the members of these members.
    /// </summary>
    /// <param name="obj">The aggregate root.</param>
    /// <param name="action">The action to execute for each member.</param>
    /// <param name="stopAtSharedConfiguration">
    /// If set to <c>true</c>, the members of a <see cref="SharedConfigurationTypes">shared configuration
    /// object</see> are left alone. Required when deleting, not when detaching.
    /// </param>
    /// <remarks>
    /// The recursion matters for the deletion: a member which is referenced BY its owner (e.g. the
    /// inventory of a character) holds its foreign key at the owner, so no delete cascade of the
    /// database ever reaches it. Deleting an account removed its characters, but their inventories -
    /// and every item lying in them - stayed in the database as unreachable rows.
    /// </remarks>
    private void ForEachAggregate(object obj, Action<object> action, bool stopAtSharedConfiguration)
    {
        this.ForEachAggregate(obj, action, stopAtSharedConfiguration, true, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    private void ForEachAggregate(object obj, Action<object> action, bool stopAtSharedConfiguration, bool areDirectMembers, HashSet<object> handledMembers)
    {
        var aggregateProperties = AggregatePropertiesByType.GetOrAdd(
            obj.GetType(),
            static type => type
                .GetProperties(BindingFlags.FlattenHierarchy | BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.GetCustomAttribute<MemberOfAggregateAttribute>() is { }
                            || p.Name.StartsWith("Joined"))
                .ToArray());
        foreach (var propertyInfo in aggregateProperties)
        {
            var propertyValue = propertyInfo.GetMethod?.Invoke(obj, []);
            if (propertyValue is IEnumerable enumerable)
            {
                foreach (var value in enumerable)
                {
                    this.HandleAggregateMember(value, action, stopAtSharedConfiguration, areDirectMembers, handledMembers);
                }
            }
            else if (propertyValue is { })
            {
                this.HandleAggregateMember(propertyValue, action, stopAtSharedConfiguration, areDirectMembers, handledMembers);
            }
        }
    }

    private void HandleAggregateMember(object member, Action<object> action, bool stopAtSharedConfiguration, bool isDirectMember, HashSet<object> handledMembers)
    {
        // By reference: the entities compare equal by their id, and freshly created ones share the
        // default id. Handling a member twice would be wrong anyway, and a graph which references
        // itself would recurse forever.
        if (!handledMembers.Add(member))
        {
            return;
        }

        if (stopAtSharedConfiguration && !isDirectMember && IsSharedConfiguration(member))
        {
            // Reached through the aggregate of a member, e.g. the magic effect definition of a buff
            // of a monster definition - which a skill and an item definition may use as well. The
            // direct members are left as they were: only the recursion is new here.
            return;
        }

        action(member);
        this.ForEachAggregate(member, action, stopAtSharedConfiguration, false, handledMembers);
    }

    private readonly record struct PendingChangeNotification(
        Type ClrType,
        Guid Id,
        object Entity,
        EntityState State,
        object? Parent,
        INavigationBase? ParentCollectionNavigation);

    private List<PendingChangeNotification>? CaptureAndAcceptSavedChanges(SavedChangesEventArgs? e)
    {
        List<PendingChangeNotification>? pending = null;
        try
        {
            if (e is not null && this._changeListener is not null && this._notificationSuspensions <= 0 && e.EntitiesSavedCount > 0)
            {
                var trackedEntries = this.Context.ChangeTracker.Entries().ToList();
                var trackedEntriesById = this.GetTrackedEntriesById();
                var merchantStoresById = trackedEntries
                    .Where(entry => entry.Entity is MonsterDefinition { MerchantStore: not null })
                    .Select(entry => ((MonsterDefinition)entry.Entity).MerchantStore!)
                    .DistinctBy(store => store.GetId())
                    .ToDictionary(store => store.GetId());
                var merchantStoresByItemId = merchantStoresById.Values
                    .SelectMany(store => store.Items.Select(item => (ItemId: item.GetId(), Store: store)))
                    .GroupBy(pair => pair.ItemId)
                    .ToDictionary(group => group.Key, group => group.First().Store);

                var changedEntries = new List<(EntityEntry Entry, object? Parent, INavigationBase? ParentCollectionNavigation)>();
                foreach (var entry in trackedEntries)
                {
                    if (entry.State == EntityState.Unchanged)
                    {
                        continue;
                    }

                    var isPublished = PublishesConfigurationChanges(entry.Metadata);
                    var isMerchantItem = false;
                    object? parent = null;
                    INavigationBase? parentCollectionNavigation = null;

                    if (isPublished || entry.Entity is HNMO.DataModel.Entities.Item)
                    {
                        (parent, parentCollectionNavigation) = this.GetParentInformation(entry, trackedEntriesById);
                        if (entry.Entity is HNMO.DataModel.Entities.Item)
                        {
                            if (parent is HNMO.DataModel.Entities.ItemStorage parentStore && merchantStoresById.ContainsKey(parentStore.GetId()))
                            {
                                isMerchantItem = true;
                            }
                            else if (parent is Guid parentId && merchantStoresById.TryGetValue(parentId, out var merchantStoreByFk))
                            {
                                parent = merchantStoreByFk;
                                isMerchantItem = true;
                            }
                            else if (merchantStoresByItemId.TryGetValue(entry.Entity.GetId(), out var owningStore))
                            {
                                parent ??= owningStore;
                                isMerchantItem = true;
                            }
                        }
                    }

                    if (isPublished || isMerchantItem)
                    {
                        changedEntries.Add((entry, parent, parentCollectionNavigation));
                    }
                }

                if (changedEntries.Count > 0)
                {
                    pending = new List<PendingChangeNotification>(changedEntries.Count);
                    foreach (var (entry, parent, parentCollectionNavigation) in changedEntries)
                    {
                        pending.Add(new PendingChangeNotification(
                            entry.Metadata.ClrType,
                            entry.Entity.GetId(),
                            entry.Entity,
                            entry.State,
                            parent,
                            parentCollectionNavigation));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Unexpected error capturing saved changes for notification.");
        }
        finally
        {
            try
            {
                this.Context.ChangeTracker.AcceptAllChanges();
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Unexpected error when accepting all saved changes.");
            }
        }

        return pending;
    }

    private async ValueTask PublishChangeNotificationsAsync(List<PendingChangeNotification> pending)
    {
        if (this._changeListener is null)
        {
            return;
        }

        try
        {
            foreach (var item in pending)
            {
                switch (item.State)
                {
                    case EntityState.Added:
                        await this._changeListener.ConfigurationAddedAsync(item.ClrType, item.Id, item.Entity, item.Parent, item.ParentCollectionNavigation).ConfigureAwait(false);
                        break;
                    case EntityState.Deleted:
                        await this._changeListener.ConfigurationRemovedAsync(item.ClrType, item.Id, item.Parent, item.ParentCollectionNavigation).ConfigureAwait(false);
                        break;
                    case EntityState.Modified:
                        await this._changeListener.ConfigurationChangedAsync(item.ClrType, item.Id, item.Entity, item.Parent).ConfigureAwait(false);
                        break;
                    default:
                        // no change publishing required.
                        break;
                }

                if (item.Parent is not null && item.Parent is not GameConfiguration && item.Parent is not Guid)
                {
                    await this._changeListener.ConfigurationChangedAsync(item.Parent.GetType(), item.Parent.GetId(), item.Parent, null).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Unexpected error publishing changes.");
        }
    }

    private (object? Parent, INavigationBase? ParentCollectionNavigation) GetParentInformation(EntityEntry entry, IReadOnlyDictionary<Guid, EntityEntry> trackedEntriesById)
    {
        var propertyToParentMetadata = PropertyToParentByEntityType.GetOrAdd(
            entry.Metadata,
            entityType => entityType.GetProperties()
                .FirstOrDefault(p => p.IsForeignKey()
                                     && (p.IsShadowProperty() || p.PropertyInfo?.GetCustomAttribute<IsLinkToParentAttribute>() is not null)));
        var propertyToParent = propertyToParentMetadata is null ? null : entry.Property(propertyToParentMetadata);

        var parentId = (Guid?)(propertyToParent?.CurrentValue ?? propertyToParent?.OriginalValue);
        if (parentId is null)
        {
            return (null, null);
        }

        object? parent = null;
        INavigationBase? parentCollectionNavigation = null;
        if (trackedEntriesById.TryGetValue(parentId.Value, out var parentEntry) && propertyToParent is not null)
        {
            parent = parentEntry.Entity;
            var parentCollection = parentEntry.Collections
                .FirstOrDefault(c => c.Metadata.IsCollection
                                     && (c.Metadata as INavigation)?.ForeignKey == propertyToParent.Metadata.GetContainingForeignKeys().FirstOrDefault());
            parentCollectionNavigation = parentCollection?.Metadata;
        }

        if (parentCollectionNavigation is null && propertyToParent is not null)
        {
            // The parent isn't tracked, e.g. the game configuration when an object is added in a typed context.
            // Its collection is still known by the relationship, so that the change can be applied to the cached parent.
            parentCollectionNavigation = propertyToParent.Metadata.GetContainingForeignKeys()
                .Select(foreignKey => foreignKey.PrincipalToDependent)
                .FirstOrDefault(navigation => navigation?.IsCollection is true);
        }

        return (parent ?? parentId, parentCollectionNavigation);
    }

    private Dictionary<Guid, EntityEntry> GetTrackedEntriesById()
    {
        var result = new Dictionary<Guid, EntityEntry>();
        foreach (var trackedEntry in this.Context.ChangeTracker.Entries())
        {
            var id = trackedEntry.Entity.GetId();
            if (id != Guid.Empty)
            {
                // first match wins, as in a linear search.
                result.TryAdd(id, trackedEntry);
            }
        }

        return result;
    }
}
