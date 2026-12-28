// <copyright file="DropGroupAssignmentList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections;
using HNMO.DataModel.Configuration;

/// <summary>Binds a <see cref="DropItemGroup"/> to its owning entities as an <see cref="IList{TOwner}"/> (§2.6).</summary>
/// <typeparam name="TOwner">The owner entity type.</typeparam>
public sealed class DropGroupAssignmentList<TOwner>(
    DropItemGroup group,
    IList<TOwner> allOwners,
    Func<TOwner, ICollection<DropItemGroup>> getGroups) : IList<TOwner>
{
    private readonly DropItemGroup _group = group ?? throw new ArgumentNullException(nameof(group));
    private readonly IList<TOwner> _allOwners = allOwners ?? throw new ArgumentNullException(nameof(allOwners));
    private readonly Func<TOwner, ICollection<DropItemGroup>> _getGroups = getGroups ?? throw new ArgumentNullException(nameof(getGroups));

    /// <inheritdoc />
    public int Count => this.AssignedOwners().Count;

    /// <inheritdoc />
    public bool IsReadOnly => false;

    /// <inheritdoc />
    public TOwner this[int index]
    {
        get => this.AssignedOwners()[index];
        set
        {
            var current = this.AssignedOwners()[index];
            this.Remove(current);
            this.Add(value);
        }
    }

    /// <inheritdoc />
    public void Add(TOwner item)
    {
        var groups = this._getGroups(item);
        if (!groups.Contains(this._group))
        {
            groups.Add(this._group);
        }
    }

    /// <inheritdoc />
    public void Clear()
    {
        foreach (var owner in this._allOwners)
        {
            this._getGroups(owner).Remove(this._group);
        }
    }

    /// <inheritdoc />
    public bool Contains(TOwner item) => this._getGroups(item).Contains(this._group);

    /// <inheritdoc />
    public void CopyTo(TOwner[] array, int arrayIndex) => this.AssignedOwners().CopyTo(array, arrayIndex);

    /// <inheritdoc />
    public IEnumerator<TOwner> GetEnumerator() => this.AssignedOwners().GetEnumerator();

    /// <inheritdoc />
    public int IndexOf(TOwner item) => this.AssignedOwners().IndexOf(item);

    /// <inheritdoc />
    public void Insert(int index, TOwner item) => this.Add(item);

    /// <inheritdoc />
    public bool Remove(TOwner item) => this._getGroups(item).Remove(this._group);

    /// <inheritdoc />
    public void RemoveAt(int index)
    {
        var target = this.AssignedOwners()[index];
        this.Remove(target);
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    private List<TOwner> AssignedOwners()
        => this._allOwners.Where(o => this._getGroups(o).Contains(this._group)).ToList();
}
