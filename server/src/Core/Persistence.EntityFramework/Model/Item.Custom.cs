// <copyright file="Item.Custom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Model;

/// <summary>The part which isn't generated.</summary>
public partial class Item
{
    /// <summary>Gets or sets the identifier of the storage.</summary>
    public Guid? ItemStorageId { get; set; }

    /// <summary>Gets or sets the storage of the item.</summary>
    [IsLinkToParent]
    public ItemStorage? RawItemStorage { get; set; }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the copy gets a new identifier, as in the memory.</remarks>
    protected override HNMO.DataModel.Entities.ItemOptionLink CloneItemOptionLink(HNMO.DataModel.Entities.ItemOptionLink link)
    {
        var clone = new ItemOptionLink { Id = GuidV7.NewGuid() };
        clone.AssignValues(link);
        return clone;
    }
}
