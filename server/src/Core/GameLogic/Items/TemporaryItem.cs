// <copyright file="TemporaryItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>
/// An item which isn't stored yet, like one which lies on the ground. A stored item can take over its values.
/// </summary>
/// <remarks>Unconfirmed: the spec only gives the name.</remarks>
public sealed class TemporaryItem : Item
{
    /// <summary>Initializes a new instance of the <see cref="TemporaryItem"/> class.</summary>
    public TemporaryItem()
    {
        this.ItemOptions = new List<ItemOptionLink>();
        this.ItemSetGroups = new List<ItemOfItemSet>();
    }
}
