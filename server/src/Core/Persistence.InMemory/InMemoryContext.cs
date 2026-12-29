// <copyright file="InMemoryContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory;

using System.Collections;
using System.Reflection;
using System.Threading;

/// <summary>A context whose objects are in memory. All contexts of one provider share them, also before a save.</summary>
/// <param name="provider">The provider of the repositories.</param>
public class InMemoryContext(InMemoryRepositoryProvider provider) : IContext, ISaveBlockingContext
{
    private static readonly Assembly StoredClasses = typeof(BasicModel.Account).Assembly;

    private volatile bool _savesBlocked;

    /// <summary>Occurs when the context has saved.</summary>
    public event EventHandler? SavedChanges;

    /// <inheritdoc />
    /// <remarks>A context in memory doesn't know its changes.</remarks>
    public bool HasChanges => false;

    /// <inheritdoc />
    public bool SavesBlocked => this._savesBlocked;

    /// <summary>Gets the provider of the repositories.</summary>
    protected InMemoryRepositoryProvider Provider { get; } = provider;

    /// <inheritdoc />
    public void BlockSaves() => this._savesBlocked = true;

    /// <summary>Saves the changes.</summary>
    /// <returns><c>true</c>, if they were saved.</returns>
    public bool SaveChanges()
    {
        if (this._savesBlocked)
        {
            return false;
        }

        foreach (var repository in this.Provider.MemoryRepositories)
        {
            repository.OnSaveChanges();
        }

        this.SavedChanges?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <inheritdoc />
    public ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(this.SaveChanges());

    /// <inheritdoc />
    public ValueTask<bool> SavePairAtomicallyAsync(IContext other, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other is not InMemoryContext otherInMemory)
        {
            throw new NotSupportedException("Atomic two-context saves require matching persistence contexts.");
        }

        if (this._savesBlocked || otherInMemory._savesBlocked)
        {
            return ValueTask.FromResult(false);
        }

        if (!this.SaveChanges())
        {
            return ValueTask.FromResult(false);
        }

        otherInMemory.SavedChanges?.Invoke(otherInMemory, EventArgs.Empty);
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: nothing has to be paused, because the context doesn't follow the changes of its objects.</remarks>
    public IDisposable SuspendChangeNotifications() => new NoPause();

    /// <inheritdoc />
    /// <remarks>The object is gone for all contexts, and the result is always <c>false</c> (section 5.3 of the spec).</remarks>
    public bool Detach(object item)
    {
        if (item is IIdentifiable identifiable && this.Provider.GetRepository(item.GetType()) is IMemoryRepository repository)
        {
            repository.Remove(identifiable.Id);
        }

        return false;
    }

    /// <inheritdoc />
    public void Attach(object item) => this.GetRepository(item.GetType()).Add(item.GetId(), item);

    /// <inheritdoc />
    public T CreateNew<T>(params object?[] args)
        where T : class
        => (T)this.CreateNew(typeof(T), args);

    /// <inheritdoc />
    public object CreateNew(Type type, params object?[] args)
    {
        var item = StoredClasses.CreateNew(type, args);
        if (item is IIdentifiable identifiable && identifiable.Id == Guid.Empty)
        {
            identifiable.Id = GuidV7.NewGuid();
        }

        this.Attach(item);
        return item;
    }

    /// <inheritdoc />
    public object CreateNewWithId(Type type, Guid id)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("The identifier is empty.", nameof(id));
        }

        if (StoredClasses.CreateNew(type) is not IIdentifiable item || this.Provider.GetRepository(type) is not IMemoryRepository repository)
        {
            throw new ArgumentException($"An object of the type {type} can't get an identifier.", nameof(type));
        }

        item.Id = id;
        repository.Add(id, item);
        return item;
    }

    /// <inheritdoc />
    public ValueTask<bool> DeleteAsync<T>(T obj)
        where T : class
        => this.GetRepository(obj.GetType()).DeleteAsync(obj);

    /// <inheritdoc />
    public async ValueTask<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default)
        where T : class
        => (T?)await this.GetByIdAsync(id, typeof(T), cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public ValueTask<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default) => ((IRepository)this.GetRepository(type)).GetByIdAsync(id, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default)
        where T : class
        => (await this.GetAsync(typeof(T), cancellationToken).ConfigureAwait(false)).Cast<T>();

    /// <inheritdoc />
    public ValueTask<IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default) => ((IRepository)this.GetRepository(type)).GetAllAsync(cancellationToken);

    /// <inheritdoc />
    public bool IsSupporting(Type type) => true;

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases what the context holds. It holds nothing, the objects belong to the provider.</summary>
    /// <param name="disposing">If set to <c>true</c>, the context is disposed by its owner.</param>
    protected virtual void Dispose(bool disposing)
    {
    }

    private IMemoryRepository GetRepository(Type type)
        => this.Provider.GetRepository(type) as IMemoryRepository ?? throw new RepositoryNotFoundException(type);

    private sealed class NoPause : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
