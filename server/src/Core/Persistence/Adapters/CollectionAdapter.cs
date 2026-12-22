// <copyright file="CollectionAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.Collections.Specialized;

/// <summary>Shows a collection of stored objects as a collection of the type of the model.</summary>
/// <typeparam name="TClass">The type of the model.</typeparam>
/// <typeparam name="TEfCore">The stored type.</typeparam>
/// <param name="rawCollection">The stored objects.</param>
public class CollectionAdapter<TClass, TEfCore>(ICollection<TEfCore> rawCollection) : ICollection<TClass>, INotifyCollectionChanged
    where TClass : class
    where TEfCore : class, TClass
{
    /// <inheritdoc />
    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    /// <inheritdoc />
    public int Count => rawCollection.Count;

    /// <inheritdoc />
    public bool IsReadOnly => rawCollection.IsReadOnly;

    /// <inheritdoc />
    /// <exception cref="ArgumentException">The object isn't of the stored type.</exception>
    public void Add(TClass item)
    {
        rawCollection.Add(StoredObject.Get<TEfCore>(item));
        this.CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Add, item));
    }

    /// <summary>Removes all objects. It is told as their removal and only if there were some.</summary>
    public void Clear()
    {
        var removed = rawCollection.ToList();
        if (removed.Count > 0)
        {
            rawCollection.Clear();
            this.CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Remove, removed));
        }
    }

    /// <inheritdoc />
    public bool Contains(TClass item) => item is TEfCore stored && rawCollection.Contains(stored);

    /// <inheritdoc />
    public void CopyTo(TClass[] array, int arrayIndex) => rawCollection.ToList<TClass>().CopyTo(array, arrayIndex);

    /// <inheritdoc />
    public bool Remove(TClass item)
    {
        if (item is not TEfCore stored || !rawCollection.Remove(stored))
        {
            return false;
        }

        this.CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Remove, item));
        return true;
    }

    /// <inheritdoc />
    public IEnumerator<TClass> GetEnumerator() => rawCollection.GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
}
