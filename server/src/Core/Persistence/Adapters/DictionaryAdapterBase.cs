// <copyright file="DictionaryAdapterBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.Diagnostics.CodeAnalysis;

/// <summary>What the dictionaries of stored objects have in common.</summary>
/// <typeparam name="TKey">The type of the key.</typeparam>
/// <typeparam name="TClass">The type of the model.</typeparam>
/// <typeparam name="TPersistent">The stored type.</typeparam>
public abstract class DictionaryAdapterBase<TKey, TClass, TPersistent> : IDictionary<TKey, TClass>
    where TKey : notnull
    where TClass : class
    where TPersistent : class, TClass
{
    /// <inheritdoc />
    public ICollection<TKey> Keys => this.StoredPairs.Select(x => x.Key).ToList();

    /// <inheritdoc />
    public ICollection<TClass> Values => this.StoredPairs.Select(x => (TClass)x.Value).ToList();

    /// <inheritdoc />
    public abstract int Count { get; }

    /// <inheritdoc />
    public abstract bool IsReadOnly { get; }

    /// <summary>Gets the stored pairs.</summary>
    protected abstract IEnumerable<KeyValuePair<TKey, TPersistent>> StoredPairs { get; }

    /// <summary>Gets a value or adds one. An existing value isn't replaced.</summary>
    /// <param name="key">The key.</param>
    /// <exception cref="KeyNotFoundException">The key doesn't exist.</exception>
    public TClass this[TKey key]
    {
        get => this.TryGetValue(key, out var value) ? value : throw new KeyNotFoundException($"The key '{key}' doesn't exist.");
        set => this.Add(key, value);
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException">The value isn't of the stored type.</exception>
    public void Add(TKey key, TClass value) => this.AddStored(key, StoredObject.Get<TPersistent>(value));

    /// <inheritdoc />
    public void Add(KeyValuePair<TKey, TClass> item) => this.Add(item.Key, item.Value);

    /// <inheritdoc />
    public bool ContainsKey(TKey key) => this.TryGetValue(key, out _);

    /// <inheritdoc />
    public bool Contains(KeyValuePair<TKey, TClass> item) => this.TryGetValue(item.Key, out var value) && Equals(value, item.Value);

    /// <inheritdoc />
    public void CopyTo(KeyValuePair<TKey, TClass>[] array, int arrayIndex) => this.StoredPairs.Select(ToModelPair).ToList().CopyTo(array, arrayIndex);

    /// <inheritdoc />
    public abstract bool Remove(TKey key);

    /// <inheritdoc />
    public bool Remove(KeyValuePair<TKey, TClass> item) => this.Contains(item) && this.Remove(item.Key);

    /// <inheritdoc />
    public abstract bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TClass value);

    /// <inheritdoc />
    public abstract void Clear();

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<TKey, TClass>> GetEnumerator() => this.StoredPairs.Select(ToModelPair).GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    /// <summary>Adds a value.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    protected abstract void AddStored(TKey key, TPersistent value);

    private static KeyValuePair<TKey, TClass> ToModelPair(KeyValuePair<TKey, TPersistent> pair) => new(pair.Key, pair.Value);
}
