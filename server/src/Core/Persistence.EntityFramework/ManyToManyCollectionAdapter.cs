// <copyright file="ManyToManyCollectionAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections;
using System.Collections.Specialized;
using HNMO.Persistence.EntityFramework.Model;

/// <summary>Shows the entries of a table between two others as a collection of the type of the model.</summary>
/// <typeparam name="TClass">The type of the model.</typeparam>
/// <typeparam name="TStored">The stored type.</typeparam>
/// <typeparam name="TJoin">The type of the entries.</typeparam>
/// <param name="entries">The entries.</param>
/// <param name="getTarget">Gets the object of an entry.</param>
/// <param name="createEntry">Creates the entry for an object.</param>
public class ManyToManyCollectionAdapter<TClass, TStored, TJoin>(ICollection<TJoin> entries, Func<TJoin, TStored> getTarget, Func<TStored, TJoin> createEntry)
    : ICollection<TClass>, INotifyCollectionChanged
    where TClass : class
    where TStored : class, TClass
    where TJoin : class
{
    /// <inheritdoc />
    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    /// <inheritdoc />
    public int Count => entries.Count;

    /// <inheritdoc />
    public bool IsReadOnly => entries.IsReadOnly;

    /// <summary>Adds an object. One which is there already isn't added again, because the table can't have an entry twice.</summary>
    /// <param name="item">The object.</param>
    /// <remarks>Unconfirmed: the spec doesn't say what happens to the second one.</remarks>
    /// <exception cref="ArgumentException">The object isn't of the stored type.</exception>
    public void Add(TClass item)
    {
        var stored = item as TStored ?? throw new ArgumentException($"The object has to be of the type {typeof(TStored)}, but is {item?.GetType().ToString() ?? "null"}.", nameof(item));
        if (this.Contains(item))
        {
            return;
        }

        entries.Add(createEntry(stored));
        this.CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Add, item));
    }

    /// <summary>Removes all objects. It is told as their removal and only if there were some.</summary>
    public void Clear()
    {
        var removed = this.ToList();
        if (removed.Count > 0)
        {
            entries.Clear();
            this.CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Remove, removed));
        }
    }

    /// <inheritdoc />
    public bool Contains(TClass item) => this.Find(item) is not null;

    /// <inheritdoc />
    public void CopyTo(TClass[] array, int arrayIndex) => entries.Select(getTarget).ToList<TClass>().CopyTo(array, arrayIndex);

    /// <inheritdoc />
    public bool Remove(TClass item)
    {
        if (this.Find(item) is not { } entry || !entries.Remove(entry))
        {
            return false;
        }

        this.CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Remove, item));
        return true;
    }

    /// <inheritdoc />
    public IEnumerator<TClass> GetEnumerator() => entries.Select(getTarget).GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    /// <summary>Finds an entry. Two new objects without an identifier are equal, but not the same.</summary>
    private TJoin? Find(TClass item) => entries.FirstOrDefault(x => ReferenceEquals(getTarget(x), item))
        ?? (item.GetStoredId() is null ? null : entries.FirstOrDefault(x => Equals(getTarget(x), item)));
}
