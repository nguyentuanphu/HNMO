// <copyright file="ItemSlotType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// The slots in which a kind of items can be worn.
/// </summary>
[Cloneable]
public partial class ItemSlotType
{
    /// <summary>Gets or sets the description.</summary>
    public LocalizedString Description { get; set; }

    /// <summary>Gets the slot numbers.</summary>
    public virtual ICollection<int> ItemSlots { get; protected set; } = null!;
}
