// <copyright file="CollectionListAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections;

/// <summary>Exposes an <see cref="ICollection{T}"/> as an <see cref="IList{T}"/> (§2.6).</summary>
/// <typeparam name="T">The element type.</typeparam>
public sealed class CollectionListAdapter<T>(ICollection<T> inner) : IList<T>
{
    private readonly ICollection<T> _inner = inner ?? throw new ArgumentNullException(nameof(inner));

    /// <inheritdoc />
    public int Count => this._inner.Count;

    /// <inheritdoc />
    public bool IsReadOnly => this._inner.IsReadOnly;

    /// <inheritdoc />
    public T this[int index]
    {
        get => this._inner.ElementAt(index);
        set
        {
            if (this._inner is IList<T> list)
            {
                list[index] = value;
                return;
            }

            var items = this._inner.ToList();
            items[index] = value;
            this._inner.Clear();
            foreach (var item in items)
            {
                this._inner.Add(item);
            }
        }
    }

    /// <inheritdoc />
    public void Add(T item) => this._inner.Add(item);

    /// <inheritdoc />
    public void Clear() => this._inner.Clear();

    /// <inheritdoc />
    public bool Contains(T item) => this._inner.Contains(item);

    /// <inheritdoc />
    public void CopyTo(T[] array, int arrayIndex) => this._inner.CopyTo(array, arrayIndex);

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator() => this._inner.GetEnumerator();

    /// <inheritdoc />
    public int IndexOf(T item)
    {
        var idx = 0;
        foreach (var candidate in this._inner)
        {
            if (EqualityComparer<T>.Default.Equals(candidate, item))
            {
                return idx;
            }

            idx++;
        }

        return -1;
    }

    /// <inheritdoc />
    public void Insert(int index, T item)
    {
        if (this._inner is IList<T> list)
        {
            list.Insert(index, item);
            return;
        }

        var items = this._inner.ToList();
        items.Insert(index, item);
        this._inner.Clear();
        foreach (var existing in items)
        {
            this._inner.Add(existing);
        }
    }

    /// <inheritdoc />
    public bool Remove(T item) => this._inner.Remove(item);

    /// <inheritdoc />
    public void RemoveAt(int index)
    {
        if (this._inner is IList<T> list)
        {
            list.RemoveAt(index);
            return;
        }

        var item = this._inner.ElementAt(index);
        this._inner.Remove(item);
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
}
