// <copyright file="Item.Custom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.BasicModel;

/// <summary>The part which isn't generated.</summary>
public partial class Item
{
    /// <inheritdoc />
    protected override HNMO.DataModel.Entities.ItemOptionLink CloneItemOptionLink(HNMO.DataModel.Entities.ItemOptionLink link)
    {
        var clone = new ItemOptionLink();
        clone.AssignValues(link);
        return clone;
    }
}
