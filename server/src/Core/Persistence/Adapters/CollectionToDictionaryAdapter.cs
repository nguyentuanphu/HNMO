// <copyright file="CollectionToDictionaryAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Diagnostics.CodeAnalysis;

/// <summary>Shows a collection of stored entries as a dictionary.</summary>
/// <typeparam name="TKey">The type of the key.</typeparam>
/// <typeparam name="TClass">The type of the model.</typeparam>
/// <typeparam name="TPersistent">The stored type.</typeparam>
/// <typeparam name="TJoin">The type of the entries.</typeparam>
/// <param name="rawCollection">The entries.</param>
/// <remarks>Adding or setting an existing key adds another entry. The first entry of a key counts.</remarks>
public class CollectionToDictionaryAdapter<TKey, TClass, TPersistent, TJoin>(ICollection<TJoin> rawCollection) : DictionaryAdapterBase<TKey, TClass, TPersistent>
    where TKey : notnull
    where TClass : class
    where TPersistent : class, TClass
    where TJoin : class, IDictionaryEntity<TKey, TPersistent>, new()
{
    /// <inheritdoc />
    public override int Count => rawCollection.Count;

    /// <inheritdoc />
    public override bool IsReadOnly => rawCollection.IsReadOnly;

    /// <inheritdoc />
    protected override IEnumerable<KeyValuePair<TKey, TPersistent>> StoredPairs => rawCollection.Select(x => new KeyValuePair<TKey, TPersistent>(x.Key, x.Value!));

    /// <inheritdoc />
    public override bool Remove(TKey key) => this.Find(key) is { } entry && rawCollection.Remove(entry);

    /// <inheritdoc />
    public override bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TClass value)
    {
        var entry = this.Find(key);
        value = entry?.Value;
        return entry is not null;
    }

    /// <inheritdoc />
    public override void Clear() => rawCollection.Clear();

    /// <inheritdoc />
    protected override void AddStored(TKey key, TPersistent value) => rawCollection.Add(new TJoin { Key = key, ValueId = value.GetId(), Value = value });

    private TJoin? Find(TKey key) => rawCollection.FirstOrDefault(x => EqualityComparer<TKey>.Default.Equals(x.Key, key));
}
