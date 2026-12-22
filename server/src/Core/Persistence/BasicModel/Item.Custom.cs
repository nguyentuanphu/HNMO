// <copyright file="Item.Custom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.BasicModel;

/// <summary>The part which isn't generated.</summary>
public partial class Item
{
    /// <inheritdoc />
    /// <remarks>
    /// Unconfirmed: the copy gets a new identifier. The spec doesn't say which one it has. With an empty one, all copies
    /// would be equal, and a second copy of the item would lose all but one of them.
    /// </remarks>
    protected override HNMO.DataModel.Entities.ItemOptionLink CloneItemOptionLink(HNMO.DataModel.Entities.ItemOptionLink link)
    {
        var clone = new ItemOptionLink { Id = GuidV7.NewGuid() };
        clone.AssignValues(link);
        return clone;
    }
}
