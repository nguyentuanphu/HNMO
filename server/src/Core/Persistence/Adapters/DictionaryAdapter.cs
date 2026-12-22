// <copyright file="DictionaryAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Diagnostics.CodeAnalysis;

/// <summary>Shows a dictionary of stored objects as a dictionary of the type of the model.</summary>
/// <typeparam name="TKey">The type of the key.</typeparam>
/// <typeparam name="TClass">The type of the model.</typeparam>
/// <typeparam name="TPersistent">The stored type.</typeparam>
/// <param name="rawDictionary">The stored objects.</param>
/// <remarks>Setting an existing key fails like adding it.</remarks>
public class DictionaryAdapter<TKey, TClass, TPersistent>(IDictionary<TKey, TPersistent> rawDictionary) : DictionaryAdapterBase<TKey, TClass, TPersistent>
    where TKey : notnull
    where TClass : class
    where TPersistent : class, TClass
{
    /// <inheritdoc />
    public override int Count => rawDictionary.Count;

    /// <inheritdoc />
    public override bool IsReadOnly => rawDictionary.IsReadOnly;

    /// <inheritdoc />
    protected override IEnumerable<KeyValuePair<TKey, TPersistent>> StoredPairs => rawDictionary;

    /// <inheritdoc />
    public override bool Remove(TKey key) => rawDictionary.Remove(key);

    /// <inheritdoc />
    public override bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TClass value)
    {
        var isFound = rawDictionary.TryGetValue(key, out var stored);
        value = stored;
        return isFound;
    }

    /// <inheritdoc />
    public override void Clear() => rawDictionary.Clear();

    /// <inheritdoc />
    protected override void AddStored(TKey key, TPersistent value) => rawDictionary.Add(key, value);
}
