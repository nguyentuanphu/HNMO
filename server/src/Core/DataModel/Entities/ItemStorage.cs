// <copyright file="ItemStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// A storage of items and money, such as an inventory or a vault.
/// </summary>
[Cloneable]
public partial class ItemStorage
{
    /// <summary>Gets the items.</summary>
    [MemberOfAggregate]
    public virtual ICollection<Item> Items { get; protected set; } = null!;

    /// <summary>Gets or sets the money.</summary>
    public virtual int Money { get; set; }
}
