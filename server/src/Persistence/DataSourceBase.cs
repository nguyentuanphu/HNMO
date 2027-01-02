// <copyright file="DataSourceBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.Diagnostics;
using System.Threading;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;

/// <summary>
/// Provider which provides the latest <see cref="Owner" /> and it's containing
/// child objects.
/// </summary>
/// <typeparam name="TOwner">The type of the owner.</typeparam>
/// <remarks>
/// Approach: One context for each composition root type. When child data is going to be edited, the whole type
/// should be loaded.
/// </remarks>
public abstract class DataSourceBase<TOwner> : IDataSource<TOwner>
    where TOwner : class
{
    private static readonly TimeSpan MissReloadCooldown = TimeSpan.FromSeconds(5);

    private readonly ILogger<DataSourceBase<TOwner>> _logger;

    private readonly AsyncLock _loadLock = new();

    private readonly HashSet<Guid> _missingIds = [];

    private IContext? _context;

    private TOwner? _owner;

    private bool _invalidated;

    private Guid _lastOwnerId;

    private DateTime _lastMissReloadUtc = DateTime.MinValue;

    private IDictionary<Guid, IIdentifiable>? _subObjects;

    /// <summary>
    /// Initializes a new instance of the <see cref="DataSourceBase{TOwner}"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="persistenceContextProvider">The persistence context provider.</param>
    protected DataSourceBase(ILogger<DataSourceBase<TOwner>> logger, IPersistenceContextProvider persistenceContextProvider)
    {
        this._logger = logger;
        this.ContextProvider = persistenceContextProvider;
    }

    /// <summary>
    /// Gets the mapping of a <see cref="Type"/> to their <see cref="IEnumerable{T}"/> of the <typeparamref name="TOwner"/>.
    /// </summary>
    protected abstract IReadOnlyDictionary<Type, Func<TOwner, IEnumerable>> TypeToEnumerables { get; }

    /// <summary>
    /// Gets the <see cref="IPersistenceContextProvider"/> which can be used to create new contexts.
    /// </summary>
    protected IPersistenceContextProvider ContextProvider { get; }

    private TOwner Owner => this._owner ?? throw new InvalidOperationException("owner is not loaded.");

    /// <summary>
    /// Gets a value indicating whether this program has an owner object at all; without one, <see cref="GetOwnerAsync"/>
    /// throws the <see cref="OwnerNotFoundException"/> and never reads the database.
    /// </summary>
    protected virtual bool HasOwner => true;

    private IDictionary<Guid, IIdentifiable> SubObjects => this._subObjects ??= this.BuildDictionary();

    /// <inheritdoc />
    public bool IsSupporting(Type type)
    {
        return this.TypeToEnumerables.ContainsKey(type);
    }

    /// <inheritdoc />
    async ValueTask<TOwner> IDataSource<TOwner>.GetOwnerAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        return (TOwner)(await this.GetOwnerAsync(ownerId, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async ValueTask<IContext> GetContextAsync(CancellationToken cancellationToken)
    {
        return this._context ??= await this.CreateNewContextAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<object> GetOwnerAsync(Guid ownerId = default, CancellationToken cancellationToken = default)
    {
        if (!this.HasOwner)
        {
            throw new OwnerNotFoundException(typeof(TOwner), ownerId);
        }

        using var l = await this._loadLock.LockAsync(cancellationToken).ConfigureAwait(false);

        if (this._invalidated && this._context?.HasChanges is not true)
        {
            this.Reset();
        }

        if (this._owner is { } owner
            && (ownerId == Guid.Empty || owner.GetId() == ownerId))
        {
            return owner;
        }

        if (this._owner is not null && this._context?.HasChanges is not true)
        {
            // Another owner (e.g. another account) is requested. The context of the previous one would return the data
            // which it loaded earlier, although a game server may have changed it in the database in the meantime.
            this.Reset();
        }

        this._logger.LogDebug("Loading owner ...");
        var stopwatch = new Stopwatch();
        stopwatch.Start();
        try
        {
            var context = await this.GetContextAsync(cancellationToken).ConfigureAwait(false);
            if (ownerId == Guid.Empty)
            {
                owner = (await context.GetAsync<TOwner>().ConfigureAwait(false)).FirstOrDefault();
            }
            else
            {
                owner = await context.GetByIdAsync<TOwner>(ownerId, cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            // A failed load can leave half-tracked entities in the context; keeping it would make
            // every later load of the same type fail ("cannot be tracked ... same key").
            this.Reset();
            throw;
        }

        stopwatch.Stop();
        if (owner is null)
        {
            // The context of a lookup which found nothing must not be reused either.
            this.Reset();
            throw new OwnerNotFoundException(typeof(TOwner), ownerId);
        }

        try
        {
            this.ValidateOwner(owner);
        }
        catch
        {
            this.Reset();
            throw;
        }

        this._owner = owner;
        this._lastOwnerId = ownerId;
        this._subObjects = null;
        this._logger.LogDebug("Loaded owner in {duration}", stopwatch.Elapsed);
        return owner;
    }

    /// <inheritdoc />
    public async ValueTask DiscardChangesAsync()
    {
        using var l = await this._loadLock.LockAsync().ConfigureAwait(false);
        if (this._context?.HasChanges is true)
        {
            // next time, we have to load again.
            // if we would be able to clone objects, that wouldn't be necessary.
            this.Reset();
        }
    }

    /// <inheritdoc />
    public async ValueTask ForceDiscardChangesAsync()
    {
        using var l = await this._loadLock.LockAsync().ConfigureAwait(false);
        this.Reset();
    }

    /// <inheritdoc />
    public async ValueTask InvalidateAsync()
    {
        using var gate = await this._loadLock.LockAsync().ConfigureAwait(false);
        this._invalidated = true;
        if (this._context?.HasChanges is not true)
        {
            this.Reset();
        }
    }

    /// <inheritdoc />
    public IEnumerable<T> GetAll<T>()
    {
        return this.GetAll(typeof(T)).OfType<T>();
    }

    /// <inheritdoc />
    public IEnumerable GetAll(Type type)
    {
        var gameConfiguration = this._owner ?? throw new InvalidOperationException("config is not loaded.");

        if (this.TypeToEnumerables.TryGetValue(type, out var getter))
        {
            return getter(gameConfiguration);
        }

        throw new ArgumentOutOfRangeException($"The type {type} is not registered as child of the {nameof(this.Owner)}", nameof(type));
    }

    /// <inheritdoc />
    public IIdentifiable? Get(Guid id)
    {
        Guid ownerId;
        using (this._loadLock.Lock())
        {
            if (this.SubObjects.TryGetValue(id, out var obj))
            {
                return obj;
            }

            if (id == Guid.Empty
                || this._owner is null
                || this._context?.HasChanges is true
                || this._missingIds.Contains(id)
                || (DateTime.UtcNow - this._lastMissReloadUtc) < MissReloadCooldown)
            {
                return null;
            }

            this._lastMissReloadUtc = DateTime.UtcNow;
            ownerId = this._lastOwnerId;
            this.ResetCore(clearMissingIds: false);
        }

        // Reload once outside the lock so newly added objects (item, monster, map) can be resolved by ID.
        try
        {
            this.GetOwnerAsync(ownerId).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            this._logger.LogDebug(ex, "Reload on missing reference id {Id} failed.", id);
            return null;
        }

        using (this._loadLock.Lock())
        {
            if (this.SubObjects.TryGetValue(id, out var obj))
            {
                return obj;
            }

            if (this._missingIds.Count < 1024)
            {
                this._missingIds.Add(id);
            }

            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Reset();
    }

    /// <summary>
    /// Creates a new <see cref="IContext"/>.
    /// </summary>
    /// <returns>The created <see cref="IContext"/>.</returns>
    protected virtual ValueTask<IContext> CreateNewContextAsync()
    {
        return ValueTask.FromResult(this.ContextProvider.CreateNewContext());
    }

    /// <summary>
    /// Validates the loaded <typeparamref name="TOwner"/> before it is cached.
    /// </summary>
    /// <param name="owner">The loaded owner.</param>
    protected virtual void ValidateOwner(TOwner owner)
    {
    }

    private IDictionary<Guid, IIdentifiable> BuildDictionary()
    {
        var owner = this.Owner;

        var result = new Dictionary<Guid, IIdentifiable>();

        foreach (var (type, objects) in this.TypeToEnumerables)
        {
            foreach (var obj in objects(owner).OfType<IIdentifiable>())
            {
                if (!result.TryAdd(obj.Id, obj))
                {
                    this._logger.LogDebug($"Duplicate key {obj.Id}, type {type}.");
                }
            }
        }

        return result;
    }

    private void Reset() => this.ResetCore(clearMissingIds: true);

    private void ResetCore(bool clearMissingIds)
    {
        this._invalidated = false;
        this._owner = null;
        this._context?.Dispose();
        this._context = null;
        this._subObjects = null;
        if (clearMissingIds)
        {
            this._missingIds.Clear();
            this._lastMissReloadUtc = DateTime.MinValue;
        }
    }
}