// <copyright file="MemoryRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory;

using System.Collections;
using System.Threading;

/// <summary>Keeps the objects of one stored class in memory.</summary>
/// <typeparam name="TValue">The stored class.</typeparam>
public class MemoryRepository<TValue> : IRepository<TValue>, IMemoryRepository
    where TValue : class
{
    private readonly Dictionary<Guid, TValue> _objects = [];
    private readonly List<Guid> _newKeys = [];
    private readonly Lock _lock = new();

    /// <summary>Adds an object. It is dropped if the key is in use.</summary>
    /// <param name="key">The key.</param>
    /// <param name="obj">The object.</param>
    public void Add(Guid key, TValue obj)
    {
        lock (this._lock)
        {
            this._objects.TryAdd(key, obj);

            // Also when the object was dropped (section 5.3).
            this._newKeys.Add(key);
        }
    }

    /// <inheritdoc />
    void IMemoryRepository.Add(Guid key, object obj) => this.Add(key, (TValue)obj);

    /// <inheritdoc />
    public void Remove(Guid key)
    {
        lock (this._lock)
        {
            this._objects.Remove(key);
        }
    }

    /// <inheritdoc />
    public void OnSaveChanges()
    {
        lock (this._lock)
        {
            foreach (var key in this._newKeys)
            {
                if (!this._objects.TryGetValue(key, out var obj))
                {
                    continue;
                }

                var currentId = obj.GetId();
                if (currentId == key)
                {
                    continue;
                }

                if (!this._objects.TryAdd(currentId, obj))
                {
                    throw new InvalidOperationException($"Duplicate ID {currentId}. Existing: {this._objects[currentId]}, Wanted to add: {obj}");
                }

                this._objects.Remove(key);
            }

            this._newKeys.Clear();
        }
    }

    /// <inheritdoc />
    public ValueTask<TValue?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            return ValueTask.FromResult(this._objects.GetValueOrDefault(id));
        }
    }

    /// <inheritdoc />
    async ValueTask<object?> IRepository.GetByIdAsync(Guid id, CancellationToken cancellationToken) => await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public ValueTask<IEnumerable<TValue>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            return ValueTask.FromResult<IEnumerable<TValue>>(this._objects.Values.ToList());
        }
    }

    /// <inheritdoc />
    async ValueTask<IEnumerable> IRepository.GetAllAsync(CancellationToken cancellationToken) => await this.GetAllAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    /// <remarks>If the object isn't found, the one with the empty identifier is deleted, if there is one (section 5.3 of the spec).</remarks>
    public ValueTask<bool> DeleteAsync(object obj)
    {
        lock (this._lock)
        {
            return ValueTask.FromResult(this._objects.Remove(this._objects.FirstOrDefault(x => x.Value.Equals(obj)).Key));
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> DeleteAsync(Guid id)
    {
        lock (this._lock)
        {
            return ValueTask.FromResult(this._objects.Remove(id));
        }
    }
}
