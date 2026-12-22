// <copyright file="ListAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Shows a list of stored objects as a list of the type of the model.</summary>
/// <typeparam name="TClass">The type of the model.</typeparam>
/// <typeparam name="TEfCore">The stored type.</typeparam>
/// <param name="rawList">The stored objects.</param>
/// <remarks>Changes by index aren't told by <see cref="CollectionAdapter{TClass,TEfCore}.CollectionChanged"/>.</remarks>
public class ListAdapter<TClass, TEfCore>(IList<TEfCore> rawList) : CollectionAdapter<TClass, TEfCore>(rawList), IList<TClass>
    where TClass : class
    where TEfCore : class, TClass
{
    /// <inheritdoc />
    public TClass this[int index]
    {
        get => rawList[index];
        set => rawList[index] = StoredObject.Get<TEfCore>(value);
    }

    /// <inheritdoc />
    public int IndexOf(TClass item) => item is TEfCore stored ? rawList.IndexOf(stored) : -1;

    /// <inheritdoc />
    public void Insert(int index, TClass item) => rawList.Insert(index, StoredObject.Get<TEfCore>(item));

    /// <inheritdoc />
    public void RemoveAt(int index) => rawList.RemoveAt(index);
}
